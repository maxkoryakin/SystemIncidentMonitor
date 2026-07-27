using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Core.Services;

public sealed class DiagnosticEventNormalizer(
    IClock clock,
    IEventIdGenerator eventIdGenerator) : IDiagnosticEventNormalizer
{
    public DiagnosticEvent Normalize(DiagnosticEventDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var errors = new List<string>();

        string collectorId = NormalizeRequired(
            draft.CollectorId,
            nameof(draft.CollectorId),
            DiagnosticEventSchema.MaximumCollectorIdLength,
            errors);
        string eventType = NormalizeRequired(
            draft.EventType,
            nameof(draft.EventType),
            DiagnosticEventSchema.MaximumEventTypeLength,
            errors);
        string source = NormalizeRequired(
            draft.Source,
            nameof(draft.Source),
            DiagnosticEventSchema.MaximumSourceLength,
            errors);
        string summary = NormalizeRequired(
            draft.Summary,
            nameof(draft.Summary),
            DiagnosticEventSchema.MaximumSummaryLength,
            errors);
        string description = NormalizeDescription(
            draft.DetailedDescription,
            errors);
        string? deviceInstanceId = NormalizeOptional(
            draft.DeviceInstanceId,
            nameof(draft.DeviceInstanceId),
            DiagnosticEventSchema.MaximumIdentifierLength,
            errors);
        string? serviceName = NormalizeOptional(
            draft.ServiceName,
            nameof(draft.ServiceName),
            DiagnosticEventSchema.MaximumIdentifierLength,
            errors);
        string? providerName = NormalizeOptional(
            draft.ProviderName,
            nameof(draft.ProviderName),
            DiagnosticEventSchema.MaximumProviderNameLength,
            errors);

        ValidateControlledValues(draft, collectorId, eventType, errors);
        ValidateNumericIdentifiers(draft, errors);

        IReadOnlyDictionary<string, string> correlationProperties =
            NormalizeCorrelationProperties(
                draft.CorrelationProperties,
                errors);
        JsonElement? rawPayload = NormalizeRawPayload(
            draft.RawPayload,
            errors);

        DateTimeOffset timestampUtc = TruncateToMilliseconds(
            (draft.TimestampUtc ?? clock.UtcNow).ToUniversalTime());
        DateTimeOffset timestampLocal = TruncateToMilliseconds(
            draft.TimestampLocal ?? clock.ToLocalTime(timestampUtc));

        if (timestampLocal.UtcDateTime != timestampUtc.UtcDateTime)
        {
            errors.Add(
                "The local timestamp conversion must preserve the UTC instant.");
        }

        if (errors.Count > 0)
        {
            throw new DiagnosticEventValidationException(errors);
        }

        Guid eventId = draft.EventId.GetValueOrDefault();

        if (eventId == Guid.Empty)
        {
            eventId = eventIdGenerator.NewEventId();
        }

        if (eventId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "The event ID generator returned an empty ID.");
        }

        return new DiagnosticEvent(
            eventId,
            timestampUtc,
            timestampLocal,
            collectorId,
            draft.Category,
            draft.Severity,
            eventType,
            source,
            summary,
            description,
            deviceInstanceId,
            draft.ProcessId,
            serviceName,
            draft.WindowsEventId,
            providerName,
            correlationProperties,
            rawPayload);
    }

    private static DateTimeOffset TruncateToMilliseconds(
        DateTimeOffset timestamp)
    {
        long truncatedTicks =
            timestamp.Ticks - (timestamp.Ticks % TimeSpan.TicksPerMillisecond);
        return new DateTimeOffset(truncatedTicks, timestamp.Offset);
    }

    private static string NormalizeRequired(
        string? value,
        string fieldName,
        int maximumLength,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{fieldName} is required.");
            return string.Empty;
        }

        string normalized = value.Trim();

        if (normalized.Length > maximumLength)
        {
            errors.Add(
                $"{fieldName} cannot exceed {maximumLength} characters.");
        }

        return normalized;
    }

    private static string NormalizeDescription(
        string? value,
        List<string> errors)
    {
        string normalized = string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim();

        if (normalized.Length >
            DiagnosticEventSchema.MaximumDescriptionLength)
        {
            errors.Add(
                $"{nameof(DiagnosticEventDraft.DetailedDescription)} cannot " +
                $"exceed {DiagnosticEventSchema.MaximumDescriptionLength} characters.");
        }

        return normalized;
    }

    private static string? NormalizeOptional(
        string? value,
        string fieldName,
        int maximumLength,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string normalized = value.Trim();

        if (normalized.Length > maximumLength)
        {
            errors.Add(
                $"{fieldName} cannot exceed {maximumLength} characters.");
        }

        return normalized;
    }

    private static void ValidateControlledValues(
        DiagnosticEventDraft draft,
        string collectorId,
        string eventType,
        List<string> errors)
    {
        if (!Enum.IsDefined(draft.Category) ||
            draft.Category == EventCategory.Unknown)
        {
            errors.Add("Category must be a known, non-unknown value.");
        }

        if (!Enum.IsDefined(draft.Severity) ||
            draft.Severity == DiagnosticSeverity.Unknown)
        {
            errors.Add("Severity must be a known, non-unknown value.");
        }

        if (collectorId.Length > 0 &&
            !IsStableToken(collectorId, allowDot: true))
        {
            errors.Add(
                "CollectorId must use lowercase letters, digits, hyphens, or dots.");
        }

        if (eventType.Length > 0 &&
            !IsStableToken(eventType, allowDot: false))
        {
            errors.Add(
                "EventType must be a lowercase kebab-case value.");
        }
    }

    private static void ValidateNumericIdentifiers(
        DiagnosticEventDraft draft,
        List<string> errors)
    {
        if (draft.ProcessId <= 0)
        {
            if (draft.ProcessId.HasValue)
            {
                errors.Add("ProcessId must be positive when supplied.");
            }
        }

        if (draft.WindowsEventId < 0)
        {
            errors.Add(
                "WindowsEventId cannot be negative when supplied.");
        }
    }

    private static ReadOnlyDictionary<string, string>
        NormalizeCorrelationProperties(
            IReadOnlyDictionary<string, string>? properties,
            List<string> errors)
    {
        if (properties is null || properties.Count == 0)
        {
            return new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(StringComparer.Ordinal));
        }

        if (properties.Count >
            DiagnosticEventSchema.MaximumCorrelationPropertyCount)
        {
            errors.Add(
                "CorrelationProperties cannot contain more than " +
                $"{DiagnosticEventSchema.MaximumCorrelationPropertyCount} entries.");
        }

        var normalizedProperties = new Dictionary<string, string>(
            StringComparer.Ordinal);

        foreach ((string keyValue, string propertyValue) in properties)
        {
            string key = keyValue?.Trim().ToLowerInvariant() ?? string.Empty;
            string value = propertyValue?.Trim() ?? string.Empty;

            if (key.Length == 0)
            {
                errors.Add(
                    "CorrelationProperties cannot contain an empty key.");
                continue;
            }

            if (!IsStableToken(key, allowDot: true))
            {
                errors.Add(
                    $"Correlation property key '{key}' is not a stable token.");
            }

            if (key.Length >
                DiagnosticEventSchema.MaximumCorrelationKeyLength)
            {
                errors.Add(
                    $"Correlation property key '{key}' is too long.");
            }

            if (value.Length == 0)
            {
                errors.Add(
                    $"Correlation property '{key}' cannot have an empty value.");
            }

            if (value.Length >
                DiagnosticEventSchema.MaximumCorrelationValueLength)
            {
                errors.Add(
                    $"Correlation property '{key}' has a value that is too long.");
            }

            if (!normalizedProperties.TryAdd(key, value))
            {
                errors.Add(
                    $"Correlation property '{key}' is duplicated after normalization.");
            }
        }

        return new ReadOnlyDictionary<string, string>(
            normalizedProperties);
    }

    private static JsonElement? NormalizeRawPayload(
        JsonElement? rawPayload,
        List<string> errors)
    {
        if (rawPayload is null)
        {
            return null;
        }

        JsonElement payload = rawPayload.Value;

        if (payload.ValueKind != JsonValueKind.Object)
        {
            errors.Add("RawPayload must be a JSON object when supplied.");
            return null;
        }

        int payloadBytes = Encoding.UTF8.GetByteCount(payload.GetRawText());

        if (payloadBytes > DiagnosticEventSchema.MaximumRawPayloadBytes)
        {
            errors.Add(
                "RawPayload cannot exceed " +
                $"{DiagnosticEventSchema.MaximumRawPayloadBytes} UTF-8 bytes.");
        }

        return payload.Clone();
    }

    private static bool IsStableToken(
        string value,
        bool allowDot)
    {
        bool previousWasSeparator = true;

        foreach (char character in value)
        {
            bool isSeparator =
                character == '-' || (allowDot && character == '.');

            if (isSeparator)
            {
                if (previousWasSeparator)
                {
                    return false;
                }

                previousWasSeparator = true;
                continue;
            }

            if (!char.IsAsciiLetterLower(character) &&
                !char.IsAsciiDigit(character))
            {
                return false;
            }

            previousWasSeparator = false;
        }

        return value.Length > 0 && !previousWasSeparator;
    }
}
