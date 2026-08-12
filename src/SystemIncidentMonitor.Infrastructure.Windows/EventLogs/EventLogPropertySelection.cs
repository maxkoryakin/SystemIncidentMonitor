namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public sealed record EventLogPropertySelection
{
    public EventLogPropertySelection(
        string name,
        int index)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        string normalizedName = name.Trim().ToLowerInvariant();

        if (normalizedName.Length > 64 ||
            !IsStableToken(normalizedName))
        {
            throw new ArgumentException(
                "Property names must be lower-case stable tokens of at most 64 characters.",
                nameof(name));
        }

        if (index is < 0 or > 1_023)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                "Event property indexes must be between 0 and 1,023.");
        }

        Name = normalizedName;
        Index = index;
    }

    public string Name { get; }

    public int Index { get; }

    private static bool IsStableToken(string value)
    {
        if (value[0] is '-' or '.')
        {
            return false;
        }

        bool previousSeparator = false;

        foreach (char character in value)
        {
            bool separator = character is '-' or '.';

            if (!char.IsAsciiLetterLower(character) &&
                !char.IsAsciiDigit(character) &&
                !separator)
            {
                return false;
            }

            if (separator && previousSeparator)
            {
                return false;
            }

            previousSeparator = separator;
        }

        return !previousSeparator;
    }
}
