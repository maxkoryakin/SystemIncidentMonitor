using System.Text.Json;
using System.Threading.Channels;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Services;
using SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Windows;

public sealed class DeviceNotificationCollectorTests
{
    [Fact]
    public async Task ArrivalIsEnrichedAndNormalized()
    {
        DeviceInterfaceClassDefinition usb = GetUsbClass();
        const string InterfacePath =
            @"\\?\usb#vid_1234&pid_abcd#serial#{a5dcbf10-6530-11d2-901f-00c04fb951ed}";
        var metadata = CreateMetadata();
        var source = new FakeNotificationSource();
        var resolver = new FakeMetadataResolver(
            tryResolve: path =>
                path == InterfacePath
                    ? (true, metadata, null)
                    : (false, null, "not-found"));
        await using var collector = CreateCollector(
            source,
            resolver,
            [usb]);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);

        source.Emit(
            new RawDeviceInterfaceNotification(
                DateTimeOffset.Parse(
                    "2026-07-27T12:34:56.789Z",
                    System.Globalization.CultureInfo.InvariantCulture),
                source.Id,
                DeviceNotificationChange.Arrival,
                usb.ClassGuid,
                InterfacePath));

        DiagnosticEvent diagnosticEvent = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("windows-device-notifications", collector.Id);
        Assert.Equal("device-arrival", diagnosticEvent.EventType);
        Assert.Equal(EventCategory.Device, diagnosticEvent.Category);
        Assert.Equal(
            DiagnosticSeverity.Information,
            diagnosticEvent.Severity);
        Assert.Equal(
            metadata.DeviceInstanceId,
            diagnosticEvent.DeviceInstanceId);
        Assert.Contains(
            metadata.FriendlyName!,
            diagnosticEvent.Summary,
            StringComparison.Ordinal);
        Assert.Equal(
            "usb",
            diagnosticEvent.CorrelationProperties[
                "device.interface.class"]);
        Assert.Equal(
            "1234",
            diagnosticEvent.CorrelationProperties["device.vid"]);
        Assert.Equal(
            "ABCD",
            diagnosticEvent.CorrelationProperties["device.pid"]);
        Assert.Equal(
            "available",
            GetRawString(diagnosticEvent, "metadataStatus"));
        Assert.Equal(
            InterfacePath,
            GetRawString(diagnosticEvent, "interfacePath"));
        Assert.False(collector.RequiresAdministrator);

        await StopCollectorAsync(collector, runTask);
    }

    [Fact]
    public async Task RemovalUsesPresentCacheAndStopClearsIt()
    {
        DeviceInterfaceClassDefinition usb = GetUsbClass();
        const string InterfacePath = @"\\?\usb#cached-device";
        DeviceInterfaceMetadata metadata = CreateMetadata();
        var source = new FakeNotificationSource();
        var resolver = new FakeMetadataResolver(
            present:
            [
                new PresentDeviceInterface(
                    usb,
                    InterfacePath,
                    metadata),
            ],
            tryResolve: _ => (false, null, "not-present"));
        await using var collector = CreateCollector(
            source,
            resolver,
            [usb]);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(1, collector.CachedInterfaceCount);
        source.Emit(
            new RawDeviceInterfaceNotification(
                DateTimeOffset.UtcNow,
                source.Id,
                DeviceNotificationChange.Removal,
                usb.ClassGuid,
                InterfacePath));

        DiagnosticEvent diagnosticEvent = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("device-removal", diagnosticEvent.EventType);
        Assert.Equal(
            metadata.DeviceInstanceId,
            diagnosticEvent.DeviceInstanceId);
        Assert.Equal(
            "cached",
            GetRawString(diagnosticEvent, "metadataStatus"));
        Assert.Contains(
            "bounded cache",
            diagnosticEvent.DetailedDescription,
            StringComparison.OrdinalIgnoreCase);

        await StopCollectorAsync(collector, runTask);
        Assert.Equal(0, collector.CachedInterfaceCount);
        Assert.Equal(0, source.ActiveRegistrationCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrFaultedMetadataDoesNotSuppressBaseEvent(
        bool throwDuringResolution)
    {
        DeviceInterfaceClassDefinition hid =
            Assert.IsType<DeviceInterfaceClassDefinition>(
                KnownDeviceInterfaceClasses.Find("hid"));
        var source = new FakeNotificationSource();
        var resolver = new FakeMetadataResolver(
            tryResolve: _ =>
                throwDuringResolution
                    ? throw new InvalidOperationException(
                        "Sensitive adapter detail must not escape.")
                    : (false, null, "setupapi-open-1168"));
        await using var collector = CreateCollector(
            source,
            resolver,
            [hid]);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);

        source.Emit(
            new RawDeviceInterfaceNotification(
                DateTimeOffset.UtcNow,
                source.Id,
                DeviceNotificationChange.Arrival,
                hid.ClassGuid,
                @"\\?\hid#metadata-unavailable"));

        DiagnosticEvent diagnosticEvent = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("device-arrival", diagnosticEvent.EventType);
        Assert.Null(diagnosticEvent.DeviceInstanceId);
        Assert.Equal(
            "unavailable",
            GetRawString(diagnosticEvent, "metadataStatus"));
        Assert.Contains(
            "base notification is preserved",
            diagnosticEvent.DetailedDescription,
            StringComparison.OrdinalIgnoreCase);

        if (throwDuringResolution)
        {
            Assert.Equal(CollectorStatus.Degraded, collector.Status);
            Assert.Equal(
                "metadata-resolution-failed",
                GetRawString(
                    diagnosticEvent,
                    "metadataErrorCode"));
        }

        await StopCollectorAsync(collector, runTask);
    }

    [Fact]
    public async Task ConcurrentDuplicateStartIsRejectedWithoutRegisteringAgain()
    {
        DeviceInterfaceClassDefinition usb = GetUsbClass();
        var source = new FakeNotificationSource();
        var resolver = new FakeMetadataResolver();
        await using var collector = CreateCollector(
            source,
            resolver,
            [usb]);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => collector.StartAsync(
                output.Writer,
                cancellation.Token));
        Assert.Equal(1, source.StartCount);
        Assert.Equal(1, source.ActiveRegistrationCount);

        await StopCollectorAsync(collector, runTask);
    }

    [Fact]
    public async Task CollectorCanRestartWithoutRetainingRegistrationOrCache()
    {
        DeviceInterfaceClassDefinition usb = GetUsbClass();
        var source = new FakeNotificationSource();
        var resolver = new FakeMetadataResolver();
        await using var collector = CreateCollector(
            source,
            resolver,
            [usb]);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();

        using (var firstCancellation =
               new CancellationTokenSource())
        {
            Task firstRun = collector.StartAsync(
                output.Writer,
                firstCancellation.Token);
            await source.Started.WaitAsync(
                TestContext.Current.CancellationToken);
            await StopCollectorAsync(collector, firstRun);
        }

        using (var secondCancellation =
               new CancellationTokenSource())
        {
            Task secondRun = collector.StartAsync(
                output.Writer,
                secondCancellation.Token);
            await WaitForConditionAsync(
                () => source.StartCount == 2,
                TestContext.Current.CancellationToken);
            Assert.Equal(1, source.ActiveRegistrationCount);
            await StopCollectorAsync(collector, secondRun);
        }

        Assert.Equal(2, source.StartCount);
        Assert.Equal(0, source.ActiveRegistrationCount);
        Assert.Equal(0, collector.CachedInterfaceCount);
    }

    [Fact]
    public async Task FullCallbackBufferCountsLossAndPublishesWarning()
    {
        DeviceInterfaceClassDefinition usb = GetUsbClass();
        var source = new FakeNotificationSource();
        var resolutionEntered =
            new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseResolution = new ManualResetEventSlim();
        var resolver = new FakeMetadataResolver(
            tryResolve: _ =>
            {
                resolutionEntered.TrySetResult();
                releaseResolution.Wait(
                    TestContext.Current.CancellationToken);
                return (false, null, "not-found");
            });
        await using var collector = CreateCollector(
            source,
            resolver,
            [usb],
            rawEventCapacity: 1);
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();
        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);
        await source.Started.WaitAsync(
            TestContext.Current.CancellationToken);

        source.Emit(CreateArrival(source, usb, "first"));
        await resolutionEntered.Task.WaitAsync(
            TestContext.Current.CancellationToken);
        source.Emit(CreateArrival(source, usb, "second"));
        source.Emit(CreateArrival(source, usb, "third-rejected"));
        Assert.Equal(1, collector.RejectedNotificationCount);

        releaseResolution.Set();
        DiagnosticEvent first = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);
        DiagnosticEvent warning = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);
        DiagnosticEvent second = await output.Reader
            .ReadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("device-arrival", first.EventType);
        Assert.Equal("device-notification-loss", warning.EventType);
        Assert.Equal(
            EventCategory.CollectorHealth,
            warning.Category);
        Assert.Equal("device-arrival", second.EventType);

        await StopCollectorAsync(collector, runTask);
    }

    private static DeviceNotificationCollector CreateCollector(
        IDeviceInterfaceNotificationSource source,
        IDeviceInterfaceMetadataResolver resolver,
        IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses,
        int rawEventCapacity = 4) =>
        new(
            new DeviceNotificationCollectorOptions(
                interfaceClasses,
                rawEventCapacity,
                metadataCacheCapacity: 8),
            source,
            resolver,
            new DiagnosticEventNormalizer(
                new SystemClock(),
                new Version7EventIdGenerator()));

    private static DeviceInterfaceClassDefinition GetUsbClass() =>
        Assert.IsType<DeviceInterfaceClassDefinition>(
            KnownDeviceInterfaceClasses.Find("usb"));

    private static DeviceInterfaceMetadata CreateMetadata() =>
        new(
            @"USB\VID_1234&PID_ABCD\SERIAL",
            "Test USB keyboard",
            "Example manufacturer",
            "HIDClass",
            @"USB\ROOT_HUB30\1",
            "1234",
            "ABCD",
            "SERIAL");

    private static RawDeviceInterfaceNotification CreateArrival(
        FakeNotificationSource source,
        DeviceInterfaceClassDefinition interfaceClass,
        string suffix) =>
        new(
            DateTimeOffset.UtcNow,
            source.Id,
            DeviceNotificationChange.Arrival,
            interfaceClass.ClassGuid,
            $@"\\?\usb#{suffix}");

    private static string? GetRawString(
        DiagnosticEvent diagnosticEvent,
        string propertyName)
    {
        JsonElement rawPayload = Assert.IsType<JsonElement>(
            diagnosticEvent.RawPayload);
        JsonElement property =
            rawPayload.GetProperty(propertyName);
        return property.ValueKind == JsonValueKind.Null
            ? null
            : property.GetString();
    }

    private static async Task StopCollectorAsync(
        DeviceNotificationCollector collector,
        Task runTask)
    {
        await collector.StopAsync(
            TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runTask);
    }

    private static async Task WaitForConditionAsync(
        Func<bool> condition,
        CancellationToken cancellationToken)
    {
        DateTimeOffset deadline =
            DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);

        while (!condition() &&
               DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(
                TimeSpan.FromMilliseconds(10),
                cancellationToken);
        }

        Assert.True(condition());
    }

    private sealed class FakeNotificationSource :
        IDeviceInterfaceNotificationSource
    {
        private readonly TaskCompletionSource _started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Action<RawDeviceInterfaceNotification>? _publish;

        public string Id => "fake-device-source";

        public int ActiveRegistrationCount =>
            _publish is null ? 0 : 1;

        public long RejectedCallbackCount => 0;

        public int StartCount { get; private set; }

        public Task Started => _started.Task;

        public Task StartAsync(
            IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses,
            Action<RawDeviceInterfaceNotification> publish,
            CancellationToken cancellationToken)
        {
            Assert.NotEmpty(interfaceClasses);
            cancellationToken.ThrowIfCancellationRequested();
            StartCount++;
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

        public void Emit(
            RawDeviceInterfaceNotification notification) =>
            (_publish ??
             throw new InvalidOperationException(
                 "The fake source is not active."))(notification);
    }

    private sealed class FakeMetadataResolver(
        IReadOnlyList<PresentDeviceInterface>? present = null,
        Func<string, (
            bool Success,
            DeviceInterfaceMetadata? Metadata,
            string? ErrorCode)>? tryResolve = null) :
        IDeviceInterfaceMetadataResolver
    {
        public IReadOnlyList<PresentDeviceInterface> EnumeratePresent(
            IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses)
        {
            _ = interfaceClasses;
            return present ?? [];
        }

        public bool TryResolve(
            string interfacePath,
            out DeviceInterfaceMetadata? metadata,
            out string? errorCode)
        {
            (bool success, metadata, errorCode) =
                tryResolve?.Invoke(interfacePath) ??
                (false, null, "not-found");
            return success;
        }
    }
}
