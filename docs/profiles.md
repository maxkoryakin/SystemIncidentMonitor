# Profile System

> Status: schema design; profile loading and UI are not implemented
>
> Last updated: 2026-08-03

Profiles are versioned JSON configuration documents. They select and highlight diagnostic data; they do not add vendor behavior to collectors or Core.

Full profile import/export and the example profile catalog are planned after the first milestone. First-milestone settings should still use compatible versioned configuration models so the later profile system does not require a rewrite.

Step 8 now has an immutable runtime model for Event Log subscription ID, channel, XPath, enabled state, formatted-description choice, and indexed property allowlist. It is composed in code for the current defaults; JSON profile loading and configuration UI remain unimplemented.

## Principles

- Profiles are data, not executable code.
- Vendor/product names are editable values only.
- Unknown properties are handled according to an explicit forward-compatibility policy.
- Invalid profiles never partially enable unsafe collection.
- Import shows validation errors and a change preview before applying.
- Import does not silently enable elevation or sensitive fields.
- Export excludes local secrets and unrelated user information.
- A schema version is mandatory.

## Planned top-level fields

| Field | Type | Purpose |
|---|---|---|
| `schemaVersion` | integer | Profile schema version |
| `id` | string | Stable profile identifier |
| `name` | string | User-facing name |
| `description` | string | Short purpose |
| `collectors` | object | Enabled state and collector settings |
| `devices` | array | Device identifiers/properties to highlight |
| `processes` | array | Executable names and observation settings |
| `services` | array | Windows service names and expectations |
| `eventLogs` | array | Channel and XPath/provider/event filters |
| `keywords` | array | Case/field-aware highlight terms |
| `correlation` | object | Rule enablement and time windows |
| `performance` | object | Future sample interval and retention settings |
| `incidents` | object | Pre/post marker duration |
| `storage` | object | Retention/session-only preferences |
| `export` | object | Default non-sensitive field inclusion |

The exact JSON schema is finalized with validation tests before profile loading is implemented.

## Illustrative shape

This example documents intent only; it is not yet accepted by application code.

```json
{
  "schemaVersion": 1,
  "id": "general-usb",
  "name": "General USB troubleshooting",
  "description": "Highlights Plug and Play changes and relevant Windows events.",
  "collectors": {
    "device-notifications": { "enabled": true },
    "windows-event-log": { "enabled": true },
    "process": { "enabled": false },
    "service": { "enabled": false }
  },
  "devices": [],
  "processes": [],
  "services": [],
  "eventLogs": [
    { "channel": "System", "query": "*", "enabled": true }
  ],
  "keywords": ["USB", "HID", "device"],
  "correlation": {
    "disconnectReconnectWindowSeconds": 30,
    "restartLoopWindowSeconds": 60
  },
  "incidents": {
    "beforeSeconds": 120,
    "afterSeconds": 60
  },
  "storage": {
    "sessionOnly": false
  },
  "export": {
    "includeRawPayload": false
  }
}
```

## Validation

Validation will cover:

- Supported schema version
- Required IDs/names
- Unique collector/profile entries
- Known collector IDs
- Valid executable/service identifiers
- Valid Event Log channel/XPath shape
- Positive, bounded intervals and retention values
- Supported correlation rule IDs
- No executable/script/plugin payload
- No silent sensitive-field enablement
- Reasonable string and collection size limits

Errors must identify the field and reason without applying a partial configuration. Warnings may identify unavailable local channels, services, processes, or devices without making the profile structurally invalid.

## Merge and activation behavior

Activation is planned as an explicit transaction:

1. Parse without changing runtime state.
2. Validate schema and privacy constraints.
3. Resolve local availability.
4. Show collectors/settings that will change.
5. Ask for confirmation when imported through the UI.
6. Stop/reconfigure/start affected collectors through the supervisor.
7. Roll back to the previous valid configuration if activation fails.

Profile activation must prevent duplicate subscriptions.

## Planned example profiles

### 1. General USB troubleshooting

- Device notifications
- System and useful available driver/hardware channels
- USB/HID/audio/Bluetooth highlights
- Disconnect/reconnect correlation
- No vendor values

### 2. Gaming and peripheral troubleshooting

- User-selected game/client processes
- User-selected peripheral services
- Device and relevant Event Log signals
- Restart-loop and process/device proximity correlation

### 3. Audio interruption troubleshooting

- Audio-class device highlights
- Audio-related available channels/providers
- User-selected audio processes/services
- Future audio endpoint and performance support noted as unavailable until implemented

### 4. Network interruption troubleshooting

- Relevant Windows Event Log channels in the first usable version
- Future network collector clearly marked unavailable until implemented
- IP collection disabled by default

### 5. RGB and peripheral software troubleshooting

May include editable example executable names such as:

- iCUE
- Armoury Crate
- SignalRGB
- OpenRGB
- Razer Synapse
- Logitech G Hub

These are configuration examples only. Core, collectors, correlation rules, and storage have no dependency on these products.

## Privacy

Profiles cannot:

- Enable telemetry or upload
- Add executable code
- Collect keyboard text
- Disable mandatory export preview
- Bypass redaction
- Enable raw Event Log XML without a future explicit sensitive-data control

Profile exports should include only monitoring configuration, not observed event history or local machine inventories unless the user chooses a separate diagnostic bundle export.

## Migration

Profile schema changes require:

- A documented version transition
- Deterministic migration or a clear unsupported-version error
- Tests for old, current, malformed, and future versions
- Preservation of user-edited vendor/config values
- No silent broadening of data collection
