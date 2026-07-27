using System.Globalization;
using System.Text.Json;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Serialization;
using SystemIncidentMonitor.Core.Services;
using Xunit;

namespace SystemIncidentMonitor.Core.Tests.Services;

public sealed class DiagnosticEventNormalizerTests
{
    private static readonly Guid GeneratedEventId =
        Guid.Parse("019befd7-a4c0-7000-8000-000000000001");

    [Fact]
    public void NormalizeAssignsIdentityTimesAndCanonicalValues()
    {
        DateTimeOffset clockTime = ParseTime(
            "2026-07-27T16:20:31.2456789+00:00");
        var properties = new Dictionary<string, string>
        {
            [" Device.InstanceId "] = " USB\\VID_0000 ",
        };
        DiagnosticEventNormalizer normalizer = CreateNormalizer(
            clockTime,
            TimeSpan.FromHours(-4));

        DiagnosticEvent result = normalizer.Normalize(
            WithProperties(CreateValidDraft(), properties));

        Assert.Equal(GeneratedEventId, result.EventId);
        Assert.Equal(
            ParseTime("2026-07-27T16:20:31.245+00:00"),
            result.TimestampUtc);
        Assert.Equal(
            ParseTime("2026-07-27T12:20:31.245-04:00"),
            result.TimestampLocal);
        Assert.Equal("fake-collector", result.CollectorId);
        Assert.Equal("device-arrived", result.EventType);
        Assert.Equal("USB keyboard", result.Source);
        Assert.Equal("Device connected.", result.Summary);
        Assert.Equal(
            "USB\\VID_0000",
            result.CorrelationProperties["device.instanceid"]);
        Assert.Equal(0, result.TimestampUtc.Ticks %
            TimeSpan.TicksPerMillisecond);
    }

    [Fact]
    public void NormalizeCopiesStructuredDataAndDoesNotRetainDraftState()
    {
        DateTimeOffset clockTime = ParseTime(
            "2026-07-27T16:20:31.245+00:00");
        var properties = new Dictionary<string, string>
        {
            ["device.vid"] = "1234",
        };
        DiagnosticEvent result;

        using (JsonDocument document = JsonDocument.Parse(
                   """{"interfaceClass":"hid","connected":true}"""))
        {
            DiagnosticEventDraft draft = WithProperties(
                CreateValidDraft(),
                properties,
                document.RootElement);
            result = CreateNormalizer(
                    clockTime,
                    TimeSpan.Zero)
                .Normalize(draft);
        }

        properties["device.vid"] = "changed";

        Assert.Equal(
            "1234",
            result.CorrelationProperties["device.vid"]);
        Assert.Equal(
            "hid",
            result.RawPayload?.GetProperty("interfaceClass").GetString());
    }

    [Fact]
    public void NormalizeRejectsInvalidControlledAndStructuredValues()
    {
        using JsonDocument document = JsonDocument.Parse("""["not-an-object"]""");
        DiagnosticEventNormalizer normalizer = CreateNormalizer(
            DateTimeOffset.UtcNow,
            TimeSpan.Zero);
        var draft = new DiagnosticEventDraft
        {
            CollectorId = "Bad Collector",
            Category = EventCategory.Unknown,
            Severity = DiagnosticSeverity.Unknown,
            EventType = "Not Kebab Case",
            Source = " ",
            Summary = " ",
            ProcessId = 0,
            WindowsEventId = -1,
            CorrelationProperties = new Dictionary<string, string>
            {
                [""] = "",
            },
            RawPayload = document.RootElement,
        };

        DiagnosticEventValidationException exception =
            Assert.Throws<DiagnosticEventValidationException>(
                () => normalizer.Normalize(draft));

        Assert.Contains(
            exception.Errors,
            error => error.Contains(
                "Category",
                StringComparison.Ordinal));
        Assert.Contains(
            exception.Errors,
            error => error.Contains(
                "Severity",
                StringComparison.Ordinal));
        Assert.Contains(
            exception.Errors,
            error => error.Contains(
                "RawPayload",
                StringComparison.Ordinal));
        Assert.Contains(
            exception.Errors,
            error => error.Contains(
                "ProcessId",
                StringComparison.Ordinal));
    }

    [Fact]
    public void JsonSerializationRoundTripsMillisecondsAndLocalOffset()
    {
        Guid eventId =
            Guid.Parse("019befd7-a4c0-7000-8000-000000000042");
        Guid sessionId =
            Guid.Parse("019befd7-a4c0-7000-8000-000000000043");
        DiagnosticEventNormalizer normalizer = CreateNormalizer(
            ParseTime("2030-01-01T00:00:00.000+00:00"),
            TimeSpan.FromHours(-8));
        var draft = CreateValidDraft(
            eventId,
            ParseTime(
                "2026-07-27T16:20:31.9876543+00:00"),
            ParseTime(
                "2026-07-27T21:50:31.9876543+05:30"));
        DiagnosticEvent original = normalizer
            .Normalize(draft)
            .WithPipelineIdentity(sessionId, 42);

        string json = DiagnosticEventJsonSerializer.Serialize(original);
        DiagnosticEvent roundTripped =
            DiagnosticEventJsonSerializer.Deserialize(json, normalizer);

        using JsonDocument jsonDocument = JsonDocument.Parse(json);
        JsonElement root = jsonDocument.RootElement;

        Assert.Equal(
            "2026-07-27T16:20:31.987Z",
            root.GetProperty("timestampUtc").GetString());
        Assert.Equal(
            "2026-07-27T21:50:31.987+05:30",
            root.GetProperty("timestampLocal").GetString());
        Assert.Equal("device", root.GetProperty("category").GetString());
        Assert.Equal(
            "device-arrived",
            root.GetProperty("eventType").GetString());
        Assert.Equal(original.EventId, roundTripped.EventId);
        Assert.Equal(original.SessionId, roundTripped.SessionId);
        Assert.Equal(original.Sequence, roundTripped.Sequence);
        Assert.Equal(original.TimestampUtc, roundTripped.TimestampUtc);
        Assert.Equal(original.TimestampLocal, roundTripped.TimestampLocal);
        Assert.Equal(original.CollectorId, roundTripped.CollectorId);
        Assert.Equal(original.Category, roundTripped.Category);
        Assert.Equal(original.Severity, roundTripped.Severity);
        Assert.Equal(
            original.DetailedDescription,
            roundTripped.DetailedDescription);
    }

    [Fact]
    public void JsonDeserializationRejectsUnsupportedSchemaVersion()
    {
        DiagnosticEventNormalizer normalizer = CreateNormalizer(
            DateTimeOffset.UtcNow,
            TimeSpan.Zero);
        string json = DiagnosticEventJsonSerializer.Serialize(
            normalizer.Normalize(CreateValidDraft()));
        string unsupportedJson = json.Replace(
            "\"schemaVersion\":1",
            "\"schemaVersion\":99",
            StringComparison.Ordinal);

        JsonException exception = Assert.Throws<JsonException>(
            () => DiagnosticEventJsonSerializer.Deserialize(
                unsupportedJson,
                normalizer));

        Assert.Contains(
            "schema version",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    private static DiagnosticEventDraft CreateValidDraft(
        Guid? eventId = null,
        DateTimeOffset? timestampUtc = null,
        DateTimeOffset? timestampLocal = null) =>
        new()
        {
            EventId = eventId,
            TimestampUtc = timestampUtc,
            TimestampLocal = timestampLocal,
            CollectorId = " fake-collector ",
            Category = EventCategory.Device,
            Severity = DiagnosticSeverity.Notice,
            EventType = " device-arrived ",
            Source = " USB keyboard ",
            Summary = " Device connected. ",
            DetailedDescription =
                " Windows reported a device interface arrival. ",
        };

    private static DiagnosticEventDraft WithProperties(
        DiagnosticEventDraft draft,
        IReadOnlyDictionary<string, string> properties,
        JsonElement? rawPayload = null) =>
        new()
        {
            EventId = draft.EventId,
            TimestampUtc = draft.TimestampUtc,
            TimestampLocal = draft.TimestampLocal,
            CollectorId = draft.CollectorId,
            Category = draft.Category,
            Severity = draft.Severity,
            EventType = draft.EventType,
            Source = draft.Source,
            Summary = draft.Summary,
            DetailedDescription = draft.DetailedDescription,
            DeviceInstanceId = draft.DeviceInstanceId,
            ProcessId = draft.ProcessId,
            ServiceName = draft.ServiceName,
            WindowsEventId = draft.WindowsEventId,
            ProviderName = draft.ProviderName,
            CorrelationProperties = properties,
            RawPayload = rawPayload,
        };

    private static DiagnosticEventNormalizer CreateNormalizer(
        DateTimeOffset utcNow,
        TimeSpan localOffset) =>
        new(
            new FakeClock(utcNow, localOffset),
            new FakeEventIdGenerator(GeneratedEventId));

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);

    private sealed class FakeClock(
        DateTimeOffset utcNow,
        TimeSpan localOffset) : IClock
    {
        public DateTimeOffset UtcNow { get; } =
            utcNow.ToUniversalTime();

        public DateTimeOffset ToLocalTime(DateTimeOffset timestampUtc) =>
            timestampUtc.ToOffset(localOffset);
    }

    private sealed class FakeEventIdGenerator(Guid eventId)
        : IEventIdGenerator
    {
        public Guid NewEventId() => eventId;
    }
}
