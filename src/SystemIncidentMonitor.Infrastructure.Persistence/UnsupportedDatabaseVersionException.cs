namespace SystemIncidentMonitor.Infrastructure.Persistence;

public sealed class UnsupportedDatabaseVersionException : Exception
{
    public UnsupportedDatabaseVersionException(
        int foundVersion,
        int supportedVersion)
        : base(
            $"Database schema version {foundVersion} is newer than " +
            $"the supported version {supportedVersion}.")
    {
        FoundVersion = foundVersion;
        SupportedVersion = supportedVersion;
    }

    public int FoundVersion { get; }

    public int SupportedVersion { get; }
}
