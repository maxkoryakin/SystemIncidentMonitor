namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed record DeviceNotificationCollectorOptions
{
    public DeviceNotificationCollectorOptions(
        IReadOnlyList<DeviceInterfaceClassDefinition>? interfaceClasses = null,
        int rawEventCapacity = 1_024,
        int metadataCacheCapacity = 4_096,
        TimeSpan? stopTimeout = null)
    {
        IReadOnlyList<DeviceInterfaceClassDefinition> normalizedClasses =
            interfaceClasses ?? KnownDeviceInterfaceClasses.All;

        if (normalizedClasses.Count == 0)
        {
            throw new ArgumentException(
                "At least one device interface class is required.",
                nameof(interfaceClasses));
        }

        if (normalizedClasses.Any(definition => definition is null))
        {
            throw new ArgumentException(
                "Device interface classes cannot contain null entries.",
                nameof(interfaceClasses));
        }

        if (normalizedClasses
            .GroupBy(definition => definition.ClassGuid)
            .Any(group => group.Count() > 1))
        {
            throw new ArgumentException(
                "Device interface class GUIDs must be unique.",
                nameof(interfaceClasses));
        }

        if (rawEventCapacity is < 1 or > 65_536)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rawEventCapacity),
                "Raw event capacity must be between 1 and 65,536.");
        }

        if (metadataCacheCapacity is < 1 or > 100_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(metadataCacheCapacity),
                "Metadata cache capacity must be between 1 and 100,000.");
        }

        TimeSpan normalizedStopTimeout =
            stopTimeout ?? TimeSpan.FromSeconds(5);

        if (normalizedStopTimeout < TimeSpan.FromMilliseconds(100) ||
            normalizedStopTimeout > TimeSpan.FromSeconds(30))
        {
            throw new ArgumentOutOfRangeException(
                nameof(stopTimeout),
                "Stop timeout must be between 100 milliseconds and 30 seconds.");
        }

        InterfaceClasses = Array.AsReadOnly(
            normalizedClasses.ToArray());
        RawEventCapacity = rawEventCapacity;
        MetadataCacheCapacity = metadataCacheCapacity;
        StopTimeout = normalizedStopTimeout;
    }

    public IReadOnlyList<DeviceInterfaceClassDefinition> InterfaceClasses
    {
        get;
    }

    public int RawEventCapacity { get; }

    public int MetadataCacheCapacity { get; }

    public TimeSpan StopTimeout { get; }
}
