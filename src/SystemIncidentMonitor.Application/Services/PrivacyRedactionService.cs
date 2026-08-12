using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Services;

public sealed partial class PrivacyRedactionService :
    IRedactionService
{
    private readonly IDiagnosticEventNormalizer _normalizer;
    private readonly string? _currentUserName;
    private readonly string? _machineName;

    public PrivacyRedactionService(
        IDiagnosticEventNormalizer normalizer)
        : this(
            normalizer,
            Environment.UserName,
            Environment.MachineName)
    {
    }

    public PrivacyRedactionService(
        IDiagnosticEventNormalizer normalizer,
        string? currentUserName,
        string? machineName)
    {
        ArgumentNullException.ThrowIfNull(normalizer);
        _normalizer = normalizer;
        _currentUserName = NormalizeSensitiveValue(
            currentUserName);
        _machineName = NormalizeSensitiveValue(
            machineName);
    }

    public string RedactText(
        string value,
        RedactionPurpose purpose)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Enum.IsDefined(purpose))
        {
            throw new ArgumentOutOfRangeException(
                nameof(purpose));
        }

        string redacted = UserProfilePathRegex().Replace(
            value,
            "[redacted-user-path]");
        redacted = DrivePathRegex().Replace(
            redacted,
            "[redacted-path]");
        redacted = UncPathRegex().Replace(
            redacted,
            "[redacted-network-path]");
        redacted = EmailRegex().Replace(
            redacted,
            "[redacted-email]");
        redacted = UrlRegex().Replace(
            redacted,
            "[redacted-url]");
        redacted = Ipv4Regex().Replace(
            redacted,
            "[redacted-ip]");
        redacted = Ipv6CandidateRegex().Replace(
            redacted,
            match => IsIpv6(match.Value)
                ? "[redacted-ip]"
                : match.Value);
        redacted = ReplaceSensitiveValue(
            redacted,
            _currentUserName,
            "[redacted-user]");
        return ReplaceSensitiveValue(
            redacted,
            _machineName,
            "[redacted-machine]");
    }

    public DiagnosticEvent Redact(
        DiagnosticEvent diagnosticEvent,
        RedactionPurpose purpose)
    {
        ArgumentNullException.ThrowIfNull(diagnosticEvent);
        bool strict = purpose is
            RedactionPurpose.Export or
            RedactionPurpose.InternalLogging;
        IReadOnlyDictionary<string, string> properties =
            diagnosticEvent.CorrelationProperties.ToDictionary(
                pair => pair.Key,
                pair => strict
                    ? RedactText(pair.Value, purpose)
                    : pair.Value,
                StringComparer.Ordinal);
        DiagnosticEvent redacted = _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                EventId = diagnosticEvent.EventId,
                TimestampUtc = diagnosticEvent.TimestampUtc,
                TimestampLocal = diagnosticEvent.TimestampLocal,
                CollectorId = diagnosticEvent.CollectorId,
                Category = diagnosticEvent.Category,
                Severity = diagnosticEvent.Severity,
                EventType = diagnosticEvent.EventType,
                Source = RedactText(
                    diagnosticEvent.Source,
                    purpose),
                Summary = RedactText(
                    diagnosticEvent.Summary,
                    purpose),
                DetailedDescription = RedactText(
                    diagnosticEvent.DetailedDescription,
                    purpose),
                DeviceInstanceId = strict
                    ? RedactOptional(
                        diagnosticEvent.DeviceInstanceId,
                        purpose)
                    : diagnosticEvent.DeviceInstanceId,
                ProcessId = diagnosticEvent.ProcessId,
                ServiceName = strict
                    ? RedactOptional(
                        diagnosticEvent.ServiceName,
                        purpose)
                    : diagnosticEvent.ServiceName,
                WindowsEventId =
                    diagnosticEvent.WindowsEventId,
                ProviderName = RedactOptional(
                    diagnosticEvent.ProviderName,
                    purpose),
                CorrelationProperties = properties,
                RawPayload = RedactRawPayload(
                    diagnosticEvent.RawPayload,
                    purpose),
            });

        if (diagnosticEvent.SessionId is Guid sessionId &&
            diagnosticEvent.Sequence is long sequence)
        {
            redacted = redacted.WithPipelineIdentity(
                sessionId,
                sequence);
        }

        return redacted;
    }

    private string? RedactOptional(
        string? value,
        RedactionPurpose purpose) =>
        value is null
            ? null
            : RedactText(value, purpose);

    private JsonElement? RedactRawPayload(
        JsonElement? payload,
        RedactionPurpose purpose)
    {
        if (payload is null)
        {
            return null;
        }

        using var stream = new MemoryStream();

        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteRedactedJson(
                writer,
                payload.Value,
                purpose);
        }

        using JsonDocument document = JsonDocument.Parse(
            stream.ToArray());
        return document.RootElement.Clone();
    }

    private void WriteRedactedJson(
        Utf8JsonWriter writer,
        JsonElement value,
        RedactionPurpose purpose)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();

                foreach (JsonProperty property in
                         value.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    WriteRedactedJson(
                        writer,
                        property.Value,
                        purpose);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();

                foreach (JsonElement item in value.EnumerateArray())
                {
                    WriteRedactedJson(
                        writer,
                        item,
                        purpose);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(
                    RedactText(
                        value.GetString() ?? string.Empty,
                        purpose));
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }

    private static string? NormalizeSensitiveValue(
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string normalized = value.Trim();
        return normalized.Length >= 3
            ? normalized
            : null;
    }

    private static string ReplaceSensitiveValue(
        string value,
        string? sensitiveValue,
        string replacement) =>
        sensitiveValue is null
            ? value
            : value.Replace(
                sensitiveValue,
                replacement,
                StringComparison.OrdinalIgnoreCase);

    private static bool IsIpv6(string candidate)
    {
        int colonCount = candidate.Count(character => character == ':');

        if (colonCount < 3 &&
            !candidate.Contains("::", StringComparison.Ordinal))
        {
            return false;
        }

        string withoutScope = candidate.Split('%')[0];
        return IPAddress.TryParse(
                   withoutScope,
                   out IPAddress? address) &&
               address.AddressFamily ==
               System.Net.Sockets.AddressFamily.InterNetworkV6;
    }

    [GeneratedRegex(
        @"[A-Z]:\\Users\\[^\\\s\""'<>]+(?:\\[^\s\""'<>]+)*",
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex UserProfilePathRegex();

    [GeneratedRegex(
        @"[A-Z]:\\[^\s\""'<>]+",
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex DrivePathRegex();

    [GeneratedRegex(
        @"\\\\[^\\\s\""'<>]+\\[^\s\""'<>]+",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex UncPathRegex();

    [GeneratedRegex(
        @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}",
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(
        @"https?://[^\s\""'<>]+",
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(
        @"\b(?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}\b",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(
        @"[0-9A-F:%]*:[0-9A-F:%]+",
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex Ipv6CandidateRegex();
}
