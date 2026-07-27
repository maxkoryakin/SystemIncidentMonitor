using System.IO;

namespace SystemIncidentMonitor.App.Hosting;

public static class AppPaths
{
    private const string ApplicationDirectoryName = "SystemIncidentMonitor";

    public static string GetInternalLogDirectory()
    {
        return Path.Combine(
            GetApplicationDataDirectory(),
            "logs");
    }

    public static string GetEventDatabasePath()
    {
        return Path.Combine(
            GetApplicationDataDirectory(),
            "data",
            "events.db");
    }

    private static string GetApplicationDataDirectory()
    {
        string localApplicationData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrWhiteSpace(localApplicationData))
        {
            throw new InvalidOperationException(
                "Windows did not provide a local application data directory.");
        }

        return Path.Combine(
            localApplicationData,
            ApplicationDirectoryName);
    }
}
