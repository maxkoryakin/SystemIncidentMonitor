namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed record RawDeviceInterfaceNotification(
    DateTimeOffset TimestampUtc,
    string Approach,
    DeviceNotificationChange Change,
    Guid InterfaceClassGuid,
    string InterfacePath);
