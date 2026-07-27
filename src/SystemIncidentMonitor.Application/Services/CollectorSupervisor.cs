using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Services;

public sealed class CollectorSupervisor :
    ICollectorSupervisor,
    IHostedService,
    IAsyncDisposable
{
    private static readonly Action<ILogger, string, string, int, Exception?>
        CollectorAttemptFailed =
            LoggerMessage.Define<string, string, int>(
                LogLevel.Warning,
                new EventId(300, nameof(CollectorAttemptFailed)),
                "Collector {CollectorId} failed with {ExceptionType} on retry attempt {RetryAttempt}.");
    private static readonly Action<ILogger, string, string, Exception?>
        CollectorStopFailed =
            LoggerMessage.Define<string, string>(
                LogLevel.Error,
                new EventId(301, nameof(CollectorStopFailed)),
                "Collector {CollectorId} stop failed with {ExceptionType}.");
    private static readonly Action<ILogger, string, Exception?>
        CollectorStopTimedOut =
            LoggerMessage.Define<string>(
                LogLevel.Error,
                new EventId(302, nameof(CollectorStopTimedOut)),
                "Collector {CollectorId} did not stop within the bounded shutdown period.");

    private readonly object _sync = new();
    private readonly CollectorSupervisorOptions _options;
    private readonly ReadOnlyCollection<IEventCollector> _collectors;
    private readonly IEventPipeline _pipeline;
    private readonly CollectorHealthStore _health;
    private readonly IClock _clock;
    private readonly IAsyncDelay _delay;
    private readonly ILogger<CollectorSupervisor> _logger;
    private readonly IReadOnlyList<string> _collectorIds;
    private readonly ConcurrentDictionary<string, byte> _stopFailures =
        new(StringComparer.Ordinal);
    private CancellationTokenSource? _runCancellation;
    private IReadOnlyList<Task> _runnerTasks = [];
    private int _state;
    private bool _disposed;

    public CollectorSupervisor(
        CollectorSupervisorOptions options,
        IEnumerable<IEventCollector> collectors,
        IEventPipeline pipeline,
        CollectorHealthStore health,
        IClock clock,
        IAsyncDelay delay,
        ILogger<CollectorSupervisor> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(collectors);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(delay);
        ArgumentNullException.ThrowIfNull(logger);

        IEventCollector[] collectorArray = collectors.ToArray();
        ValidateCollectors(collectorArray);

        _options = options;
        _collectors = new ReadOnlyCollection<IEventCollector>(
            collectorArray);
        _pipeline = pipeline;
        _health = health;
        _clock = clock;
        _delay = delay;
        _logger = logger;
        _collectorIds = new ReadOnlyCollection<string>(
            collectorArray.Select(collector => collector.Id).ToArray());

        foreach (IEventCollector collector in collectorArray)
        {
            _health.Register(collector);
        }
    }

    public bool IsRunning => Volatile.Read(ref _state) == 1;

    public IReadOnlyList<string> CollectorIds => _collectorIds;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (_state == 1)
            {
                return Task.CompletedTask;
            }

            if (_state != 0)
            {
                throw new InvalidOperationException(
                    "A stopped collector supervisor cannot be restarted.");
            }

            if (_pipeline.GetHealthSnapshot().Status !=
                EventPipelineStatus.Running)
            {
                throw new InvalidOperationException(
                    "The event pipeline must be running before collectors start.");
            }

            _state = 1;
            _runCancellation = new CancellationTokenSource();
            var tasks = new List<Task>(_collectors.Count);

            foreach (IEventCollector collector in _collectors)
            {
                _health.SetStatus(
                    collector.Id,
                    CollectorStatus.Starting);
                tasks.Add(
                    Task.Run(
                        () => RunCollectorAsync(
                            collector,
                            _runCancellation.Token),
                        CancellationToken.None));
            }

            _runnerTasks = new ReadOnlyCollection<Task>(tasks);
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        CancellationTokenSource? runCancellation;
        IReadOnlyList<Task> runnerTasks;

        lock (_sync)
        {
            if (_state is 0 or 3)
            {
                _state = 3;
                return;
            }

            if (_state == 2)
            {
                runnerTasks = _runnerTasks;
                runCancellation = _runCancellation;
            }
            else
            {
                _state = 2;
                runnerTasks = _runnerTasks;
                runCancellation = _runCancellation;

                foreach (IEventCollector collector in _collectors)
                {
                    _health.SetStatus(
                        collector.Id,
                        CollectorStatus.Stopping);
                }

                runCancellation?.Cancel();
            }
        }

        Task[] stopTasks = _collectors
            .Select(
                collector => Task.Run(
                    () => StopCollectorAsync(collector),
                    CancellationToken.None))
            .ToArray();
        Task combinedTask = Task.WhenAll(
        [
            .. runnerTasks,
            .. stopTasks,
        ]);
        using var timeout = CancellationTokenSource
            .CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ShutdownTimeout);
        bool timedOut = false;

        try
        {
            await combinedTask
                .WaitAsync(timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            timedOut = true;

            foreach (IEventCollector collector in _collectors)
            {
                CollectorStopTimedOut(
                    _logger,
                    collector.Id,
                    null);
                _health.SetStatus(
                    collector.Id,
                    CollectorStatus.Failed,
                    errorCode: "stop-timeout",
                    sanitizedError:
                        "The collector did not stop within the configured timeout.");
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            foreach (IEventCollector collector in _collectors)
            {
                _stopFailures.TryAdd(collector.Id, 0);
                _health.SetStatus(
                    collector.Id,
                    CollectorStatus.Failed,
                    errorCode: "shutdown-cancelled",
                    sanitizedError:
                        "Collector shutdown was cancelled before completion.");
            }

            throw;
        }
        finally
        {
            lock (_sync)
            {
                _state = 3;
            }

            if (!timedOut)
            {
                foreach (IEventCollector collector in _collectors)
                {
                    if (!_stopFailures.ContainsKey(collector.Id))
                    {
                        _health.SetStatus(
                            collector.Id,
                            CollectorStatus.Stopped);
                    }
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _runCancellation?.Dispose();
        }
    }

    private static void ValidateCollectors(
        IReadOnlyCollection<IEventCollector> collectors)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (IEventCollector collector in collectors)
        {
            ArgumentNullException.ThrowIfNull(collector);
            ArgumentException.ThrowIfNullOrWhiteSpace(
                collector.DisplayName);

            if (!ComponentIdValidator.IsValid(collector.Id))
            {
                throw new ArgumentException(
                    "Collector IDs must use lower-case letters, digits, " +
                    "hyphens, or dots.",
                    nameof(collectors));
            }

            if (!ids.Add(collector.Id))
            {
                throw new ArgumentException(
                    $"Collector ID '{collector.Id}' is duplicated.",
                    nameof(collectors));
            }
        }
    }

    private async Task RunCollectorAsync(
        IEventCollector collector,
        CancellationToken cancellationToken)
    {
        var writer = new CollectorChannelWriter(
            collector.Id,
            _pipeline.Writer,
            _health);
        int retryAttempt = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                _health.SetStatus(
                    collector.Id,
                    CollectorStatus.Running,
                    retryAttempt);
                await collector
                    .StartAsync(writer, cancellationToken)
                    .ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                throw new CollectorLifetimeEndedException();
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                CollectorAttemptFailed(
                    _logger,
                    collector.Id,
                    exception.GetType().Name,
                    retryAttempt,
                    null);

                if (retryAttempt >= _options.MaximumRetryAttempts)
                {
                    _health.SetStatus(
                        collector.Id,
                        CollectorStatus.Failed,
                        retryAttempt,
                        errorCode: exception.GetType().Name,
                        sanitizedError:
                            "The collector stopped unexpectedly and exhausted its retry limit.");
                    return;
                }

                retryAttempt++;
                TimeSpan retryDelay = CalculateRetryDelay(retryAttempt);
                _health.SetStatus(
                    collector.Id,
                    CollectorStatus.Retrying,
                    retryAttempt,
                    _clock.UtcNow + retryDelay,
                    exception.GetType().Name,
                    "The collector stopped unexpectedly and will be retried.");

                try
                {
                    await _delay
                        .DelayAsync(retryDelay, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private async Task StopCollectorAsync(IEventCollector collector)
    {
        try
        {
            using var timeout = new CancellationTokenSource(
                _options.ShutdownTimeout);
            await collector
                .StopAsync(timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _stopFailures.TryAdd(collector.Id, 0);
            CollectorStopTimedOut(_logger, collector.Id, null);
            _health.SetStatus(
                collector.Id,
                CollectorStatus.Failed,
                errorCode: "stop-timeout",
                sanitizedError:
                    "The collector did not stop within the configured timeout.");
        }
        catch (Exception exception)
        {
            _stopFailures.TryAdd(collector.Id, 0);
            CollectorStopFailed(
                _logger,
                collector.Id,
                exception.GetType().Name,
                null);
            _health.SetStatus(
                collector.Id,
                CollectorStatus.Failed,
                errorCode: exception.GetType().Name,
                sanitizedError:
                    "The collector reported an error while stopping.");
        }
    }

    private TimeSpan CalculateRetryDelay(int retryAttempt)
    {
        double exponent = Math.Pow(2, retryAttempt - 1);
        double baseTicks = Math.Min(
            _options.MaximumRetryDelay.Ticks,
            _options.InitialRetryDelay.Ticks * exponent);
        double jitter =
            (Random.Shared.NextDouble() * 2 - 1) *
            _options.RetryJitterRatio;
        long delayTicks = (long)Math.Clamp(
            baseTicks * (1 + jitter),
            1,
            _options.MaximumRetryDelay.Ticks);

        return TimeSpan.FromTicks(delayTicks);
    }

    private sealed class CollectorChannelWriter(
        string collectorId,
        ChannelWriter<DiagnosticEvent> inner,
        CollectorHealthStore health)
        : ChannelWriter<DiagnosticEvent>
    {
        public override bool TryComplete(Exception? error = null) => false;

        public override bool TryWrite(DiagnosticEvent item)
        {
            bool accepted = inner.TryWrite(item);

            if (accepted)
            {
                health.RecordPublishedEvent(
                    collectorId,
                    item.TimestampUtc);
            }
            else
            {
                health.RecordDroppedEvent(collectorId);
            }

            return accepted;
        }

        public override ValueTask<bool> WaitToWriteAsync(
            CancellationToken cancellationToken = default) =>
            inner.WaitToWriteAsync(cancellationToken);

        public override async ValueTask WriteAsync(
            DiagnosticEvent item,
            CancellationToken cancellationToken = default)
        {
            await inner
                .WriteAsync(item, cancellationToken)
                .ConfigureAwait(false);
            health.RecordPublishedEvent(
                collectorId,
                item.TimestampUtc);
        }
    }

    private sealed class CollectorLifetimeEndedException : Exception
    {
    }
}
