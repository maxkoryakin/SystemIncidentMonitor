using System.Text.Json;

namespace SystemIncidentMonitor.Core.Models;

public sealed record DiagnosticEvent
{
    internal DiagnosticEvent(
        Guid eventId,
        DateTimeOffset timestampUtc,
        DateTimeOffset timestampLocal,
        string collectorId,
        EventCategory category,
        DiagnosticSeverity severity,
        string eventType,
        string source,
        string summary,
        string detailedDescription,
        string? deviceInstanceId,
        int? processId,
        string? serviceName,
        int? windowsEventId,
        string? providerName,
        IReadOnlyDictionary<string, string> correlationProperties,
        JsonElement? rawPayload,
        Guid? sessionId = null,
        long? sequence = null)
    {
        SchemaVersion = DiagnosticEventSchema.CurrentVersion;
        EventId = eventId;
        TimestampUtc = timestampUtc;
        TimestampLocal = timestampLocal;
        CollectorId = collectorId;
        Category = category;
        Severity = severity;
        EventType = eventType;
        Source = source;
        Summary = summary;
        DetailedDescription = detailedDescription;
        DeviceInstanceId = deviceInstanceId;
        ProcessId = processId;
        ServiceName = serviceName;
        WindowsEventId = windowsEventId;
        ProviderName = providerName;
        CorrelationProperties = correlationProperties;
        RawPayload = rawPayload;
        SessionId = sessionId;
        Sequence = sequence;
    }

    public int SchemaVersion { get; }

    public Guid EventId { get; }

    public Guid? SessionId { get; }

    public long? Sequence { get; }

    public DateTimeOffset TimestampUtc { get; }

    public DateTimeOffset TimestampLocal { get; }

    public string CollectorId { get; }

    public EventCategory Category { get; }

    public DiagnosticSeverity Severity { get; }

    public string EventType { get; }

    public string Source { get; }

    public string Summary { get; }

    public string DetailedDescription { get; }

    public string? DeviceInstanceId { get; }

    public int? ProcessId { get; }

    public string? ServiceName { get; }

    public int? WindowsEventId { get; }

    public string? ProviderName { get; }

    public IReadOnlyDictionary<string, string> CorrelationProperties
    {
        get;
    }

    public JsonElement? RawPayload { get; }

    public DiagnosticEvent WithPipelineIdentity(
        Guid sessionId,
        long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);

        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Session ID cannot be empty.",
                nameof(sessionId));
        }

        return new DiagnosticEvent(
            EventId,
            TimestampUtc,
            TimestampLocal,
            CollectorId,
            Category,
            Severity,
            EventType,
            Source,
            Summary,
            DetailedDescription,
            DeviceInstanceId,
            ProcessId,
            ServiceName,
            WindowsEventId,
            ProviderName,
            CorrelationProperties,
            RawPayload,
            sessionId,
            sequence);
    }
}
