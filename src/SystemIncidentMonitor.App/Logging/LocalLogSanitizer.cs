using System.Text;

namespace SystemIncidentMonitor.App.Logging;

internal static class LocalLogSanitizer
{
    private const string RedactedValue = "[redacted]";

    public static string Sanitize(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var normalized = new StringBuilder(value.Length);

        foreach (char character in value)
        {
            normalized.Append(char.IsControl(character) ? ' ' : character);
        }

        string sanitized = normalized.ToString();

        foreach (string sensitiveValue in GetSensitiveValues())
        {
            if (sensitiveValue.Length >= 3)
            {
                sanitized = sanitized.Replace(
                    sensitiveValue,
                    RedactedValue,
                    StringComparison.OrdinalIgnoreCase);
            }
        }

        return sanitized;
    }

    private static IEnumerable<string> GetSensitiveValues()
    {
        yield return Environment.UserName;
        yield return Environment.MachineName;
        yield return Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile);
    }
}
