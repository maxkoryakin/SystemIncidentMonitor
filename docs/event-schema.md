# Normalized Diagnostic Event Schema

> Status: implemented in Step 2 and used by production device/Event Log/process collectors through Step 9
>
> Current schema version: `1`
>
> Last updated: 2026-08-03

Every collector publishes the same immutable `DiagnosticEvent`. A collector first prepares a `DiagnosticEventDraft`; `IDiagnosticEventNormalizer` validates it, fills application-owned identity and time values when absent, and returns the event that downstream code may use.

Collectors do not write to SQLite or WPF. Production device arrival/removal, Event Log, and explicitly watched process records use the same pipeline, persistence, query, and WPF route previously proven with synthetic data.

## Fields

| Model property | JSON name | Type | Required normalized value | Limit or rule |
|---|---|---|---|---|
| `SchemaVersion` | `schemaVersion` | integer | Yes | Always `1` |
| `EventId` | `eventId` | UUID | Yes | Non-empty; generated as UUID version 7 when a draft omits it |
| `SessionId` | `sessionId` | UUID or null | No | Non-empty when set; paired with `sequence` |
| `Sequence` | `sequence` | integer or null | No | Positive when set; paired with `sessionId` |
| `TimestampUtc` | `timestampUtc` | ISO 8601 string | Yes | UTC, exactly millisecond precision |
| `TimestampLocal` | `timestampLocal` | ISO 8601 string | Yes | Explicit offset, same instant as UTC |
| `CollectorId` | `collectorId` | string | Yes | Max 128; lower-case letters/digits with non-adjacent `-` or `.` separators |
| `Category` | `category` | string enum | Yes | Known non-`unknown` category |
| `Severity` | `severity` | string enum | Yes | Known non-`unknown` severity |
| `EventType` | `eventType` | string | Yes | Max 128; lower-case kebab case |
| `Source` | `source` | string | Yes | Max 512 |
| `Summary` | `summary` | string | Yes | Max 1,024 |
| `DetailedDescription` | `description` | string | Yes | Empty string when unavailable; max 8,192 |
| `DeviceInstanceId` | `deviceInstanceId` | string or null | No | Max 1,024 |
| `ProcessId` | `processId` | integer or null | No | Positive when present |
| `ServiceName` | `serviceName` | string or null | No | Max 1,024 |
| `WindowsEventId` | `windowsEventId` | integer or null | No | Non-negative when present |
| `ProviderName` | `providerName` | string or null | No | Max 512 |
| `CorrelationProperties` | `correlationProperties` | string dictionary | Yes | Empty object when unavailable; limits below |
| `RawPayload` | `rawPayload` | JSON object or null | No | Maximum 65,536 UTF-8 bytes |

Leading and trailing whitespace is removed from text fields during normalization. An unavailable optional text value becomes `null`; an unavailable detailed description becomes an empty string.

## Controlled values

Categories serialize as:

- `device`
- `event-log`
- `process`
- `service`
- `incident`
- `collector-health`
- `application`
- `correlation`
- `performance`
- `power-session`
- `network`
- `etw`
- `audio`
- `display`
- `file-system`
- `input`
- `other`

Severities serialize as:

- `trace`
- `information`
- `notice`
- `warning`
- `error`
- `critical`

The internal `unknown` enum values are sentinels and are rejected by normalization. JSON writes enum values as lower-case kebab-case strings; numeric enum values are not accepted.

Event types are stable lower-case kebab-case tokens. Current production types include `device-arrival`, `device-removal`, `device-notification-loss`, `event-log-record`, `event-log-record-unreadable`, `event-log-record-loss`, `event-log-subscription-degraded`, `process-observed-running`, `process-started`, `process-exited`, `process-restart-loop`, `process-not-responding`, `process-responsive`, `process-observation-degraded`, and `process-observation-loss`. Planned examples include `service-status-changed`, `incident-marked`, `collector-degraded`, and `collector-recovered`. Vendor names never form part of this controlled vocabulary.

The Step 5 demonstration uses `synthetic-device-signal`, `synthetic-process-signal`, `synthetic-service-signal`, `synthetic-event-log-signal`, and `synthetic-application-signal`. Its summaries begin with `[Synthetic]`, and its raw payload contains only `synthetic: true` plus a generated sample number.

## Time rules

- UTC is authoritative for persistence, filtering, incident windows, and correlation.
- A draft timestamp is converted to UTC and truncated—not rounded—to milliseconds.
- If a draft has no time, the injected `IClock.UtcNow` is used.
- If a draft supplies a local timestamp, it must represent the same instant as the UTC timestamp. Otherwise normalization fails.
- If local time is omitted, the injected clock converts the normalized UTC instant to local time.
- JSON UTC uses `yyyy-MM-ddTHH:mm:ss.fffZ`.
- JSON local time uses `yyyy-MM-ddTHH:mm:ss.fff±HH:mm`.
- JSON input must contain exactly three fractional digits and an explicit `Z` or numeric offset.

These rules are covered by tests using positive and negative offsets, sub-millisecond inputs, and serialize/deserialize round trips.

## Correlation properties

Correlation properties are a small, flat, immutable copy used by deterministic rules:

- Maximum 64 entries
- Key maximum 128 characters
- Value maximum 1,024 characters
- Keys are trimmed and converted to lower case
- Keys use lower-case letters/digits with non-adjacent `-` or `.` separators
- Keys and values cannot be empty
- Keys that become duplicates after normalization are rejected

Examples include `device.instance`, `device.interface.path-hash`, `device.vid`, `device.pid`, `process.name`, `process.instance`, `service.name`, `event.channel`, `event.provider`, and `event.id`.

VID/PID alone is not treated as unique device identity. Process correlation should use PID plus observed start time when available.

The Step 7 device collector uses `device.change`, `device.interface.class`, `device.interface.path-hash`, and, when available, `device.instance`, `device.parent`, `device.vid`, and `device.pid`. Its structured raw payload allowlists the interface path, class GUID/ID, metadata status/error, friendly name, manufacturer, device class, instance/parent IDs, VID/PID, and serial. It never contains typed keyboard text.

Each Step 8 Event Log subscription uses a collector ID shaped as `windows-event-log.<subscription-id>`. Its correlation properties contain `event.channel`, `event.provider`, and, when present, `event.id`, `event.record-id`, and `event.activity-id`. The structured payload contains bounded core metadata, formatted-description availability, selected indexed properties, read-failure counts, and `rawXmlIncluded: false`. Formatted text and selected string properties are redacted before the event is normalized for persistence.

The Step 9 process collector uses collector ID `windows-processes`. Lifecycle events include `process.name`, `process.instance`, `process.start-time-status`, `process.restart`, and `process.exit-code-status`. `process.instance` combines PID with the best available UTC start time; the status distinguishes an exact Windows time from the first observed fallback. `process.exit-code` appears only when the source marked it reliable. The structured payload allowlists only executable name, PID, start time/status, optional exit code/status, responsiveness state, observation-source label, and restart flag. It excludes command line, executable path, owner/SID, environment, modules, and window text.

## Raw payload

`rawPayload` is an optional, size-limited JSON object. Arrays, primitive JSON values, and payloads larger than 65,536 UTF-8 bytes are rejected.

The normalized event owns a clone of the JSON value, so it does not depend on a collector's temporary `JsonDocument`. A raw payload is not permission to copy an entire source record: each collector must use an allowlist and exclude sensitive or unrelated content. The Step 8 collector never requests raw Event Log XML. Export may omit raw payload even when local storage contains it.

## Canonical serialization

`DiagnosticEventJsonSerializer` is the canonical event JSON serializer:

- UTF-8-compatible compact JSON
- camel-case field names
- stable lower-case kebab-case category and severity strings
- all model fields present; optional values use JSON `null`
- empty detailed descriptions serialize as `""`
- empty correlation properties serialize as `{}`
- raw payload remains structured JSON rather than an escaped JSON string
- unknown additive properties are ignored by the version 1 reader
- unsupported schema versions are rejected
- `sessionId` and `sequence` must both be present or both be null

Deserialization passes the record through the same normalizer, so size, controlled-value, identity, time, and structured-data rules also apply to rehydrated JSON.

## Example

```json
{
  "schemaVersion": 1,
  "eventId": "01900000-0000-7000-8000-000000000001",
  "sessionId": "01900000-0000-7000-8000-000000000002",
  "sequence": 42,
  "timestampUtc": "2026-07-27T16:20:31.245Z",
  "timestampLocal": "2026-07-27T12:20:31.245-04:00",
  "collectorId": "device-notifications",
  "category": "device",
  "severity": "notice",
  "eventType": "device-removed",
  "source": "USB input device",
  "summary": "A monitored device interface was removed.",
  "description": "Windows reported removal of a Plug and Play device interface.",
  "deviceInstanceId": "REDACTED_EXAMPLE_INSTANCE",
  "processId": null,
  "serviceName": null,
  "windowsEventId": null,
  "providerName": null,
  "correlationProperties": {
    "device.vid": "0000",
    "device.pid": "0000"
  },
  "rawPayload": null
}
```

This is an illustrative event, not evidence from an implemented collector.

## Validation behavior

Invalid drafts produce `DiagnosticEventValidationException` containing the field-level validation errors. Normalization does not truncate oversized content because silent truncation could corrupt identity or correlation; the producing collector must select a smaller, safe representation and try again.

The pipeline may assign `sessionId` and `sequence`, but it must not invent source facts such as a device serial, process exit code, service cause, or crash classification.

## Versioning

- Schema version travels with each serialized event.
- Additive optional fields may remain within version 1 only when version 1 readers can safely ignore them.
- A removal, rename, type change, or semantic change requires a new schema version.
- New readers must explicitly migrate or reject older/newer incompatible versions.
- SQLite migration version and event schema version are separate.
- Export formats must identify the event schema version they contain.

## SQLite persistence mapping

Database migration version and event schema version remain separate. SQLite schema version 1 stores:

- UTC time as Unix milliseconds for range filtering and stable ordering
- collector, category, severity, event type, source, summary, description, and applicable identifiers in parameterized scalar columns
- the complete canonical event JSON as the rehydration authority
- an insertion row ID used only as the stable tie-breaker when timestamps match

The event ID has a unique constraint, making a retried batch idempotent. Session ID and sequence are either both absent or both present. Correlation properties and raw payload remain structured in canonical JSON and are verified by database round-trip tests.

Queries can filter inclusive UTC ranges, collector IDs, categories, severities, and escaped case-insensitive text. Every query has a hard result limit of 10,000 events. Database reads and writes are materialized on worker-pool tasks rather than the WPF dispatcher.
