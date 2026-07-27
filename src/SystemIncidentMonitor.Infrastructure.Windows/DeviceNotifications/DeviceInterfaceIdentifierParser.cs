using System.Text.RegularExpressions;

namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public static partial class DeviceInterfaceIdentifierParser
{
    public static UsbIdentifiers Parse(
        string deviceInstanceId,
        string? hardwareIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceInstanceId);

        string searchable =
            $"{deviceInstanceId} {hardwareIds}";
        Match identifierMatch = VidPidRegex().Match(searchable);
        string? serialNumber = ParseSerialNumber(deviceInstanceId);

        return new UsbIdentifiers(
            identifierMatch.Success
                ? identifierMatch.Groups["vid"].Value.ToUpperInvariant()
                : null,
            identifierMatch.Success
                ? identifierMatch.Groups["pid"].Value.ToUpperInvariant()
                : null,
            serialNumber);
    }

    private static string? ParseSerialNumber(string deviceInstanceId)
    {
        int separatorIndex =
            deviceInstanceId.LastIndexOf('\\');

        if (separatorIndex < 0 ||
            separatorIndex == deviceInstanceId.Length - 1)
        {
            return null;
        }

        string candidate =
            deviceInstanceId[(separatorIndex + 1)..].Trim();

        return candidate.Length is > 0 and <= 256 &&
               !candidate.Contains('&', StringComparison.Ordinal) &&
               !candidate.Contains('{', StringComparison.Ordinal)
            ? candidate
            : null;
    }

    [GeneratedRegex(
        @"VID_(?<vid>[0-9A-F]{4})&PID_(?<pid>[0-9A-F]{4})",
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant |
        RegexOptions.NonBacktracking)]
    private static partial Regex VidPidRegex();
}
