namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed record PresentDeviceInterface(
    DeviceInterfaceClassDefinition InterfaceClass,
    string InterfacePath,
    DeviceInterfaceMetadata Metadata);
