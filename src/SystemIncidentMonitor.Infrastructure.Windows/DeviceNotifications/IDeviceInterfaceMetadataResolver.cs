namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public interface IDeviceInterfaceMetadataResolver
{
    IReadOnlyList<PresentDeviceInterface> EnumeratePresent(
        IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses);

    bool TryResolve(
        string interfacePath,
        out DeviceInterfaceMetadata? metadata,
        out string? errorCode);
}
