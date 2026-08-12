using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Infrastructure.Windows.Processes;

public sealed class ProcessCollector : IEventCollector
{
    private const int MaximumRestartSamplesPerProcess = 20;
    private readonly object _lifecycleSync = new();
    private readonly ProcessCollectorOptions _options;
    private readonly IWatchedProcessRegistry _registry;
    private readonly IProcessObservationSource _source;
    private readonly IDiagnosticEventNormalizer _normalizer;
    private readonly ICollectorHealthReporter _healthReporter;
    private readonly Dictionary<int, ProcessInstance> _active = [];
    private readonly Dictionary<string, Queue<DateTimeOffset>>
        _recentStarts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _recentExits =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeRestartLoopAlerts =
        new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _runCancellation;
    private int _started;
    private bool _disposed;
    private long _rejectedObservationCount;
    private long _pendingRejectedObservationCount;

    public ProcessCollector(
        ProcessCollectorOptions options,
        IWatchedProcessRegistry registry,
        IProcessObservationSource source,
        IDiagnosticEventNormalizer normalizer,
        ICollectorHealthReporter healthReporter)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(normalizer);
        ArgumentNullException.ThrowIfNull(healthReporter);

        _options = options;
        _registry = registry;
        _source = source;
        _normalizer = normalizer;
        _healthReporter = healthReporter;
    }

    public string Id => "windows-processes";

    public string DisplayName => "Watched processes";

    public bool RequiresAdministrator => false;

    public CollectorStatus Status { get; private set; } =
        CollectorStatus.Stopped;

    public long RejectedObservationCount =>
        Interlocked.Read(ref _rejectedObservationCount);

    public int ActiveWatcherCount => _source.ActiveWatcherCount;

    public async Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                "The process collector is already running.");
        }

        var rawObservations =
            Channel.CreateBounded<RawProcessObservation>(
                new BoundedChannelOptions(_options.RawEventCapacity)
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = false,
                    AllowSynchronousContinuations = false,
                });
        using var linkedCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        lock (_lifecycleSync)
        {
            _runCancellation = linkedCancellation;
        }

        Status = CollectorStatus.Starting;

        try
        {
            WatchedProcessSnapshot snapshot = _registry.GetSnapshot();

            while (!linkedCancellation.IsCancellationRequested)
            {
                Status = CollectorStatus.Running;
                _healthReporter.ReportRunning(Id);

                if (snapshot.ExecutableNames.Count == 0)
                {
                    snapshot = await _registry
                        .WaitForChangeAsync(
                            snapshot.Revision,
                            linkedCancellation.Token)
                        .ConfigureAwait(false);
                    continue;
                }

                await _source
                    .StartAsync(
                        snapshot.ExecutableNames,
                        observation => PublishRawObservation(
                            rawObservations.Writer,
                            observation),
                        linkedCancellation.Token)
                    .ConfigureAwait(false);

                try
                {
                    snapshot = await ConsumeUntilConfigurationChangesAsync(
                            snapshot,
                            rawObservations.Reader,
                            writer,
                            linkedCancellation.Token)
                        .ConfigureAwait(false);
                }
                finally
                {
                    using var stopTimeout =
                        new CancellationTokenSource(_options.StopTimeout);
                    await _source
                        .StopAsync(stopTimeout.Token)
                        .ConfigureAwait(false);
                    RemoveUnwatchedState(snapshot.ExecutableNames);
                }
            }
        }
        finally
        {
            rawObservations.Writer.TryComplete();
            _active.Clear();
            _recentStarts.Clear();
            _recentExits.Clear();
            _activeRestartLoopAlerts.Clear();
            Status = CollectorStatus.Stopped;

            lock (_lifecycleSync)
            {
                if (ReferenceEquals(_runCancellation, linkedCancellation))
                {
                    _runCancellation = null;
                }
            }

            Interlocked.Exchange(ref _started, 0);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CancellationTokenSource? runCancellation;

        lock (_lifecycleSync)
        {
            runCancellation = _runCancellation;
        }

        runCancellation?.Cancel();
        await _source.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        using var timeout =
            new CancellationTokenSource(_options.StopTimeout);

        try
        {
            await StopAsync(timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            await _source.DisposeAsync().ConfigureAwait(false);
            Status = CollectorStatus.Stopped;
        }
    }

    private async Task<WatchedProcessSnapshot>
        ConsumeUntilConfigurationChangesAsync(
            WatchedProcessSnapshot snapshot,
            ChannelReader<RawProcessObservation> reader,
            ChannelWriter<DiagnosticEvent> writer,
            CancellationToken cancellationToken)
    {
        Task<WatchedProcessSnapshot> changedTask = _registry
            .WaitForChangeAsync(snapshot.Revision, cancellationToken)
            .AsTask();

        while (!changedTask.IsCompleted)
        {
            Task<bool> readableTask = reader
                .WaitToReadAsync(cancellationToken)
                .AsTask();
            Task completed = await Task.WhenAny(
                    changedTask,
                    readableTask)
                .ConfigureAwait(false);

            if (ReferenceEquals(completed, changedTask))
            {
                break;
            }

            if (!await readableTask.ConfigureAwait(false))
            {
                break;
            }

            while (reader.TryRead(out RawProcessObservation? observation))
            {
                await PublishLossWarningIfNeededAsync(
                        writer,
                        observation.TimestampUtc,
                        cancellationToken)
                    .ConfigureAwait(false);
                await HandleObservationAsync(
                        observation,
                        writer,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return await changedTask.ConfigureAwait(false);
    }

    private void PublishRawObservation(
        ChannelWriter<RawProcessObservation> writer,
        RawProcessObservation observation)
    {
        if (writer.TryWrite(observation))
        {
            return;
        }

        Interlocked.Increment(ref _rejectedObservationCount);
        Interlocked.Increment(ref _pendingRejectedObservationCount);
    }

    private async Task HandleObservationAsync(
        RawProcessObservation observation,
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        if (observation.Kind == ProcessObservationKind.SourceDegraded)
        {
            Status = CollectorStatus.Degraded;
            string errorCode =
                observation.ErrorCode ?? "process-observation-degraded";
            string error = observation.SanitizedError ??
                "Watched-process observation is degraded.";
            _healthReporter.ReportDegraded(Id, errorCode, error);
            await writer.WriteAsync(
                    CreateSourceDegradedEvent(
                        observation.TimestampUtc,
                        errorCode,
                        error),
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        switch (observation.Kind)
        {
            case ProcessObservationKind.Present:
            case ProcessObservationKind.Started:
                await HandleStartAsync(
                        observation,
                        writer,
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
            case ProcessObservationKind.Exited:
                await HandleExitAsync(
                        observation,
                        writer,
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
            case ProcessObservationKind.ResponsivenessChanged:
                await HandleResponsivenessAsync(
                        observation,
                        writer,
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
            default:
                break;
        }
    }

    private async Task HandleStartAsync(
        RawProcessObservation observation,
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        var instance = new ProcessInstance(
            observation.ProcessName,
            observation.ProcessId,
            observation.ProcessStartTimeUtc ?? observation.TimestampUtc,
            observation.ProcessStartTimeExact,
            observation.Responsiveness);

        if (_active.TryGetValue(
                observation.ProcessId,
                out ProcessInstance? previous) &&
            SameInstance(previous, instance))
        {
            return;
        }

        if (!_active.ContainsKey(observation.ProcessId) &&
            _active.Count >= _options.MaximumTrackedInstances)
        {
            const string ErrorCode = "process-instance-limit";
            string error =
                $"The bounded process instance limit of {_options.MaximumTrackedInstances} was reached; an additional instance was not retained.";
            Status = CollectorStatus.Degraded;
            _healthReporter.ReportDegraded(Id, ErrorCode, error);
            await writer.WriteAsync(
                    CreateSourceDegradedEvent(
                        observation.TimestampUtc,
                        ErrorCode,
                        error),
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        _active[observation.ProcessId] = instance;
        bool wasRestart =
            observation.Kind == ProcessObservationKind.Started &&
            _recentExits.TryGetValue(
                observation.ProcessName,
                out DateTimeOffset exitUtc) &&
            observation.TimestampUtc >= exitUtc &&
            observation.TimestampUtc - exitUtc <=
            _options.RestartLoopWindow;

        await writer.WriteAsync(
                CreateProcessLifecycleEvent(
                    observation,
                    instance,
                    wasRestart),
                cancellationToken)
            .ConfigureAwait(false);

        if (observation.Kind != ProcessObservationKind.Started)
        {
            return;
        }

        Queue<DateTimeOffset> starts = GetStartHistory(
            observation.ProcessName);
        starts.Enqueue(observation.TimestampUtc);
        PruneStartHistory(starts, observation.TimestampUtc);

        if (starts.Count >= _options.RestartLoopThreshold &&
            _activeRestartLoopAlerts.Add(observation.ProcessName))
        {
            await writer.WriteAsync(
                    CreateRestartLoopEvent(
                        observation,
                        starts.ToArray()),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task HandleExitAsync(
        RawProcessObservation observation,
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        _active.Remove(
            observation.ProcessId,
            out ProcessInstance? instance);
        instance ??= new ProcessInstance(
            observation.ProcessName,
            observation.ProcessId,
            observation.ProcessStartTimeUtc ?? observation.TimestampUtc,
            observation.ProcessStartTimeExact,
            observation.Responsiveness);
        _recentExits[observation.ProcessName] =
            observation.TimestampUtc;

        await writer.WriteAsync(
                CreateProcessExitEvent(observation, instance),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task HandleResponsivenessAsync(
        RawProcessObservation observation,
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        if (observation.Responsiveness is
            ProcessResponsiveness.Unknown or
            ProcessResponsiveness.NotApplicable)
        {
            return;
        }

        if (_active.TryGetValue(
                observation.ProcessId,
                out ProcessInstance? instance))
        {
            _active[observation.ProcessId] = instance with
            {
                Responsiveness = observation.Responsiveness,
            };
        }

        bool notResponding = observation.Responsiveness ==
            ProcessResponsiveness.NotResponding;
        await writer.WriteAsync(
                _normalizer.Normalize(
                    new DiagnosticEventDraft
                    {
                        TimestampUtc = observation.TimestampUtc,
                        CollectorId = Id,
                        Category = EventCategory.Process,
                        Severity = notResponding
                            ? DiagnosticSeverity.Warning
                            : DiagnosticSeverity.Information,
                        EventType = notResponding
                            ? "process-not-responding"
                            : "process-responsive",
                        Source = observation.ProcessName,
                        Summary = notResponding
                            ? $"{observation.ProcessName} is not responding to a window check."
                            : $"{observation.ProcessName} is responding again.",
                        DetailedDescription = notResponding
                            ? "A watched application with a top-level window did not answer a short WM_NULL probe before the configured timeout. This is an observation, not proof of a permanent hang."
                            : "A watched application that previously missed a window probe answered a later check.",
                        ProcessId = observation.ProcessId,
                        CorrelationProperties =
                            CreateCorrelationProperties(
                                observation,
                                instance,
                                wasRestart: false),
                        RawPayload = CreateRawPayload(
                            observation,
                            instance,
                            wasRestart: false),
                    }),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private DiagnosticEvent CreateProcessLifecycleEvent(
        RawProcessObservation observation,
        ProcessInstance instance,
        bool wasRestart)
    {
        bool present = observation.Kind ==
            ProcessObservationKind.Present;
        return _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                TimestampUtc = observation.TimestampUtc,
                CollectorId = Id,
                Category = EventCategory.Process,
                Severity = DiagnosticSeverity.Information,
                EventType = present
                    ? "process-observed-running"
                    : "process-started",
                Source = observation.ProcessName,
                Summary = present
                    ? $"{observation.ProcessName} was already running when monitoring began."
                    : wasRestart
                        ? $"{observation.ProcessName} started again."
                        : $"{observation.ProcessName} started.",
                DetailedDescription = present
                    ? "The watched process was found during bounded reconciliation. Its original start did not occur during this monitoring session."
                    : wasRestart
                        ? "The watched executable started within the configured restart window after an observed exit. Timing alone does not identify a cause."
                        : "Windows reported that a configured executable started.",
                ProcessId = observation.ProcessId,
                CorrelationProperties = CreateCorrelationProperties(
                    observation,
                    instance,
                    wasRestart),
                RawPayload = CreateRawPayload(
                    observation,
                    instance,
                    wasRestart),
            });
    }

    private DiagnosticEvent CreateProcessExitEvent(
        RawProcessObservation observation,
        ProcessInstance instance)
    {
        string exitCodeText = observation.ExitCodeReliable &&
                              observation.ExitCode.HasValue
            ? observation.ExitCode.Value.ToString(
                CultureInfo.InvariantCulture)
            : "unavailable";
        return _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                TimestampUtc = observation.TimestampUtc,
                CollectorId = Id,
                Category = EventCategory.Process,
                Severity = DiagnosticSeverity.Information,
                EventType = "process-exited",
                Source = observation.ProcessName,
                Summary =
                    $"{observation.ProcessName} exited (exit code {exitCodeText}).",
                DetailedDescription = observation.ExitCodeReliable
                    ? "Windows supplied an exit status for this watched process instance. A non-zero code is not labeled as a crash without independent evidence."
                    : "The watched process is no longer present, but a reliable exit status was unavailable. This event is not classified as a crash.",
                ProcessId = observation.ProcessId,
                CorrelationProperties = CreateCorrelationProperties(
                    observation,
                    instance,
                    wasRestart: false),
                RawPayload = CreateRawPayload(
                    observation,
                    instance,
                    wasRestart: false),
            });
    }

    private DiagnosticEvent CreateRestartLoopEvent(
        RawProcessObservation observation,
        DateTimeOffset[] contributingStarts) =>
        _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                TimestampUtc = observation.TimestampUtc,
                CollectorId = Id,
                Category = EventCategory.Process,
                Severity = DiagnosticSeverity.Warning,
                EventType = "process-restart-loop",
                Source = observation.ProcessName,
                Summary =
                    $"{observation.ProcessName} started {contributingStarts.Length.ToString(CultureInfo.InvariantCulture)} times in {_options.RestartLoopWindow.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} seconds.",
                DetailedDescription =
                    "Repeated starts were observed inside the configured deterministic time window. This can indicate a restart loop, but the application does not guess why it occurred.",
                ProcessId = observation.ProcessId,
                CorrelationProperties = new Dictionary<string, string>
                {
                    ["process.name"] = observation.ProcessName,
                    ["process.restart-loop"] = "true",
                    ["process.restart-count"] =
                        contributingStarts.Length.ToString(
                            CultureInfo.InvariantCulture),
                    ["process.restart-window-ms"] =
                        _options.RestartLoopWindow.TotalMilliseconds
                            .ToString("0", CultureInfo.InvariantCulture),
                },
                RawPayload = JsonSerializer.SerializeToElement(
                    new
                    {
                        processName = observation.ProcessName,
                        processId = observation.ProcessId,
                        startTimesUtc = contributingStarts,
                        windowMilliseconds =
                            _options.RestartLoopWindow.TotalMilliseconds,
                        threshold = _options.RestartLoopThreshold,
                    }),
            });

    private DiagnosticEvent CreateSourceDegradedEvent(
        DateTimeOffset timestampUtc,
        string errorCode,
        string error) =>
        _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                TimestampUtc = timestampUtc,
                CollectorId = Id,
                Category = EventCategory.CollectorHealth,
                Severity = DiagnosticSeverity.Warning,
                EventType = "process-observation-degraded",
                Source = DisplayName,
                Summary = "Watched-process monitoring is degraded.",
                DetailedDescription = error,
                CorrelationProperties = new Dictionary<string, string>
                {
                    ["collector.id"] = Id,
                    ["error.code"] = errorCode,
                },
            });

    private async Task PublishLossWarningIfNeededAsync(
        ChannelWriter<DiagnosticEvent> writer,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken)
    {
        long rejected = Interlocked.Exchange(
            ref _pendingRejectedObservationCount,
            0);

        if (rejected == 0)
        {
            return;
        }

        await writer.WriteAsync(
                _normalizer.Normalize(
                    new DiagnosticEventDraft
                    {
                        TimestampUtc = timestampUtc,
                        CollectorId = Id,
                        Category = EventCategory.CollectorHealth,
                        Severity = DiagnosticSeverity.Warning,
                        EventType = "process-observation-loss",
                        Source = DisplayName,
                        Summary =
                            $"{rejected.ToString(CultureInfo.InvariantCulture)} process observation(s) could not be queued.",
                        DetailedDescription =
                            "The native callback remained non-blocking, but the bounded process buffer was full. Review the surrounding timeline with this gap in mind.",
                        CorrelationProperties =
                            new Dictionary<string, string>
                            {
                                ["collector.id"] = Id,
                            },
                    }),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static Dictionary<string, string> CreateCorrelationProperties(
        RawProcessObservation observation,
        ProcessInstance? instance,
        bool wasRestart)
    {
        DateTimeOffset? startUtc =
            instance?.StartTimeUtc ?? observation.ProcessStartTimeUtc;
        var properties = new Dictionary<string, string>
        {
            ["process.name"] = observation.ProcessName,
            ["process.instance"] =
                $"{observation.ProcessId.ToString(CultureInfo.InvariantCulture)}@{(startUtc?.ToString("O", CultureInfo.InvariantCulture) ?? "unknown")}",
            ["process.start-time-status"] =
                instance?.StartTimeExact == true ||
                observation.ProcessStartTimeExact
                    ? "exact"
                    : "observed-fallback",
            ["process.restart"] = wasRestart ? "true" : "false",
            ["process.exit-code-status"] =
                observation.ExitCodeReliable
                    ? "available"
                    : "unknown",
        };

        if (observation.ExitCodeReliable && observation.ExitCode.HasValue)
        {
            properties["process.exit-code"] =
                observation.ExitCode.Value.ToString(
                    CultureInfo.InvariantCulture);
        }

        return properties;
    }

    private static JsonElement CreateRawPayload(
        RawProcessObservation observation,
        ProcessInstance? instance,
        bool wasRestart) =>
        JsonSerializer.SerializeToElement(
            new
            {
                processName = observation.ProcessName,
                processId = observation.ProcessId,
                processStartTimeUtc =
                    instance?.StartTimeUtc ??
                    observation.ProcessStartTimeUtc,
                processStartTimeExact =
                    instance?.StartTimeExact ??
                    observation.ProcessStartTimeExact,
                exitCode = observation.ExitCodeReliable
                    ? observation.ExitCode
                    : null,
                exitCodeStatus = observation.ExitCodeReliable
                    ? "available"
                    : "unknown",
                responsiveness = observation.Responsiveness.ToString(),
                observationSource = observation.ObservationSource,
                wasRestart,
            });

    private Queue<DateTimeOffset> GetStartHistory(string processName)
    {
        if (_recentStarts.TryGetValue(
                processName,
                out Queue<DateTimeOffset>? starts))
        {
            return starts;
        }

        starts = new Queue<DateTimeOffset>();
        _recentStarts[processName] = starts;
        return starts;
    }

    private void PruneStartHistory(
        Queue<DateTimeOffset> starts,
        DateTimeOffset currentUtc)
    {
        while (starts.Count > 0 &&
               (currentUtc - starts.Peek() >
                _options.RestartLoopWindow ||
                starts.Count > MaximumRestartSamplesPerProcess))
        {
            starts.Dequeue();
        }

        if (starts.Count < _options.RestartLoopThreshold)
        {
            string? processName = _recentStarts.FirstOrDefault(
                    pair => ReferenceEquals(pair.Value, starts))
                .Key;

            if (processName is not null)
            {
                _activeRestartLoopAlerts.Remove(processName);
            }
        }
    }

    private void RemoveUnwatchedState(
        IReadOnlyList<string> watchedNames)
    {
        var watched = new HashSet<string>(
            watchedNames,
            StringComparer.OrdinalIgnoreCase);
        int[] processIds = _active
            .Where(pair => !watched.Contains(pair.Value.ProcessName))
            .Select(pair => pair.Key)
            .ToArray();

        foreach (int processId in processIds)
        {
            _active.Remove(processId);
        }

        foreach (string name in _recentStarts.Keys
                     .Where(name => !watched.Contains(name))
                     .ToArray())
        {
            _recentStarts.Remove(name);
            _recentExits.Remove(name);
            _activeRestartLoopAlerts.Remove(name);
        }
    }

    private static bool SameInstance(
        ProcessInstance left,
        ProcessInstance right) =>
        string.Equals(
            left.ProcessName,
            right.ProcessName,
            StringComparison.OrdinalIgnoreCase) &&
        (!left.StartTimeExact ||
         !right.StartTimeExact ||
         left.StartTimeUtc == right.StartTimeUtc);

    private sealed record ProcessInstance(
        string ProcessName,
        int ProcessId,
        DateTimeOffset StartTimeUtc,
        bool StartTimeExact,
        ProcessResponsiveness Responsiveness);
}
