namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed record DeviceNotificationObservation(
    DateTimeOffset TimestampUtc,
    string Approach,
    DeviceNotificationChange Change,
    string InterfaceClassId,
    Guid InterfaceClassGuid,
    string InterfacePath,
    bool MetadataFromCache,
    DeviceInterfaceMetadata? Metadata,
    string? MetadataErrorCode);
