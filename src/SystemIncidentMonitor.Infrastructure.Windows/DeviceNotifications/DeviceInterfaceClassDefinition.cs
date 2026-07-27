namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed record DeviceInterfaceClassDefinition
{
    public DeviceInterfaceClassDefinition(
        string id,
        string displayName,
        Guid classGuid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentOutOfRangeException.ThrowIfEqual(classGuid, Guid.Empty);

        Id = id;
        DisplayName = displayName;
        ClassGuid = classGuid;
    }

    public string Id { get; }

    public string DisplayName { get; }

    public Guid ClassGuid { get; }
}
