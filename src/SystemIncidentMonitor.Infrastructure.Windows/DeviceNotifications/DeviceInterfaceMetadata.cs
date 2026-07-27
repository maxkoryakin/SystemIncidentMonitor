namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed record DeviceInterfaceMetadata(
    string DeviceInstanceId,
    string? FriendlyName,
    string? Manufacturer,
    string? DeviceClass,
    string? ParentDeviceInstanceId,
    string? VendorId,
    string? ProductId,
    string? SerialNumber);
