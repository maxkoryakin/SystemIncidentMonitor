using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.Application.Models;

public sealed record IncidentExportPreview
{
    public IncidentExportPreview(
        string exporterId,
        string formatName,
        DateTimeOffset startTimestampUtc,
        DateTimeOffset endTimestampUtc,
        int eventCount,
        int correlationCount,
        IReadOnlyList<string> includedFieldGroups,
        IReadOnlyList<string> privacyNotices)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exporterId);
        ArgumentException.ThrowIfNullOrWhiteSpace(formatName);
        ArgumentOutOfRangeException.ThrowIfNegative(eventCount);
        ArgumentOutOfRangeException.ThrowIfNegative(correlationCount);
        ArgumentNullException.ThrowIfNull(includedFieldGroups);
        ArgumentNullException.ThrowIfNull(privacyNotices);

        ExporterId = exporterId.Trim();
        FormatName = formatName.Trim();
        StartTimestampUtc = startTimestampUtc.ToUniversalTime();
        EndTimestampUtc = endTimestampUtc.ToUniversalTime();
        EventCount = eventCount;
        CorrelationCount = correlationCount;
        IncludedFieldGroups = new ReadOnlyCollection<string>(
            includedFieldGroups.ToArray());
        PrivacyNotices = new ReadOnlyCollection<string>(
            privacyNotices.ToArray());
    }

    public string ExporterId { get; }

    public string FormatName { get; }

    public DateTimeOffset StartTimestampUtc { get; }

    public DateTimeOffset EndTimestampUtc { get; }

    public int EventCount { get; }

    public int CorrelationCount { get; }

    public IReadOnlyList<string> IncludedFieldGroups { get; }

    public IReadOnlyList<string> PrivacyNotices { get; }
}
