using SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Windows;

public sealed class DeviceNotificationSpikeSessionTests
{
    [Fact]
    public async Task RemovalUsesPresentMetadataAndStopClearsCache()
    {
        DeviceInterfaceClassDefinition usb =
            Assert.IsType<DeviceInterfaceClassDefinition>(
                KnownDeviceInterfaceClasses.Find("usb"));
        const string InterfacePath = @"\\?\usb#vid_1234&pid_abcd#serial";
        var metadata =
            new DeviceInterfaceMetadata(
                @"USB\VID_1234&PID_ABCD\SERIAL",
                "Test keyboard",
                "Test manufacturer",
                "HIDClass",
                @"USB\ROOT_HUB30\1",
                "1234",
                "ABCD",
                "SERIAL");
        var resolver = new FakeMetadataResolver(
            new PresentDeviceInterface(
                usb,
                InterfacePath,
                metadata));
        var prototype = new FakeNotificationPrototype();
        var presentSignal =
            CreateSignal<DeviceNotificationObservation>();
        var removalSignal =
            CreateSignal<DeviceNotificationObservation>();
        await using var session =
            new DeviceNotificationSpikeSession(
                [prototype],
                resolver,
                [usb],
                rawEventCapacity: 4,
                metadataCacheCapacity: 2);

        await session.StartAsync(
            observation =>
            {
                if (observation.Change ==
                    DeviceNotificationChange.Present)
                {
                    presentSignal.TrySetResult(observation);
                }

                if (observation.Change ==
                    DeviceNotificationChange.Removal)
                {
                    removalSignal.TrySetResult(observation);
                }

                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        await presentSignal.Task.WaitAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal(1, session.CachedInterfaceCount);

        prototype.Emit(
            new RawDeviceInterfaceNotification(
                DateTimeOffset.UtcNow,
                prototype.Id,
                DeviceNotificationChange.Removal,
                usb.ClassGuid,
                InterfacePath));
        DeviceNotificationObservation removal =
            await removalSignal.Task.WaitAsync(
                TestContext.Current.CancellationToken);

        Assert.True(removal.MetadataFromCache);
        Assert.Equal(metadata, removal.Metadata);
        Assert.Null(removal.MetadataErrorCode);

        await session.StopAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(0, prototype.ActiveRegistrationCount);
        Assert.Equal(0, session.CachedInterfaceCount);
    }

    private static TaskCompletionSource<T> CreateSignal<T>() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class FakeMetadataResolver(
        PresentDeviceInterface present) :
        IDeviceInterfaceMetadataResolver
    {
        public IReadOnlyList<PresentDeviceInterface>
            EnumeratePresent(
                IReadOnlyList<DeviceInterfaceClassDefinition>
                    interfaceClasses)
        {
            _ = interfaceClasses;
            return [present];
        }

        public bool TryResolve(
            string interfacePath,
            out DeviceInterfaceMetadata? metadata,
            out string? errorCode)
        {
            _ = interfacePath;
            metadata = null;
            errorCode = "not-present";
            return false;
        }
    }

    private sealed class FakeNotificationPrototype :
        INativeDeviceNotificationPrototype
    {
        private Action<RawDeviceInterfaceNotification>? _publish;

        public string Id => "fake-notification";

        public int ActiveRegistrationCount =>
            _publish is null ? 0 : 1;

        public long RejectedCallbackCount => 0;

        public Task StartAsync(
            IReadOnlyList<DeviceInterfaceClassDefinition>
                interfaceClasses,
            Action<RawDeviceInterfaceNotification> publish,
            CancellationToken cancellationToken)
        {
            _ = interfaceClasses;
            cancellationToken.ThrowIfCancellationRequested();
            _publish = publish;
            return Task.CompletedTask;
        }

        public Task StopAsync(
            CancellationToken cancellationToken)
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
                 "Prototype is not running."))(notification);
    }
}
