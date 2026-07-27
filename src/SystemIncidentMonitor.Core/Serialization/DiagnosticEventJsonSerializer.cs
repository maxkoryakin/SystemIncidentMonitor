using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Core.Serialization;

public static class DiagnosticEventJsonSerializer
{
    private static readonly JsonSerializerOptions SerializerOptions =
        CreateSerializerOptions();

    public static string Serialize(DiagnosticEvent diagnosticEvent)
    {
        ArgumentNullException.ThrowIfNull(diagnosticEvent);

        return JsonSerializer.Serialize(
            SerializedDiagnosticEvent.FromDomain(diagnosticEvent),
            SerializerOptions);
    }

    public static DiagnosticEvent Deserialize(
        string json,
        IDiagnosticEventNormalizer normalizer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        ArgumentNullException.ThrowIfNull(normalizer);

        SerializedDiagnosticEvent? serializedEvent =
            JsonSerializer.Deserialize<SerializedDiagnosticEvent>(
                json,
                SerializerOptions);

        if (serializedEvent is null)
        {
            throw new JsonException("The diagnostic event is missing.");
        }

        if (serializedEvent.SchemaVersion !=
            DiagnosticEventSchema.CurrentVersion)
        {
            throw new JsonException(
                "The diagnostic event schema version is not supported.");
        }

        if (serializedEvent.EventId is null ||
            serializedEvent.EventId == Guid.Empty)
        {
            throw new JsonException("A non-empty eventId is required.");
        }

        if (serializedEvent.TimestampUtc is null ||
            serializedEvent.TimestampLocal is null)
        {
            throw new JsonException(
                "timestampUtc and timestampLocal are required.");
        }

        bool hasSessionId = serializedEvent.SessionId.HasValue;
        bool hasSequence = serializedEvent.Sequence.HasValue;

        if (hasSessionId != hasSequence)
        {
            throw new JsonException(
                "sessionId and sequence must either both be present or both be null.");
        }

        var draft = new DiagnosticEventDraft
        {
            EventId = serializedEvent.EventId,
            TimestampUtc = serializedEvent.TimestampUtc,
            TimestampLocal = serializedEvent.TimestampLocal,
            CollectorId = serializedEvent.CollectorId ?? string.Empty,
            Category = serializedEvent.Category,
            Severity = serializedEvent.Severity,
            EventType = serializedEvent.EventType ?? string.Empty,
            Source = serializedEvent.Source ?? string.Empty,
            Summary = serializedEvent.Summary ?? string.Empty,
            DetailedDescription =
                serializedEvent.Description ?? string.Empty,
            DeviceInstanceId = serializedEvent.DeviceInstanceId,
            ProcessId = serializedEvent.ProcessId,
            ServiceName = serializedEvent.ServiceName,
            WindowsEventId = serializedEvent.WindowsEventId,
            ProviderName = serializedEvent.ProviderName,
            CorrelationProperties =
                serializedEvent.CorrelationProperties,
            RawPayload = serializedEvent.RawPayload,
        };

        DiagnosticEvent diagnosticEvent = normalizer.Normalize(draft);

        if (hasSessionId)
        {
            diagnosticEvent = diagnosticEvent.WithPipelineIdentity(
                serializedEvent.SessionId!.Value,
                serializedEvent.Sequence!.Value);
        }

        return diagnosticEvent;
    }

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
        };

        options.Converters.Add(
            new JsonStringEnumConverter<EventCategory>(
                JsonNamingPolicy.KebabCaseLower,
                allowIntegerValues: false));
        options.Converters.Add(
            new JsonStringEnumConverter<DiagnosticSeverity>(
                JsonNamingPolicy.KebabCaseLower,
                allowIntegerValues: false));
        options.Converters.Add(new MillisecondDateTimeOffsetConverter());

        return options;
    }

    private sealed record SerializedDiagnosticEvent
    {
        public int? SchemaVersion { get; init; }

        public Guid? EventId { get; init; }

        public Guid? SessionId { get; init; }

        public long? Sequence { get; init; }

        public DateTimeOffset? TimestampUtc { get; init; }

        public DateTimeOffset? TimestampLocal { get; init; }

        public string? CollectorId { get; init; }

        public EventCategory Category { get; init; }

        public DiagnosticSeverity Severity { get; init; }

        public string? EventType { get; init; }

        public string? Source { get; init; }

        public string? Summary { get; init; }

        public string? Description { get; init; }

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

        public static SerializedDiagnosticEvent FromDomain(
            DiagnosticEvent diagnosticEvent) =>
            new()
            {
                SchemaVersion = diagnosticEvent.SchemaVersion,
                EventId = diagnosticEvent.EventId,
                SessionId = diagnosticEvent.SessionId,
                Sequence = diagnosticEvent.Sequence,
                TimestampUtc = diagnosticEvent.TimestampUtc,
                TimestampLocal = diagnosticEvent.TimestampLocal,
                CollectorId = diagnosticEvent.CollectorId,
                Category = diagnosticEvent.Category,
                Severity = diagnosticEvent.Severity,
                EventType = diagnosticEvent.EventType,
                Source = diagnosticEvent.Source,
                Summary = diagnosticEvent.Summary,
                Description = diagnosticEvent.DetailedDescription,
                DeviceInstanceId = diagnosticEvent.DeviceInstanceId,
                ProcessId = diagnosticEvent.ProcessId,
                ServiceName = diagnosticEvent.ServiceName,
                WindowsEventId = diagnosticEvent.WindowsEventId,
                ProviderName = diagnosticEvent.ProviderName,
                CorrelationProperties =
                    diagnosticEvent.CorrelationProperties,
                RawPayload = diagnosticEvent.RawPayload,
            };
    }

    private sealed class MillisecondDateTimeOffsetConverter
        : JsonConverter<DateTimeOffset>
    {
        private const string UtcFormat =
            "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
        private const string OffsetFormat =
            "yyyy-MM-dd'T'HH:mm:ss.fffzzz";

        public override DateTimeOffset Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            string value = reader.GetString()
                ?? throw new JsonException("A timestamp cannot be null.");

            if (value.EndsWith('Z') &&
                DateTimeOffset.TryParseExact(
                    value,
                    UtcFormat,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal |
                    DateTimeStyles.AdjustToUniversal,
                    out DateTimeOffset utcTimestamp))
            {
                return utcTimestamp;
            }

            if (DateTimeOffset.TryParseExact(
                    value,
                    OffsetFormat,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateTimeOffset offsetTimestamp))
            {
                return offsetTimestamp;
            }

            throw new JsonException(
                "Timestamps must use ISO 8601 with exactly three " +
                "fractional digits and an explicit offset.");
        }

        public override void Write(
            Utf8JsonWriter writer,
            DateTimeOffset value,
            JsonSerializerOptions options)
        {
            string formatted = value.Offset == TimeSpan.Zero
                ? value.UtcDateTime.ToString(
                    UtcFormat,
                    CultureInfo.InvariantCulture)
                : value.ToString(
                    OffsetFormat,
                    CultureInfo.InvariantCulture);

            writer.WriteStringValue(formatted);
        }
    }
}
