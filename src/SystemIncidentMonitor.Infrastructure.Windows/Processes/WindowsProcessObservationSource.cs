using System.Diagnostics;
using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;
using SystemIncidentMonitor.Core.Contracts;

namespace SystemIncidentMonitor.Infrastructure.Windows.Processes;

public sealed partial class WindowsProcessObservationSource(
    ProcessCollectorOptions options,
    IClock clock) : IProcessObservationSource
{
    private const uint WmNull = 0;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SmtoErrorOnExit = 0x0020;
    private readonly object _sync = new();
    private readonly Dictionary<int, ObservedProcess> _active = [];
    private CancellationTokenSource? _runCancellation;
    private ManagementEventWatcher? _startWatcher;
    private ManagementEventWatcher? _stopWatcher;
    private Task? _pollTask;
    private Action<RawProcessObservation>? _publish;
    private HashSet<string> _watchedNames = new(
        StringComparer.OrdinalIgnoreCase);
    private int _started;
    private int _instanceLimitReported;
    private int _pollFailureReported;
    private bool _disposed;
    private DateTimeOffset _nextResponsivenessCheckUtc;

    public int ActiveWatcherCount
    {
        get
        {
            lock (_sync)
            {
                return (_startWatcher is null ? 0 : 1) +
                    (_stopWatcher is null ? 0 : 1);
            }
        }
    }

    public async Task StartAsync(
        IReadOnlyCollection<string> executableNames,
        Action<RawProcessObservation> publish,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(executableNames);
        ArgumentNullException.ThrowIfNull(publish);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (executableNames.Count == 0)
        {
            throw new ArgumentException(
                "At least one executable name is required.",
                nameof(executableNames));
        }

        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                "The process observation source is already running.");
        }

        var linkedCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        lock (_sync)
        {
            _watchedNames = new HashSet<string>(
                executableNames,
                StringComparer.OrdinalIgnoreCase);
            _publish = publish;
            _runCancellation = linkedCancellation;
            _active.Clear();
            _nextResponsivenessCheckUtc = clock.UtcNow;
            _pollFailureReported = 0;
        }

        TryStartTraceWatchers();

        try
        {
            await PollOnceAsync(initialSnapshot: true)
                .ConfigureAwait(false);
            _pollTask = Task.Run(
                () => PollLoopAsync(linkedCancellation.Token),
                CancellationToken.None);
        }
        catch
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CancellationTokenSource? runCancellation;
        Task? pollTask;

        lock (_sync)
        {
            runCancellation = _runCancellation;
            pollTask = _pollTask;
            _runCancellation = null;
            _pollTask = null;
        }

        if (runCancellation is null)
        {
            return;
        }

        runCancellation.Cancel();
        StopTraceWatchers();

        if (pollTask is not null)
        {
            try
            {
                await pollTask.WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
                when (runCancellation?.IsCancellationRequested == true)
            {
            }
        }

        lock (_sync)
        {
            _active.Clear();
            _watchedNames.Clear();
            _publish = null;
        }

        runCancellation.Dispose();
        Interlocked.Exchange(ref _started, 0);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        using var timeout = new CancellationTokenSource(options.StopTimeout);
        await StopAsync(timeout.Token).ConfigureAwait(false);
    }

    private void TryStartTraceWatchers()
    {
        ManagementEventWatcher? startWatcher = null;
        ManagementEventWatcher? stopWatcher = null;
#pragma warning disable CA1031 // WMI failure intentionally degrades to bounded polling.
        try
        {
            string predicate = string.Join(
                " OR ",
                _watchedNames.Select(
                    name => $"ProcessName = \"{name}\""));
            startWatcher = new ManagementEventWatcher(
                new WqlEventQuery(
                    $"SELECT * FROM Win32_ProcessStartTrace WHERE {predicate}"));
            stopWatcher = new ManagementEventWatcher(
                new WqlEventQuery(
                    $"SELECT * FROM Win32_ProcessStopTrace WHERE {predicate}"));
            startWatcher.EventArrived += OnStartTrace;
            stopWatcher.EventArrived += OnStopTrace;
            startWatcher.Stopped += OnTraceStopped;
            stopWatcher.Stopped += OnTraceStopped;
            startWatcher.Start();
            stopWatcher.Start();

            lock (_sync)
            {
                _startWatcher = startWatcher;
                _stopWatcher = stopWatcher;
            }
        }
        catch (Exception exception)
        {
            StopAndDispose(startWatcher, OnStartTrace);
            StopAndDispose(stopWatcher, OnStopTrace);
            PublishDegraded(
                "process-trace-unavailable",
                $"WMI process trace is unavailable ({exception.GetType().Name}); one-second watched-name polling remains active.");
        }
#pragma warning restore CA1031
    }

    private void StopTraceWatchers()
    {
        ManagementEventWatcher? startWatcher;
        ManagementEventWatcher? stopWatcher;

        lock (_sync)
        {
            startWatcher = _startWatcher;
            stopWatcher = _stopWatcher;
            _startWatcher = null;
            _stopWatcher = null;
        }

        StopAndDispose(startWatcher, OnStartTrace);
        StopAndDispose(stopWatcher, OnStopTrace);
    }

    private void StopAndDispose(
        ManagementEventWatcher? watcher,
        EventArrivedEventHandler handler)
    {
        if (watcher is null)
        {
            return;
        }

        watcher.EventArrived -= handler;
        watcher.Stopped -= OnTraceStopped;
#pragma warning disable CA1031 // Cleanup continues even if WMI is already unavailable.
        try
        {
            watcher.Stop();
        }
        catch
        {
        }
#pragma warning restore CA1031
        watcher.Dispose();
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(options.PollingInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken)
                       .ConfigureAwait(false))
            {
                try
                {
                    await PollOnceAsync(initialSnapshot: false)
                        .ConfigureAwait(false);
                }
#pragma warning disable CA1031 // A failed sample is visible; later bounded samples continue.
                catch (Exception exception)
                {
                    if (Interlocked.Exchange(
                            ref _pollFailureReported,
                            1) == 0)
                    {
                        PublishDegraded(
                            "process-polling-sample-failed",
                            $"A watched-process polling sample failed ({exception.GetType().Name}); later bounded samples will continue.");
                    }
                }
#pragma warning restore CA1031
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private Task PollOnceAsync(bool initialSnapshot)
    {
        DateTimeOffset observedUtc = clock.UtcNow;
        bool checkResponsiveness =
            observedUtc >= _nextResponsivenessCheckUtc;
        var current = new Dictionary<int, ObservedProcess>();
        bool instanceLimitReached = false;

        foreach (string executableName in _watchedNames)
        {
            string processName =
                Path.GetFileNameWithoutExtension(executableName);

            foreach (Process process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    if (current.Count >= options.MaximumTrackedInstances)
                    {
                        instanceLimitReached = true;
                        continue;
                    }

                    ObservedProcess? observed = TrySnapshot(
                        process,
                        executableName,
                        observedUtc,
                        checkResponsiveness);

                    if (observed is not null)
                    {
                        current[observed.ProcessId] = observed;
                    }
                }
            }
        }

        if (instanceLimitReached)
        {
            if (Interlocked.Exchange(ref _instanceLimitReported, 1) == 0)
            {
                PublishDegraded(
                    "process-instance-limit",
                    $"More than {options.MaximumTrackedInstances} watched process instances were present; additional instances were not retained.");
            }
        }
        else
        {
            Interlocked.Exchange(ref _instanceLimitReported, 0);
        }

        List<RawProcessObservation> observations = [];

        lock (_sync)
        {
            foreach (ObservedProcess observed in current.Values)
            {
                if (!_active.TryGetValue(
                        observed.ProcessId,
                        out ObservedProcess? previous) ||
                    IsDifferentInstance(previous, observed))
                {
                    observations.Add(
                        ToObservation(
                            observed,
                            initialSnapshot
                                ? ProcessObservationKind.Present
                                : ProcessObservationKind.Started,
                            observedUtc,
                            "process-polling"));
                }
                else if (checkResponsiveness &&
                         observed.Responsiveness !=
                         ProcessResponsiveness.Unknown &&
                         observed.Responsiveness != previous.Responsiveness)
                {
                    observations.Add(
                        ToObservation(
                            observed,
                            ProcessObservationKind.ResponsivenessChanged,
                            observedUtc,
                            "window-responsiveness-check"));
                }
            }

            foreach (ObservedProcess previous in _active.Values)
            {
                if (!current.ContainsKey(previous.ProcessId))
                {
                    observations.Add(
                        new RawProcessObservation(
                            ProcessObservationKind.Exited,
                            observedUtc,
                            previous.ProcessName,
                            previous.ProcessId,
                            previous.StartTimeUtc,
                            previous.StartTimeExact,
                            ExitCode: null,
                            ExitCodeReliable: false,
                            previous.Responsiveness,
                            "process-polling"));
                }
            }

            _active.Clear();

            foreach ((int processId, ObservedProcess observed) in current)
            {
                _active[processId] = observed;
            }

            if (checkResponsiveness)
            {
                _nextResponsivenessCheckUtc =
                    observedUtc + options.ResponsivenessInterval;
            }
        }

        foreach (RawProcessObservation observation in observations)
        {
            Publish(observation);
        }

        return Task.CompletedTask;
    }

    private ObservedProcess? TrySnapshot(
        Process process,
        string executableName,
        DateTimeOffset observedUtc,
        bool checkResponsiveness)
    {
        try
        {
            int processId = process.Id;
            DateTimeOffset startTimeUtc;
            bool startTimeExact;

            try
            {
                startTimeUtc = new DateTimeOffset(process.StartTime)
                    .ToUniversalTime();
                startTimeExact = true;
            }
            catch (InvalidOperationException)
            {
                lock (_sync)
                {
                    if (_active.TryGetValue(
                            processId,
                            out ObservedProcess? existing))
                    {
                        startTimeUtc = existing.StartTimeUtc;
                        startTimeExact = existing.StartTimeExact;
                    }
                    else
                    {
                        startTimeUtc = observedUtc;
                        startTimeExact = false;
                    }
                }
            }
            catch (Win32Exception)
            {
                lock (_sync)
                {
                    if (_active.TryGetValue(
                            processId,
                            out ObservedProcess? existing))
                    {
                        startTimeUtc = existing.StartTimeUtc;
                        startTimeExact = existing.StartTimeExact;
                    }
                    else
                    {
                        startTimeUtc = observedUtc;
                        startTimeExact = false;
                    }
                }
            }

            ProcessResponsiveness responsiveness =
                ProcessResponsiveness.Unknown;

            if (checkResponsiveness)
            {
                nint windowHandle = process.MainWindowHandle;
                responsiveness = windowHandle == nint.Zero
                    ? ProcessResponsiveness.NotApplicable
                    : CheckWindowResponsiveness(windowHandle);
            }

            return new ObservedProcess(
                executableName,
                processId,
                startTimeUtc,
                startTimeExact,
                responsiveness);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private ProcessResponsiveness CheckWindowResponsiveness(
        nint windowHandle)
    {
        nint result = SendMessageTimeout(
            windowHandle,
            WmNull,
            0,
            0,
            SmtoAbortIfHung | SmtoErrorOnExit,
            checked((uint)options.ResponsivenessTimeout.TotalMilliseconds),
            out _);
        if (result != nint.Zero)
        {
            return ProcessResponsiveness.Responsive;
        }

        return Marshal.GetLastPInvokeError() == 1_460
            ? ProcessResponsiveness.NotResponding
            : ProcessResponsiveness.Unknown;
    }

    private void OnStartTrace(
        object sender,
        EventArrivedEventArgs eventArgs)
    {
#pragma warning disable CA1031 // A malformed callback must not escape a WMI thread.
        try
        {
            using ManagementBaseObject value = eventArgs.NewEvent;
            string? processName = value["ProcessName"] as string;

            if (string.IsNullOrWhiteSpace(processName) ||
                !_watchedNames.Contains(processName))
            {
                return;
            }

            int processId = Convert.ToInt32(
                value["ProcessID"],
                System.Globalization.CultureInfo.InvariantCulture);
            DateTimeOffset timestampUtc = GetTraceTimestamp(value);
            var observed = new ObservedProcess(
                processName,
                processId,
                timestampUtc,
                StartTimeExact: true,
                ProcessResponsiveness.Unknown);
            bool publish;
            bool atLimit;

            lock (_sync)
            {
                atLimit = !_active.ContainsKey(processId) &&
                    _active.Count >= options.MaximumTrackedInstances;
                if (atLimit)
                {
                    publish = false;
                }
                else
                {
                    publish = !_active.TryGetValue(
                            processId,
                            out ObservedProcess? previous) ||
                        IsDifferentInstance(previous, observed);
                    _active[processId] = observed;
                }
            }

            if (atLimit)
            {
                if (Interlocked.Exchange(
                        ref _instanceLimitReported,
                        1) == 0)
                {
                    PublishDegraded(
                        "process-instance-limit",
                        $"More than {options.MaximumTrackedInstances} watched process instances were reported; additional instances were not retained.");
                }

                return;
            }

            if (publish)
            {
                Publish(
                    ToObservation(
                        observed,
                        ProcessObservationKind.Started,
                        timestampUtc,
                        "wmi-process-start-trace"));
            }
        }
        catch (Exception exception)
        {
            PublishDegraded(
                "process-start-trace-record-invalid",
                $"A process-start trace record could not be read ({exception.GetType().Name}); polling reconciliation remains active.");
        }
#pragma warning restore CA1031
    }

    private void OnTraceStopped(
        object sender,
        StoppedEventArgs eventArgs)
    {
        _ = sender;
        PublishDegraded(
            "process-trace-stopped",
            $"A WMI process trace stopped with status {eventArgs.Status}; watched-name polling remains active.");
    }

    private void OnStopTrace(
        object sender,
        EventArrivedEventArgs eventArgs)
    {
#pragma warning disable CA1031 // A malformed callback must not escape a WMI thread.
        try
        {
            using ManagementBaseObject value = eventArgs.NewEvent;
            string? processName = value["ProcessName"] as string;

            if (string.IsNullOrWhiteSpace(processName) ||
                !_watchedNames.Contains(processName))
            {
                return;
            }

            int processId = Convert.ToInt32(
                value["ProcessID"],
                System.Globalization.CultureInfo.InvariantCulture);
            DateTimeOffset timestampUtc = GetTraceTimestamp(value);
            ObservedProcess? previous;

            lock (_sync)
            {
                _active.Remove(processId, out previous);
            }

            object? exitStatusValue = value["ExitStatus"];
            uint? exitCode = exitStatusValue is null
                ? null
                : Convert.ToUInt32(
                    exitStatusValue,
                    System.Globalization.CultureInfo.InvariantCulture);
            Publish(
                new RawProcessObservation(
                    ProcessObservationKind.Exited,
                    timestampUtc,
                    processName,
                    processId,
                    previous?.StartTimeUtc,
                    previous?.StartTimeExact ?? false,
                    exitCode,
                    ExitCodeReliable: exitCode.HasValue,
                    previous?.Responsiveness ??
                    ProcessResponsiveness.Unknown,
                    "wmi-process-stop-trace"));
        }
        catch (Exception exception)
        {
            PublishDegraded(
                "process-stop-trace-record-invalid",
                $"A process-stop trace record could not be read ({exception.GetType().Name}); polling reconciliation remains active.");
        }
#pragma warning restore CA1031
    }

    private static DateTimeOffset GetTraceTimestamp(
        ManagementBaseObject value)
    {
        object? raw = value["TIME_CREATED"];

        if (raw is not null)
        {
            ulong fileTime = Convert.ToUInt64(
                raw,
                System.Globalization.CultureInfo.InvariantCulture);

            if (fileTime <= long.MaxValue)
            {
                return DateTimeOffset.FromFileTime((long)fileTime)
                    .ToUniversalTime();
            }
        }

        return DateTimeOffset.UtcNow;
    }

    private void PublishDegraded(
        string errorCode,
        string sanitizedError) =>
        Publish(
            new RawProcessObservation(
                ProcessObservationKind.SourceDegraded,
                clock.UtcNow,
                string.Empty,
                0,
                ProcessStartTimeUtc: null,
                ProcessStartTimeExact: false,
                ExitCode: null,
                ExitCodeReliable: false,
                ProcessResponsiveness.Unknown,
                "windows-process-observation",
                errorCode,
                sanitizedError));

    private void Publish(RawProcessObservation observation)
    {
        Action<RawProcessObservation>? publish;

        lock (_sync)
        {
            publish = _publish;
        }

        publish?.Invoke(observation);
    }

    private static RawProcessObservation ToObservation(
        ObservedProcess process,
        ProcessObservationKind kind,
        DateTimeOffset timestampUtc,
        string source) =>
        new(
            kind,
            timestampUtc,
            process.ProcessName,
            process.ProcessId,
            process.StartTimeUtc,
            process.StartTimeExact,
            ExitCode: null,
            ExitCodeReliable: false,
            process.Responsiveness,
            source);

    private static bool IsDifferentInstance(
        ObservedProcess left,
        ObservedProcess right) =>
        !string.Equals(
            left.ProcessName,
            right.ProcessName,
            StringComparison.OrdinalIgnoreCase) ||
        left.StartTimeExact &&
        right.StartTimeExact &&
        left.StartTimeUtc != right.StartTimeUtc;

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SendMessageTimeout(
        nint windowHandle,
        uint message,
        nuint wParam,
        nint lParam,
        uint flags,
        uint timeoutMilliseconds,
        out nuint result);

    private sealed record ObservedProcess(
        string ProcessName,
        int ProcessId,
        DateTimeOffset StartTimeUtc,
        bool StartTimeExact,
        ProcessResponsiveness Responsiveness);
}
