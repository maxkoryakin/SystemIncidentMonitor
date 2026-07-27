using System.Collections.ObjectModel;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Models;

public sealed record DiagnosticEventQuery
{
    public const int DefaultLimit = 1_000;
    public const int MaximumLimit = 10_000;
    public const int MaximumSearchLength = 256;

    public DiagnosticEventQuery(
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        IReadOnlyCollection<string>? collectorIds = null,
        IReadOnlyCollection<EventCategory>? categories = null,
        IReadOnlyCollection<DiagnosticSeverity>? severities = null,
        string? searchText = null,
        int limit = DefaultLimit,
        bool newestFirst = false)
    {
        DateTimeOffset? normalizedFrom = fromUtc?.ToUniversalTime();
        DateTimeOffset? normalizedTo = toUtc?.ToUniversalTime();

        if (normalizedFrom > normalizedTo)
        {
            throw new ArgumentException(
                "The query start time cannot be after the end time.");
        }

        if (limit is < 1 or > MaximumLimit)
        {
            throw new ArgumentOutOfRangeException(
                nameof(limit),
                $"Query limit must be between 1 and {MaximumLimit}.");
        }

        string? normalizedSearch = string.IsNullOrWhiteSpace(searchText)
            ? null
            : searchText.Trim();

        if (normalizedSearch?.Length > MaximumSearchLength)
        {
            throw new ArgumentException(
                $"Search text cannot exceed {MaximumSearchLength} characters.",
                nameof(searchText));
        }

        FromUtc = normalizedFrom;
        ToUtc = normalizedTo;
        CollectorIds = NormalizeCollectorIds(collectorIds);
        Categories = new ReadOnlyCollection<EventCategory>(
            categories?.Distinct().ToArray() ?? []);
        Severities = new ReadOnlyCollection<DiagnosticSeverity>(
            severities?.Distinct().ToArray() ?? []);
        SearchText = normalizedSearch;
        Limit = limit;
        NewestFirst = newestFirst;
    }

    public DateTimeOffset? FromUtc { get; }

    public DateTimeOffset? ToUtc { get; }

    public IReadOnlyCollection<string> CollectorIds { get; }

    public IReadOnlyCollection<EventCategory> Categories { get; }

    public IReadOnlyCollection<DiagnosticSeverity> Severities { get; }

    public string? SearchText { get; }

    public int Limit { get; }

    public bool NewestFirst { get; }

    private static ReadOnlyCollection<string> NormalizeCollectorIds(
        IReadOnlyCollection<string>? collectorIds)
    {
        string[] normalized = collectorIds?
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray() ?? [];

        return new ReadOnlyCollection<string>(normalized);
    }
}
