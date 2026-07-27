using System.Text.Json;

namespace SystemIncidentMonitor.Core.Models;

public sealed class DiagnosticEventDraft
{
    public Guid? EventId { get; init; }

    public DateTimeOffset? TimestampUtc { get; init; }

    public DateTimeOffset? TimestampLocal { get; init; }

    public required string CollectorId { get; init; }

    public EventCategory Category { get; init; }

    public DiagnosticSeverity Severity { get; init; }

    public required string EventType { get; init; }

    public required string Source { get; init; }

    public required string Summary { get; init; }

    public string DetailedDescription { get; init; } = string.Empty;

    public string? DeviceInstanceId { get; init; }

    public int? ProcessId { get; init; }

    public string? ServiceName { get; init; }

    public int? WindowsEventId { get; init; }

    public string? ProviderName { get; init; }

    public IReadOnlyDictionary<string, string>? CorrelationProperties
    {
        get;
        init;
    }

    public JsonElement? RawPayload { get; init; }
}
