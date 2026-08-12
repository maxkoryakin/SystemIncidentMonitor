using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Services;
using SystemIncidentMonitor.Infrastructure.Windows.EventLogs;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Windows;

public sealed class WindowsEventLogCollectorTests
{
    [Fact]
    public async Task RecordIsNormalizedRedactedAllowlistedAndDisposed()
    {
        DateTimeOffset timestamp = DateTimeOffset.Parse(
            "2026-08-03T14:15:16.7894Z",
            System.Globalization.CultureInfo.InvariantCulture);
        var definition = new EventLogSubscriptionDefinition(
            "system",
            "System",
            allowlistedProperties:
            [
                new EventLogPropertySelection("selected-path", 0),
                new EventLogPropertySelection("unsupported-value", 1),
            ]);
        var source = new FakeEventLogSubscription();
        await using WindowsEventLogCollector collector =
            CreateCollector(definition, source);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.WaitUntilStartedAsync();
        Guid activityId = Guid.NewGuid();
        var record = new FakeEventLogRecord(
            new EventLogRecordSnapshot(
                timestamp,
                "System",
                "Example.Provider",
                219,
                level: 2,
                "Error",
                recordId: 481,
                processId: 321,
                threadId: 654,
                activityId,
                relatedActivityId: null,
                task: 7,
                taskDisplayName: "Example task",
                opcode: 1,
                opcodeDisplayName: "Start",
                formattedDescription:
                    @"Failed for C:\Users\Alice\case.txt at 192.168.10.12.",
                formattedDescriptionAvailable: true,
                propertyValues:
                    new Dictionary<int, object?>
                    {
                        [0] = @"C:\Users\Alice\selected.txt",
                        [1] = new byte[] { 1, 2, 3 },
                    }));

        source.Emit(record);
        DiagnosticEvent diagnosticEvent = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("event-log-record", diagnosticEvent.EventType);
        Assert.Equal(EventCategory.EventLog, diagnosticEvent.Category);
        Assert.Equal(DiagnosticSeverity.Error, diagnosticEvent.Severity);
        Assert.Equal("Example.Provider", diagnosticEvent.Source);
        Assert.Equal("Example.Provider", diagnosticEvent.ProviderName);
        Assert.Equal(219, diagnosticEvent.WindowsEventId);
        Assert.Equal(321, diagnosticEvent.ProcessId);
        Assert.Equal(
            timestamp.ToUniversalTime().Ticks / TimeSpan.TicksPerMillisecond,
            diagnosticEvent.TimestampUtc.Ticks / TimeSpan.TicksPerMillisecond);
        Assert.DoesNotContain("Alice", diagnosticEvent.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("192.168.10.12", diagnosticEvent.Summary, StringComparison.Ordinal);
        Assert.Equal(
            activityId.ToString("D"),
            diagnosticEvent.CorrelationProperties["event.activity-id"]);
        JsonElement raw = Assert.IsType<JsonElement>(
            diagnosticEvent.RawPayload);
        Assert.False(raw.GetProperty("rawXmlIncluded").GetBoolean());
        Assert.Equal(
            "[redacted-user-path]",
            raw.GetProperty("allowlistedProperties")
                .GetProperty("selected-path")
                .GetString());
        Assert.Equal(
            JsonValueKind.Null,
            raw.GetProperty("allowlistedProperties")
                .GetProperty("unsupported-value")
                .ValueKind);
        Assert.Equal(1, record.DisposeCount);
        Assert.False(collector.RequiresAdministrator);

        await StopCollectorAsync(collector, runTask);
    }

    [Theory]
    [InlineData("channel-disabled")]
    [InlineData("channel-missing")]
    [InlineData("channel-access-denied")]
    [InlineData("query-invalid")]
    public async Task PermanentStartupFailureIsVisibleWithoutRetryChurn(
        string reasonCode)
    {
        var failure = new EventLogSubscriptionFailure(
            reasonCode,
            "The configured Event Log subscription is unavailable.",
            retryable: false);
        var source = new FakeEventLogSubscription
        {
            StartException = new EventLogSubscriptionException(failure),
        };
        var health = new RecordingHealthReporter();
        await using WindowsEventLogCollector collector =
            CreateCollector(
                new EventLogSubscriptionDefinition(
                    "disabled",
                    "Example/Disabled"),
                source,
                healthReporter: health);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);

        DiagnosticEvent warning = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            "event-log-subscription-degraded",
            warning.EventType);
        Assert.Equal(CollectorStatus.Degraded, collector.Status);
        Assert.Equal(1, source.StartCount);
        Assert.False(runTask.IsCompleted);
        Assert.Equal(reasonCode, health.LastErrorCode);

        await StopCollectorAsync(collector, runTask);
        Assert.Equal(0, source.ActiveWatcherCount);
    }

    [Fact]
    public async Task RetryableRuntimeFailureEndsOnlyThisCollectorRun()
    {
        var source = new FakeEventLogSubscription();
        var health = new RecordingHealthReporter();
        await using WindowsEventLogCollector collector =
            CreateCollector(
                new EventLogSubscriptionDefinition(
                    "application",
                    "Application"),
                source,
                healthReporter: health);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.WaitUntilStartedAsync();

        source.Fail(
            new EventLogSubscriptionFailure(
                "watcher-failed",
                "The watcher stopped unexpectedly.",
                retryable: true));

        DiagnosticEvent warning = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);
        EventLogSubscriptionException exception =
            await Assert.ThrowsAsync<EventLogSubscriptionException>(
                () => runTask);

        Assert.Equal("event-log-subscription-degraded", warning.EventType);
        Assert.Equal("watcher-failed", exception.Failure.ReasonCode);
        Assert.Equal("watcher-failed", health.LastErrorCode);
        Assert.Equal(0, source.ActiveWatcherCount);
        Assert.Equal(CollectorStatus.Stopped, collector.Status);
    }

    [Fact]
    public async Task UnreadableRecordIsDisposedAndDoesNotStopSubscription()
    {
        var source = new FakeEventLogSubscription();
        await using WindowsEventLogCollector collector =
            CreateCollector(
                new EventLogSubscriptionDefinition(
                    "system",
                    "System"),
                source);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.WaitUntilStartedAsync();
        var unreadable = new FakeEventLogRecord(
            () => throw new InvalidOperationException(
                "Simulated malformed record."));

        source.Emit(unreadable);
        DiagnosticEvent warning = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("event-log-record-unreadable", warning.EventType);
        Assert.Equal(1, unreadable.DisposeCount);
        Assert.Equal(1, source.ActiveWatcherCount);
        Assert.False(runTask.IsCompleted);

        await StopCollectorAsync(collector, runTask);
    }

    [Fact]
    public async Task RedactionFailureOmitsTextAndKeepsCoreMetadata()
    {
        var definition = new EventLogSubscriptionDefinition(
            "system",
            "System",
            allowlistedProperties:
            [
                new EventLogPropertySelection("selected-text", 0),
            ]);
        var source = new FakeEventLogSubscription();
        var health = new RecordingHealthReporter();
        await using WindowsEventLogCollector collector =
            CreateCollector(
                definition,
                source,
                healthReporter: health,
                redactionService: new ThrowingRedactionService());
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.WaitUntilStartedAsync();
        var record = new FakeEventLogRecord(
            new EventLogRecordSnapshot(
                DateTimeOffset.UtcNow,
                "System",
                "Safe.Provider",
                42,
                level: 3,
                "Warning",
                recordId: 3,
                processId: null,
                threadId: null,
                activityId: null,
                relatedActivityId: null,
                task: null,
                taskDisplayName: null,
                opcode: null,
                opcodeDisplayName: null,
                "sensitive formatted message",
                formattedDescriptionAvailable: true,
                propertyValues:
                    new Dictionary<int, object?>
                    {
                        [0] = "sensitive selected value",
                    }));

        source.Emit(record);
        DiagnosticEvent diagnosticEvent = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);

        Assert.Contains(
            "Safe.Provider event 42",
            diagnosticEvent.Summary,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "sensitive",
            diagnosticEvent.DetailedDescription,
            StringComparison.OrdinalIgnoreCase);
        JsonElement raw = Assert.IsType<JsonElement>(
            diagnosticEvent.RawPayload);
        Assert.Equal(
            JsonValueKind.Null,
            raw.GetProperty("allowlistedProperties")
                .GetProperty("selected-text")
                .ValueKind);
        Assert.Equal(
            "event-text-redaction-failed",
            health.LastErrorCode);
        Assert.False(runTask.IsCompleted);

        await StopCollectorAsync(collector, runTask);
    }

    [Fact]
    public async Task AllowlistedUnicodeValuesStayWithinRawPayloadLimit()
    {
        EventLogPropertySelection[] selections = Enumerable
            .Range(0, 32)
            .Select(index =>
                new EventLogPropertySelection(
                    $"value-{index}",
                    index))
            .ToArray();
        IReadOnlyDictionary<int, object?> values = Enumerable
            .Range(0, 32)
            .ToDictionary(
                index => index,
                _ => (object?)new string('\u754c', 1_024));
        var definition = new EventLogSubscriptionDefinition(
            "system",
            "System",
            allowlistedProperties: selections);
        var source = new FakeEventLogSubscription();
        await using WindowsEventLogCollector collector =
            CreateCollector(definition, source);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.WaitUntilStartedAsync();
        var record = new FakeEventLogRecord(
            new EventLogRecordSnapshot(
                DateTimeOffset.UtcNow,
                "System",
                "Safe.Provider",
                42,
                level: 4,
                "Information",
                recordId: 4,
                processId: null,
                threadId: null,
                activityId: null,
                relatedActivityId: null,
                task: null,
                taskDisplayName: null,
                opcode: null,
                opcodeDisplayName: null,
                formattedDescription: null,
                formattedDescriptionAvailable: false,
                propertyValues: values));

        source.Emit(record);
        DiagnosticEvent diagnosticEvent = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);
        JsonElement raw = Assert.IsType<JsonElement>(
            diagnosticEvent.RawPayload);

        Assert.True(
            Encoding.UTF8.GetByteCount(raw.GetRawText()) <=
            DiagnosticEventSchema.MaximumRawPayloadBytes);
        int selectedValueBytes = raw
            .GetProperty("allowlistedProperties")
            .EnumerateObject()
            .Where(property =>
                property.Value.ValueKind == JsonValueKind.String)
            .Sum(property =>
                Encoding.UTF8.GetByteCount(
                    property.Value.GetString()!));
        Assert.True(selectedValueBytes <= 16_384);

        await StopCollectorAsync(collector, runTask);
    }

    [Fact]
    public async Task ConcurrentStartIsRejectedAndRestartHasOneWatcher()
    {
        var source = new FakeEventLogSubscription();
        await using WindowsEventLogCollector collector =
            CreateCollector(
                new EventLogSubscriptionDefinition(
                    "system",
                    "System"),
                source);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();

        using (var firstCancellation = new CancellationTokenSource())
        {
            Task firstRun = collector.StartAsync(
                output.Writer,
                firstCancellation.Token);
            await source.WaitUntilStartedAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => collector.StartAsync(
                    output.Writer,
                    firstCancellation.Token));
            Assert.Equal(1, source.StartCount);
            Assert.Equal(1, source.ActiveWatcherCount);
            await StopCollectorAsync(collector, firstRun);
        }

        using (var secondCancellation = new CancellationTokenSource())
        {
            Task secondRun = collector.StartAsync(
                output.Writer,
                secondCancellation.Token);
            await source.WaitForStartCountAsync(2);
            Assert.Equal(1, source.ActiveWatcherCount);
            await StopCollectorAsync(collector, secondRun);
        }

        Assert.Equal(2, source.StartCount);
        Assert.Equal(0, source.ActiveWatcherCount);
    }

    [Fact]
    public async Task FullCallbackBufferDisposesRejectedRecordAndReportsLoss()
    {
        var source = new FakeEventLogSubscription();
        var captureEntered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseCapture = new ManualResetEventSlim();
        var first = new FakeEventLogRecord(
            () =>
            {
                captureEntered.TrySetResult();
                releaseCapture.Wait(
                    TestContext.Current.CancellationToken);
                return CreateSnapshot("first");
            });
        var second = new FakeEventLogRecord(
            CreateSnapshot("second"));
        var rejected = new FakeEventLogRecord(
            CreateSnapshot("rejected"));
        await using WindowsEventLogCollector collector =
            CreateCollector(
                new EventLogSubscriptionDefinition(
                    "system",
                    "System"),
                source,
                callbackCapacity: 1);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.WaitUntilStartedAsync();

        source.Emit(first);
        await captureEntered.Task.WaitAsync(
            TestContext.Current.CancellationToken);
        source.Emit(second);
        source.Emit(rejected);

        Assert.Equal(1, collector.RejectedRecordCount);
        Assert.Equal(1, rejected.DisposeCount);
        releaseCapture.Set();

        Assert.Equal(
            "event-log-record",
            (await output.Reader.ReadAsync(
                TestContext.Current.CancellationToken)).EventType);
        DiagnosticEvent warning = await output.Reader.ReadAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal("event-log-record-loss", warning.EventType);
        Assert.Equal(
            "event-log-record",
            (await output.Reader.ReadAsync(
                TestContext.Current.CancellationToken)).EventType);

        await StopCollectorAsync(collector, runTask);
        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, second.DisposeCount);
    }

    [Fact]
    public void DefinitionsRejectDuplicateAndUnstableConfiguration()
    {
        Assert.Throws<ArgumentException>(
            () => new EventLogSubscriptionDefinition(
                "-system",
                "System"));
        Assert.Throws<ArgumentException>(
            () => new EventLogPropertySelection(
                ".property",
                0));
        Assert.Throws<ArgumentException>(
            () => new WindowsEventLogCollectorOptions(
            [
                new EventLogSubscriptionDefinition(
                    "one",
                    "System"),
                new EventLogSubscriptionDefinition(
                    "two",
                    "system"),
            ]));
    }

    private static WindowsEventLogCollector CreateCollector(
        EventLogSubscriptionDefinition definition,
        IWindowsEventLogSubscription source,
        int callbackCapacity = 4,
        ICollectorHealthReporter? healthReporter = null,
        IRedactionService? redactionService = null)
    {
        var normalizer = new DiagnosticEventNormalizer(
            new SystemClock(),
            new Version7EventIdGenerator());
        return new WindowsEventLogCollector(
            definition,
            new WindowsEventLogCollectorOptions(
                [definition],
                callbackCapacity,
                TimeSpan.FromSeconds(1)),
            source,
            normalizer,
            redactionService ??
            new PrivacyRedactionService(
                normalizer,
                "Alice",
                "WORKSTATION-7"),
            healthReporter ?? new RecordingHealthReporter());
    }

    private static EventLogRecordSnapshot CreateSnapshot(
        string description) =>
        new(
            DateTimeOffset.UtcNow,
            "System",
            "Test.Provider",
            100,
            level: 4,
            "Information",
            recordId: 1,
            processId: null,
            threadId: null,
            activityId: null,
            relatedActivityId: null,
            task: null,
            taskDisplayName: null,
            opcode: null,
            opcodeDisplayName: null,
            description,
            formattedDescriptionAvailable: true);

    private static async Task StopCollectorAsync(
        WindowsEventLogCollector collector,
        Task runTask)
    {
        await collector.StopAsync(
            TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runTask);
    }

    private sealed class FakeEventLogRecord :
        IWindowsEventLogRecord
    {
        private readonly Func<EventLogRecordSnapshot> _capture;
        private int _disposeCount;

        public FakeEventLogRecord(
            EventLogRecordSnapshot snapshot)
            : this(() => snapshot)
        {
        }

        public FakeEventLogRecord(
            Func<EventLogRecordSnapshot> capture)
        {
            _capture = capture;
        }

        public int DisposeCount =>
            Volatile.Read(ref _disposeCount);

        public EventLogRecordSnapshot Capture(
            IReadOnlyList<EventLogPropertySelection> propertySelections,
            bool includeFormattedDescription)
        {
            _ = propertySelections;
            _ = includeFormattedDescription;
            return _capture();
        }

        public void Dispose() =>
            Interlocked.Increment(ref _disposeCount);
    }

    private sealed class FakeEventLogSubscription :
        IWindowsEventLogSubscription
    {
        private readonly object _sync = new();
        private Action<IWindowsEventLogRecord>? _publish;
        private TaskCompletionSource<EventLogSubscriptionFailure>?
            _failure;
        private int _startCount;

        public EventLogSubscriptionException? StartException
        {
            get;
            init;
        }

        public int ActiveWatcherCount
        {
            get
            {
                lock (_sync)
                {
                    return _publish is null ? 0 : 1;
                }
            }
        }

        public long RejectedCallbackCount => 0;

        public int StartCount => Volatile.Read(ref _startCount);

        public Task StartAsync(
            Action<IWindowsEventLogRecord> publish,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _startCount);

            if (StartException is not null)
            {
                throw StartException;
            }

            lock (_sync)
            {
                _publish = publish;
                _failure = new TaskCompletionSource<
                    EventLogSubscriptionFailure>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
            }

            return Task.CompletedTask;
        }

        public Task<EventLogSubscriptionFailure>
            WaitForFailureAsync(
                CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                return (_failure ??
                    throw new InvalidOperationException(
                        "The fake subscription is not active."))
                    .Task.WaitAsync(cancellationToken);
            }
        }

        public Task StopAsync(
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            lock (_sync)
            {
                _publish = null;
                _failure = null;
            }

            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            lock (_sync)
            {
                _publish = null;
                _failure = null;
            }

            return ValueTask.CompletedTask;
        }

        public void Emit(IWindowsEventLogRecord record)
        {
            Action<IWindowsEventLogRecord> publish;

            lock (_sync)
            {
                publish = _publish ??
                    throw new InvalidOperationException(
                        "The fake subscription is not active.");
            }

            publish(record);
        }

        public void Fail(EventLogSubscriptionFailure failure)
        {
            TaskCompletionSource<EventLogSubscriptionFailure>
                failureSource;

            lock (_sync)
            {
                failureSource = _failure ??
                    throw new InvalidOperationException(
                        "The fake subscription is not active.");
            }

            failureSource.TrySetResult(failure);
        }

        public async Task WaitUntilStartedAsync() =>
            await WaitForStartCountAsync(1);

        public async Task WaitForStartCountAsync(int expected)
        {
            DateTimeOffset deadline =
                DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);

            while (StartCount < expected &&
                   DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(10),
                    TestContext.Current.CancellationToken);
            }

            Assert.Equal(expected, StartCount);
        }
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

    private sealed class ThrowingRedactionService :
        IRedactionService
    {
        public string RedactText(
            string value,
            RedactionPurpose purpose)
        {
            _ = value;
            _ = purpose;
            throw new InvalidOperationException(
                "Simulated redaction failure.");
        }

        public DiagnosticEvent Redact(
            DiagnosticEvent diagnosticEvent,
            RedactionPurpose purpose)
        {
            _ = diagnosticEvent;
            _ = purpose;
            throw new InvalidOperationException(
                "Simulated redaction failure.");
        }
    }
}
