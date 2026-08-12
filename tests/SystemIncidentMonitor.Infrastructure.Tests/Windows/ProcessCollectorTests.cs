using System.Threading.Channels;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Services;
using SystemIncidentMonitor.Infrastructure.Windows.Processes;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Windows;

public sealed class ProcessCollectorTests
{
    [Fact]
    public async Task StartAndUnknownExitUsePidPlusStartWithoutClaimingCrash()
    {
        var source = new FakeProcessObservationSource();
        await using ProcessCollector collector = CreateCollector(source);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);
        DateTimeOffset startUtc = DateTimeOffset.Parse(
            "2026-08-03T10:00:00.123Z",
            System.Globalization.CultureInfo.InvariantCulture);

        source.Emit(CreateStart(startUtc, processId: 411));
        source.Emit(
            new RawProcessObservation(
                ProcessObservationKind.Exited,
                startUtc.AddSeconds(1),
                "watched.exe",
                411,
                startUtc,
                ProcessStartTimeExact: true,
                ExitCode: null,
                ExitCodeReliable: false,
                ProcessResponsiveness.Unknown,
                "test-source"));

        DiagnosticEvent started = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);
        DiagnosticEvent exited = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal("process-started", started.EventType);
        Assert.Equal(411, started.ProcessId);
        Assert.Contains(
            startUtc.ToString("O"),
            started.CorrelationProperties["process.instance"],
            StringComparison.Ordinal);
        Assert.Equal("process-exited", exited.EventType);
        Assert.Equal(
            "unknown",
            exited.CorrelationProperties["process.exit-code-status"]);
        Assert.Contains(
            "not classified as a crash",
            exited.DetailedDescription,
            StringComparison.OrdinalIgnoreCase);

        await StopCollectorAsync(collector, runTask, cancellation);
    }

    [Fact]
    public async Task ReliableExitStatusIsPreservedWithoutCrashInference()
    {
        var source = new FakeProcessObservationSource();
        await using ProcessCollector collector = CreateCollector(source);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);
        DateTimeOffset startUtc = DateTimeOffset.Parse(
            "2026-08-03T11:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture);

        source.Emit(CreateStart(startUtc, 52));
        _ = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);
        source.Emit(
            new RawProcessObservation(
                ProcessObservationKind.Exited,
                startUtc.AddMilliseconds(250),
                "watched.exe",
                52,
                startUtc,
                ProcessStartTimeExact: true,
                ExitCode: 5,
                ExitCodeReliable: true,
                ProcessResponsiveness.Unknown,
                "wmi-process-stop-trace"));
        DiagnosticEvent exited = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal("5", exited.CorrelationProperties["process.exit-code"]);
        Assert.Equal(DiagnosticSeverity.Information, exited.Severity);
        Assert.DoesNotContain(
            "crashed",
            exited.Summary,
            StringComparison.OrdinalIgnoreCase);

        await StopCollectorAsync(collector, runTask, cancellation);
    }

    [Fact]
    public async Task RapidShortLivedInstancesProduceOneDeterministicLoopWarning()
    {
        var source = new FakeProcessObservationSource();
        await using ProcessCollector collector = CreateCollector(
            source,
            new ProcessCollectorOptions(
                restartLoopThreshold: 3,
                restartLoopWindow: TimeSpan.FromSeconds(10)));
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);
        DateTimeOffset origin = DateTimeOffset.Parse(
            "2026-08-03T12:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture);

        for (int index = 0; index < 4; index++)
        {
            DateTimeOffset startUtc = origin.AddSeconds(index * 2);
            int processId = 100 + index;
            source.Emit(CreateStart(startUtc, processId));
            source.Emit(
                new RawProcessObservation(
                    ProcessObservationKind.Exited,
                    startUtc.AddMilliseconds(100),
                    "watched.exe",
                    processId,
                    startUtc,
                    ProcessStartTimeExact: true,
                    ExitCode: 0,
                    ExitCodeReliable: true,
                    ProcessResponsiveness.Unknown,
                    "test-source"));
        }

        var events = new List<DiagnosticEvent>();

        while (events.Count < 9)
        {
            events.Add(
                await output.Reader.ReadAsync(
                    TestContext.Current.CancellationToken));
        }

        DiagnosticEvent warning = Assert.Single(
            events,
            diagnosticEvent =>
                diagnosticEvent.EventType == "process-restart-loop");
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(
            "3",
            warning.CorrelationProperties["process.restart-count"]);
        Assert.Equal(
            4,
            events.Count(
                diagnosticEvent =>
                    diagnosticEvent.EventType == "process-started"));

        await StopCollectorAsync(collector, runTask, cancellation);
    }

    [Fact]
    public async Task SourceFailureIsVisibleAndDoesNotEndCollector()
    {
        var source = new FakeProcessObservationSource();
        var health = new RecordingHealthReporter();
        await using ProcessCollector collector = CreateCollector(
            source,
            healthReporter: health);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);

        source.Emit(
            new RawProcessObservation(
                ProcessObservationKind.SourceDegraded,
                DateTimeOffset.UtcNow,
                string.Empty,
                0,
                null,
                false,
                null,
                false,
                ProcessResponsiveness.Unknown,
                "test-source",
                "wmi-unavailable",
                "WMI unavailable; polling active."));
        DiagnosticEvent warning = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(
            "process-observation-degraded",
            warning.EventType);
        Assert.Equal(CollectorStatus.Degraded, collector.Status);
        Assert.Equal("wmi-unavailable", health.LastErrorCode);
        Assert.False(runTask.IsCompleted);

        await StopCollectorAsync(collector, runTask, cancellation);
    }

    [Fact]
    public async Task InstanceStateIsBoundedAndLimitIsVisible()
    {
        var source = new FakeProcessObservationSource();
        var health = new RecordingHealthReporter();
        await using ProcessCollector collector = CreateCollector(
            source,
            new ProcessCollectorOptions(maximumTrackedInstances: 1),
            health);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);
        DateTimeOffset origin = DateTimeOffset.Parse(
            "2026-08-03T13:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture);

        source.Emit(CreateStart(origin, 1));
        source.Emit(CreateStart(origin.AddSeconds(1), 2));
        DiagnosticEvent first = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);
        DiagnosticEvent limit = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal("process-started", first.EventType);
        Assert.Equal("process-observation-degraded", limit.EventType);
        Assert.Equal("process-instance-limit", health.LastErrorCode);
        Assert.Equal(CollectorStatus.Degraded, collector.Status);

        await StopCollectorAsync(collector, runTask, cancellation);
    }

    [Fact]
    public async Task ResponsivenessPublishesOnlyMeaningfulTransitions()
    {
        var source = new FakeProcessObservationSource();
        await using ProcessCollector collector = CreateCollector(source);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);
        DateTimeOffset timestamp = DateTimeOffset.Parse(
            "2026-08-03T14:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture);

        source.Emit(
            CreateResponsiveness(
                timestamp,
                ProcessResponsiveness.NotApplicable));
        source.Emit(
            CreateResponsiveness(
                timestamp.AddSeconds(5),
                ProcessResponsiveness.NotResponding));
        source.Emit(
            CreateResponsiveness(
                timestamp.AddSeconds(10),
                ProcessResponsiveness.Responsive));

        DiagnosticEvent unresponsive = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);
        DiagnosticEvent recovered = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal("process-not-responding", unresponsive.EventType);
        Assert.Equal(DiagnosticSeverity.Warning, unresponsive.Severity);
        Assert.Equal("process-responsive", recovered.EventType);
        Assert.Equal(
            DiagnosticSeverity.Information,
            recovered.Severity);
        Assert.False(output.Reader.TryRead(out _));

        await StopCollectorAsync(collector, runTask, cancellation);
    }

    private static ProcessCollector CreateCollector(
        IProcessObservationSource source,
        ProcessCollectorOptions? options = null,
        ICollectorHealthReporter? healthReporter = null)
    {
        var registry = new WatchedProcessRegistry(
            new WatchedProcessRegistryOptions(["watched.exe"]));
        return new ProcessCollector(
            options ?? new ProcessCollectorOptions(),
            registry,
            source,
            new DiagnosticEventNormalizer(
                new SystemClock(),
                new Version7EventIdGenerator()),
            healthReporter ?? new RecordingHealthReporter());
    }

    private static RawProcessObservation CreateStart(
        DateTimeOffset timestampUtc,
        int processId) =>
        new(
            ProcessObservationKind.Started,
            timestampUtc,
            "watched.exe",
            processId,
            timestampUtc,
            ProcessStartTimeExact: true,
            ExitCode: null,
            ExitCodeReliable: false,
            ProcessResponsiveness.Unknown,
            "test-source");

    private static RawProcessObservation CreateResponsiveness(
        DateTimeOffset timestampUtc,
        ProcessResponsiveness responsiveness) =>
        new(
            ProcessObservationKind.ResponsivenessChanged,
            timestampUtc,
            "watched.exe",
            88,
            timestampUtc.AddMinutes(-1),
            ProcessStartTimeExact: true,
            ExitCode: null,
            ExitCodeReliable: false,
            responsiveness,
            "test-source");

    private static async Task StopCollectorAsync(
        ProcessCollector collector,
        Task runTask,
        CancellationTokenSource cancellation)
    {
        cancellation.Cancel();
        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await collector.StopAsync(timeout.Token);

        try
        {
            await runTask.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
            when (cancellation.IsCancellationRequested)
        {
        }
    }

    private sealed class FakeProcessObservationSource :
        IProcessObservationSource
    {
        private readonly TaskCompletionSource _started = new(
            TaskCreationOptions.RunContinuationsAsynchronously);
        private Action<RawProcessObservation>? _publish;

        public Task Started => _started.Task;

        public int ActiveWatcherCount => _publish is null ? 0 : 2;

        public Task StartAsync(
            IReadOnlyCollection<string> executableNames,
            Action<RawProcessObservation> publish,
            CancellationToken cancellationToken)
        {
            Assert.Equal(["watched.exe"], executableNames);
            cancellationToken.ThrowIfCancellationRequested();
            _publish = publish;
            _started.TrySetResult();
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _publish = null;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _publish = null;
            return ValueTask.CompletedTask;
        }

        public void Emit(RawProcessObservation observation) =>
            Assert.IsType<Action<RawProcessObservation>>(_publish)(
                observation);
    }

    private sealed class RecordingHealthReporter :
        ICollectorHealthReporter
    {
        public string? LastErrorCode { get; private set; }

        public void ReportRunning(string collectorId)
        {
            _ = collectorId;
            LastErrorCode = null;
        }

        public void ReportDegraded(
            string collectorId,
            string errorCode,
            string sanitizedError)
        {
            _ = collectorId;
            _ = sanitizedError;
            LastErrorCode = errorCode;
        }
    }
}
