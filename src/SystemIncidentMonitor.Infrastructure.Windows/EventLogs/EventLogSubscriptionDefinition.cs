using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public sealed record EventLogSubscriptionDefinition
{
    public EventLogSubscriptionDefinition(
        string id,
        string channelName,
        string xpathQuery = "*",
        bool enabled = true,
        bool includeFormattedDescription = true,
        IReadOnlyList<EventLogPropertySelection>? allowlistedProperties = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelName);
        ArgumentException.ThrowIfNullOrWhiteSpace(xpathQuery);

        string normalizedId = id.Trim().ToLowerInvariant();
        string normalizedChannelName = channelName.Trim();
        string normalizedQuery = xpathQuery.Trim();

        if (normalizedId.Length > 80 ||
            !IsStableToken(normalizedId))
        {
            throw new ArgumentException(
                "Subscription IDs must be lower-case stable tokens of at most 80 characters.",
                nameof(id));
        }

        if (normalizedChannelName.Length > 512 ||
            normalizedChannelName.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Event Log channel names cannot exceed 512 characters or contain control characters.",
                nameof(channelName));
        }

        if (normalizedQuery.Length > 4_096 ||
            normalizedQuery.Any(character =>
                character is '\0' or '\r' or '\n'))
        {
            throw new ArgumentException(
                "XPath queries cannot exceed 4,096 characters or contain null/newline characters.",
                nameof(xpathQuery));
        }

        EventLogPropertySelection[] properties =
            allowlistedProperties?.ToArray() ?? [];

        if (properties.Length > 32 ||
            properties.Any(property => property is null) ||
            properties.Select(property => property.Name)
                .Distinct(StringComparer.Ordinal)
                .Count() != properties.Length ||
            properties.Select(property => property.Index)
                .Distinct()
                .Count() != properties.Length)
        {
            throw new ArgumentException(
                "Allowlisted Event Log properties must contain at most 32 unique names and indexes.",
                nameof(allowlistedProperties));
        }

        Id = normalizedId;
        ChannelName = normalizedChannelName;
        XPathQuery = normalizedQuery;
        Enabled = enabled;
        IncludeFormattedDescription = includeFormattedDescription;
        AllowlistedProperties =
            new ReadOnlyCollection<EventLogPropertySelection>(
                properties);
    }

    public string Id { get; }

    public string ChannelName { get; }

    public string XPathQuery { get; }

    public bool Enabled { get; }

    public bool IncludeFormattedDescription { get; }

    public IReadOnlyList<EventLogPropertySelection>
        AllowlistedProperties { get; }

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
