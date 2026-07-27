namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed record UsbIdentifiers(
    string? VendorId,
    string? ProductId,
    string? SerialNumber);
