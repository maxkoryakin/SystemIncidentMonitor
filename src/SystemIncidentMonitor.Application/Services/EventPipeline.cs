using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Services;

public sealed class EventPipeline :
    IEventPipeline,
    IHostedService,
    IAsyncDisposable
{
    private static readonly Action<ILogger, string, string, Exception?>
        SinkBatchFailed = LoggerMessage.Define<string, string>(
            LogLevel.Error,
            new EventId(200, nameof(SinkBatchFailed)),
            "Diagnostic sink {SinkId} rejected a batch with {ExceptionType}.");
    private static readonly Action<ILogger, string, Exception?>
        PipelineFailed = LoggerMessage.Define<string>(
            LogLevel.Critical,
            new EventId(201, nameof(PipelineFailed)),
            "The diagnostic event pipeline failed with {ExceptionType}.");

    private readonly EventPipelineOptions _options;
    private readonly ILogger<EventPipeline> _logger;
    private readonly Channel<PipelineItem> _ingress;
    private readonly SinkRuntime[] _sinks;
    private readonly CancellationTokenSource _runCancellation = new();
    private readonly Guid _sessionId;
    private readonly PipelineChannelWriter _writer;
    private Task? _ingressTask;
    private long _acceptedEventCount;
    private long _rejectedEventCount;
    private long _sequencedEventCount;
    private int _status = (int)EventPipelineStatus.NotStarted;
    private bool _disposed;

    public EventPipeline(
        EventPipelineOptions options,
        IEnumerable<IDiagnosticEventSink> sinks,
        IEventIdGenerator idGenerator,
        ILogger<EventPipeline> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(sinks);
        ArgumentNullException.ThrowIfNull(idGenerator);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options;
        _logger = logger;
        _sessionId = idGenerator.NewEventId();

        if (_sessionId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "The ID generator returned an empty pipeline session ID.");
        }

        IDiagnosticEventSink[] sinkArray = sinks.ToArray();
        ValidateSinks(sinkArray);

        _sinks = sinkArray
            .Select(sink => new SinkRuntime(sink))
            .ToArray();
        _ingress = Channel.CreateBounded<PipelineItem>(
            new BoundedChannelOptions(options.IngressCapacity)
            {
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
            });
        _writer = new PipelineChannelWriter(this);
    }

    public ChannelWriter<DiagnosticEvent> Writer => _writer;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        int previous = Interlocked.CompareExchange(
            ref _status,
            (int)EventPipelineStatus.Running,
            (int)EventPipelineStatus.NotStarted);

        if (previous == (int)EventPipelineStatus.Running)
        {
            return Task.CompletedTask;
        }

        if (previous != (int)EventPipelineStatus.NotStarted)
        {
            throw new InvalidOperationException(
                "A stopped diagnostic event pipeline cannot be restarted.");
        }

        foreach (SinkRuntime sink in _sinks)
        {
            sink.Start(_logger, _runCancellation.Token);
        }

        _ingressTask = RunIngressAsync(_runCancellation.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        EventPipelineStatus current =
            (EventPipelineStatus)Volatile.Read(ref _status);

        if (current is EventPipelineStatus.Stopped or
            EventPipelineStatus.NotStarted)
        {
            _ingress.Writer.TryComplete();

            foreach (SinkRuntime sink in _sinks)
            {
                sink.Complete();
            }

            Interlocked.Exchange(
                ref _status,
                (int)EventPipelineStatus.Stopped);
            return;
        }

        if (current == EventPipelineStatus.Stopping)
        {
            Task? existingTask = _ingressTask;

            if (existingTask is not null)
            {
                await existingTask
                    .WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            return;
        }

        Interlocked.CompareExchange(
            ref _status,
            (int)EventPipelineStatus.Stopping,
            (int)EventPipelineStatus.Running);
        _ingress.Writer.TryComplete();

        var taskList = new List<Task>(_sinks.Length + 1);

        if (_ingressTask is not null)
        {
            taskList.Add(_ingressTask);
        }

        taskList.AddRange(
            _sinks
                .Select(sink => sink.Completion)
                .Where(task => task is not null)
                .Cast<Task>());
        Task[] tasks = taskList.ToArray();

        try
        {
            await Task.WhenAll(tasks)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _runCancellation.Cancel();

            foreach (SinkRuntime sink in _sinks)
            {
                sink.Complete();
            }

            throw;
        }
        finally
        {
            if ((EventPipelineStatus)Volatile.Read(ref _status) !=
                EventPipelineStatus.Faulted)
            {
                Interlocked.Exchange(
                    ref _status,
                    (int)EventPipelineStatus.Stopped);
            }
        }
    }

    public EventPipelineHealthSnapshot GetHealthSnapshot()
    {
        var sinks =
            new Dictionary<string, EventSinkHealthSnapshot>(
                StringComparer.Ordinal);

        foreach (SinkRuntime sink in _sinks)
        {
            sinks.Add(sink.Id, sink.GetSnapshot());
        }

        return new EventPipelineHealthSnapshot(
            _sessionId,
            (EventPipelineStatus)Volatile.Read(ref _status),
            _options.IngressCapacity,
            _ingress.Reader.CanCount ? _ingress.Reader.Count : 0,
            Interlocked.Read(ref _acceptedEventCount),
            Interlocked.Read(ref _rejectedEventCount),
            Interlocked.Read(ref _sequencedEventCount),
            sinks);
    }

    public async ValueTask FlushIngressAsync(
        CancellationToken cancellationToken)
    {
        if ((EventPipelineStatus)Volatile.Read(ref _status) !=
            EventPipelineStatus.Running)
        {
            throw new InvalidOperationException(
                "The event pipeline must be running before it can be flushed.");
        }

        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        await _ingress.Writer
            .WriteAsync(
                PipelineItem.CreateCheckpoint(completion),
                cancellationToken)
            .ConfigureAwait(false);
        await completion.Task
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(5));

        try
        {
            await StopAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _runCancellation.Cancel();
        }

        _runCancellation.Dispose();
    }

    private static void ValidateSinks(
        IReadOnlyCollection<IDiagnosticEventSink> sinks)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (IDiagnosticEventSink sink in sinks)
        {
            ArgumentNullException.ThrowIfNull(sink);
            ArgumentNullException.ThrowIfNull(sink.Options);

            if (!ComponentIdValidator.IsValid(sink.Id))
            {
                throw new ArgumentException(
                    "Diagnostic sink IDs must use lower-case letters, " +
                    "digits, hyphens, or dots.",
                    nameof(sinks));
            }

            if (!ids.Add(sink.Id))
            {
                throw new ArgumentException(
                    $"Diagnostic sink ID '{sink.Id}' is duplicated.",
                    nameof(sinks));
            }
        }
    }

    private async Task RunIngressAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (PipelineItem item in _ingress.Reader.ReadAllAsync(
                               cancellationToken))
            {
                if (item.Checkpoint is not null)
                {
                    item.Checkpoint.TrySetResult(true);
                    continue;
                }

                DiagnosticEvent diagnosticEvent =
                    item.DiagnosticEvent
                    ?? throw new InvalidOperationException(
                        "A pipeline item contains no event.");
                long sequence =
                    Interlocked.Increment(ref _sequencedEventCount);
                DiagnosticEvent sequencedEvent =
                    diagnosticEvent.WithPipelineIdentity(
                        _sessionId,
                        sequence);

                foreach (SinkRuntime sink in _sinks)
                {
                    await sink
                        .WriteAsync(sequencedEvent, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Interlocked.Exchange(
                ref _status,
                (int)EventPipelineStatus.Faulted);
            PipelineFailed(
                _logger,
                exception.GetType().Name,
                null);
        }
        finally
        {
            foreach (SinkRuntime sink in _sinks)
            {
                sink.Complete();
            }
        }
    }

    private bool TryPublish(DiagnosticEvent diagnosticEvent)
    {
        ArgumentNullException.ThrowIfNull(diagnosticEvent);

        bool accepted = _ingress.Writer.TryWrite(
            PipelineItem.CreateEvent(diagnosticEvent));

        if (accepted)
        {
            Interlocked.Increment(ref _acceptedEventCount);
        }
        else
        {
            Interlocked.Increment(ref _rejectedEventCount);
        }

        return accepted;
    }

    private async ValueTask PublishAsync(
        DiagnosticEvent diagnosticEvent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(diagnosticEvent);

        await _ingress.Writer
            .WriteAsync(
                PipelineItem.CreateEvent(diagnosticEvent),
                cancellationToken)
            .ConfigureAwait(false);
        Interlocked.Increment(ref _acceptedEventCount);
    }

    private sealed class PipelineChannelWriter(EventPipeline pipeline)
        : ChannelWriter<DiagnosticEvent>
    {
        public override bool TryComplete(Exception? error = null) => false;

        public override bool TryWrite(DiagnosticEvent item) =>
            pipeline.TryPublish(item);

        public override ValueTask<bool> WaitToWriteAsync(
            CancellationToken cancellationToken = default) =>
            pipeline._ingress.Writer.WaitToWriteAsync(cancellationToken);

        public override ValueTask WriteAsync(
            DiagnosticEvent item,
            CancellationToken cancellationToken = default) =>
            pipeline.PublishAsync(item, cancellationToken);
    }

    private sealed record PipelineItem
    {
        private PipelineItem(
            DiagnosticEvent? diagnosticEvent,
            TaskCompletionSource<bool>? checkpoint)
        {
            DiagnosticEvent = diagnosticEvent;
            Checkpoint = checkpoint;
        }

        public DiagnosticEvent? DiagnosticEvent { get; }

        public TaskCompletionSource<bool>? Checkpoint { get; }

        public static PipelineItem CreateEvent(
            DiagnosticEvent diagnosticEvent) =>
            new(diagnosticEvent, checkpoint: null);

        public static PipelineItem CreateCheckpoint(
            TaskCompletionSource<bool> checkpoint) =>
            new(diagnosticEvent: null, checkpoint);
    }

    private sealed class SinkRuntime
    {
        private readonly IDiagnosticEventSink _sink;
        private readonly Channel<DiagnosticEvent> _channel;
        private long _deliveredEventCount;
        private long _droppedEventCount;
        private long _failedBatchCount;
        private long _failedEventCount;
        private string? _lastErrorCode;

        public SinkRuntime(IDiagnosticEventSink sink)
        {
            _sink = sink;
            BoundedChannelFullMode fullMode =
                sink.Options.FullMode switch
                {
                    DiagnosticEventSinkFullMode.Wait =>
                        BoundedChannelFullMode.Wait,
                    DiagnosticEventSinkFullMode.DropOldest =>
                        BoundedChannelFullMode.DropOldest,
                    _ => throw new ArgumentOutOfRangeException(
                        nameof(sink)),
                };
            var channelOptions = new BoundedChannelOptions(
                sink.Options.Capacity)
            {
                AllowSynchronousContinuations = false,
                FullMode = fullMode,
                SingleReader = true,
                SingleWriter = true,
            };

            _channel = Channel.CreateBounded<DiagnosticEvent>(
                channelOptions,
                _ => Interlocked.Increment(ref _droppedEventCount));
        }

        public string Id => _sink.Id;

        public Task? Completion { get; private set; }

        public void Start(
            ILogger logger,
            CancellationToken cancellationToken)
        {
            Completion = RunAsync(logger, cancellationToken);
        }

        public async ValueTask WriteAsync(
            DiagnosticEvent diagnosticEvent,
            CancellationToken cancellationToken)
        {
            if (_sink.Options.FullMode ==
                DiagnosticEventSinkFullMode.Wait)
            {
                await _channel.Writer
                    .WriteAsync(diagnosticEvent, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            if (!_channel.Writer.TryWrite(diagnosticEvent))
            {
                Interlocked.Increment(ref _droppedEventCount);
            }
        }

        public void Complete() => _channel.Writer.TryComplete();

        public EventSinkHealthSnapshot GetSnapshot() =>
            new(
                _sink.Id,
                _sink.Options.FullMode,
                _sink.Options.Capacity,
                _channel.Reader.CanCount ? _channel.Reader.Count : 0,
                Interlocked.Read(ref _deliveredEventCount),
                Interlocked.Read(ref _droppedEventCount),
                Interlocked.Read(ref _failedBatchCount),
                Interlocked.Read(ref _failedEventCount),
                Volatile.Read(ref _lastErrorCode));

        private async Task RunAsync(
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var batch = new List<DiagnosticEvent>(
                _sink.Options.MaximumBatchSize);
            using var timer = new PeriodicTimer(
                _sink.Options.FlushInterval);
            Task<bool> timerTask = timer
                .WaitForNextTickAsync(cancellationToken)
                .AsTask();

            try
            {
                while (true)
                {
                    while (batch.Count <
                           _sink.Options.MaximumBatchSize &&
                           _channel.Reader.TryRead(
                               out DiagnosticEvent? diagnosticEvent))
                    {
                        batch.Add(diagnosticEvent);
                    }

                    if (batch.Count ==
                        _sink.Options.MaximumBatchSize)
                    {
                        await DeliverAsync(batch, logger, cancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (_channel.Reader.Completion.IsCompleted)
                    {
                        await DeliverAsync(batch, logger, cancellationToken)
                            .ConfigureAwait(false);
                        await _channel.Reader.Completion
                            .ConfigureAwait(false);
                        return;
                    }

                    Task<bool> dataTask = _channel.Reader
                        .WaitToReadAsync(cancellationToken)
                        .AsTask();
                    Task completedTask = await Task.WhenAny(
                            dataTask,
                            timerTask)
                        .ConfigureAwait(false);

                    if (ReferenceEquals(completedTask, timerTask))
                    {
                        bool ticked = await timerTask.ConfigureAwait(false);

                        if (!ticked)
                        {
                            await DeliverAsync(
                                    batch,
                                    logger,
                                    cancellationToken)
                                .ConfigureAwait(false);
                            return;
                        }

                        await DeliverAsync(batch, logger, cancellationToken)
                            .ConfigureAwait(false);
                        timerTask = timer
                            .WaitForNextTickAsync(cancellationToken)
                            .AsTask();
                    }
                    else if (!await dataTask.ConfigureAwait(false))
                    {
                        await DeliverAsync(batch, logger, cancellationToken)
                            .ConfigureAwait(false);
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                Interlocked.Add(
                    ref _droppedEventCount,
                    batch.Count);
                batch.Clear();

                while (_channel.Reader.TryRead(out _))
                {
                    Interlocked.Increment(ref _droppedEventCount);
                }
            }
        }

        private async ValueTask DeliverAsync(
            List<DiagnosticEvent> batch,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            if (batch.Count == 0)
            {
                return;
            }

            DiagnosticEvent[] deliveredBatch = batch.ToArray();
            batch.Clear();

            try
            {
                await _sink
                    .HandleBatchAsync(deliveredBatch, cancellationToken)
                    .ConfigureAwait(false);
                Interlocked.Add(
                    ref _deliveredEventCount,
                    deliveredBatch.Length);
                Volatile.Write(ref _lastErrorCode, null);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                Interlocked.Increment(ref _failedBatchCount);
                Interlocked.Add(
                    ref _failedEventCount,
                    deliveredBatch.Length);
                Volatile.Write(
                    ref _lastErrorCode,
                    exception.GetType().Name);
                SinkBatchFailed(
                    logger,
                    _sink.Id,
                    exception.GetType().Name,
                    null);
            }
        }
    }
}
