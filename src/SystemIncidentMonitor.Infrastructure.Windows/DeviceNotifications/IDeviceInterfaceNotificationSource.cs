namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public interface IDeviceInterfaceNotificationSource :
    IAsyncDisposable
{
    string Id { get; }

    int ActiveRegistrationCount { get; }

    long RejectedCallbackCount { get; }

    Task StartAsync(
        IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses,
        Action<RawDeviceInterfaceNotification> publish,
        CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
