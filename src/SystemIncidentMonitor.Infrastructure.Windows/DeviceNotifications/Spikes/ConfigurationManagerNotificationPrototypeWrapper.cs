namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed class ConfigurationManagerNotificationPrototype :
    INativeDeviceNotificationPrototype
{
    private readonly ConfigurationManagerDeviceNotificationSource
        _source = new();

    public string Id => "cm-register-notification";

    public int ActiveRegistrationCount =>
        _source.ActiveRegistrationCount;

    public long RejectedCallbackCount =>
        _source.RejectedCallbackCount;

    public Task StartAsync(
        IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses,
        Action<RawDeviceInterfaceNotification> publish,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish);

        return _source.StartAsync(
            interfaceClasses,
            notification =>
                publish(
                    notification with
                    {
                        Approach = Id,
                    }),
            cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) =>
        _source.StopAsync(cancellationToken);

    public ValueTask DisposeAsync() =>
        _source.DisposeAsync();
}
