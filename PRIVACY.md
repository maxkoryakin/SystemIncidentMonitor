# Privacy and Data Handling

> Status: Step 9 production device, Event Log, and opt-in process collection boundaries implemented
>
> Last updated: 2026-08-03

System Incident Monitor is a local troubleshooting utility. It is not employee-monitoring software, a keylogger, or a content-inspection tool.

## Current implementation

The WPF application registers local Windows device-notification, Event Log, and process collectors. It observes device-interface arrival/removal facts, allowlisted device metadata, new matching records from configured Event Log channels, and limited lifecycle/responsiveness facts only for executable names the user adds. It does not observe services, keyboard text, unrelated processes, or network activity. It has no telemetry, automatic upload, or connected export.

The normalized event model enforces bounded text, correlation-property, and raw-payload sizes. Structured input is copied before it leaves normalization. The Event Log collector uses explicit property allowlists and redacts detected paths, email addresses, HTTP(S) URLs, IP addresses, the current username, and the computer name before persistence. Export-specific preview and second-pass redaction remain future work.

Pipeline and collector failures record only component IDs, counters, health states, and exception type names. Exception messages and diagnostic payloads are not copied into application-internal error logs.

Step 6 also includes a separate, explicitly launched command-line research tool. It can observe Plug and Play interface arrival/removal and print device interface paths, instance IDs, parent IDs, and hardware identifiers to its console. It does not write those observations to the WPF timeline, event database, internal application log, or network. `--summary-only` suppresses device identifiers when only registration/count evidence is needed.

It writes only application-internal lifecycle records to:

```text
%LOCALAPPDATA%\SystemIncidentMonitor\logs\
```

The internal logger:

- Uses a bounded asynchronous queue
- Rolls files at 5 MiB
- Retains at most 10 files
- Redacts the current username, machine name, and user-profile path
- Removes control characters
- Logs exception types without exception messages or stack traces

The current records describe host start, shutdown, and sanitized application failures. They are not diagnostic timeline events.

## Local event storage

The local event database is stored at:

```text
%LOCALAPPDATA%\SystemIncidentMonitor\data\events.db
```

It is local-only, is not telemetry, and is never uploaded automatically. The database stores only normalized diagnostic events emitted by enabled collectors. The production host records device-interface arrivals/removals, configured Event Log records, and observations for explicitly watched executable names under the boundaries described below. The synthetic demonstration remains available only when a test host explicitly enables it.

If SQLite cannot be used after finite retries, the application preserves the database and switches to a bounded in-memory session store. That fallback holds at most 10,000 events and one hour by default and is erased when the process exits. User-configurable retention and visible storage controls remain future work.

## Core commitments

- No telemetry or automatic network transmission
- Fully functional offline
- Least-privilege operation
- Explicit labeling of features that require elevation
- Explicit user action and inclusion preview before export
- Bounded retention and a session-only mode
- Data minimization at collection, persistence, logging, and export

## Data the application may collect

When the corresponding collector is enabled, the application may store:

- UTC/local timestamps and event order
- Collector, category, severity, event type, source, and summary
- Plug and Play metadata such as friendly name, manufacturer, class, interface path, device instance ID, VID/PID, serial number when Windows exposes it, and parent hub/controller
- Watched process name, PID, observed start time, exit time, exit code only when reliably available, and limited top-level-window responsiveness state
- Watched Windows service name and observed status changes
- Configured Windows Event Log channel, provider, event ID, level, timestamp, and allowlisted/redacted properties
- Incident descriptions entered directly into the application
- Deterministic correlations and contributing event IDs
- Collector health, errors, retries, and dropped/display-lag counters
- In later milestones, aggregated resource samples and other explicitly enabled diagnostic signals

Collection is limited to data relevant to enabled diagnostic functions.

Step 9 process observation is opt-in by executable name. It does not store command lines, executable paths, environment variables, loaded modules, window titles, process owners/SIDs, or activity from names the user did not configure. The default list is empty and session-only. If WMI trace access is unavailable, polling queries only the configured names. Responsiveness uses a bounded `WM_NULL` liveness probe and does not inspect window content or user input.

## Data the application must never collect

- Normal keyboard text or reconstructed words
- Passwords
- Clipboard content
- Screenshots or screen recordings
- Document or file contents
- Browser history
- Email or message content
- Audio recordings
- Unrelated personal activity

The future Raw Input diagnostic mode, if implemented, may track the up/down state of a small user-selected diagnostic key set. It must never reconstruct typed text and is outside the first milestone.

## Sensitive data and Event Log handling

Windows Event Log formatted messages and raw XML may contain usernames, file paths, machine names, IP addresses, or application-specific data.

Default policy:

- Raw Event Log XML collection is disabled.
- Only an allowlisted metadata subset is normalized and persisted.
- Formatted messages are redacted before persistence.
- Raw payload fields are optional, structured, size-limited, and allowlisted.
- Redaction runs again during export.
- Collector errors and internal logs do not embed raw event payloads.

Step 8 enforces this policy in the production collector. Raw XML is never requested. Each subscription defaults to zero indexed event-data properties; properties enter storage only when configuration names and indexes them explicitly. Formatted descriptions are limited to 8,000 characters. Each selected string is limited to 1,024 UTF-8 bytes and all selected values share a 16,384-byte budget before normalization. Missing message resources or unreadable fields preserve only safer core metadata rather than broadening collection.

Redaction is defense in depth, not a guarantee that arbitrary provider text can never contain sensitive material in an unexpected form. The database remains private local diagnostic data and future exports must still show an inclusion preview and run the redactor again.

If a future option enables a sensitive field, it must be:

1. Off by default.
2. Explicitly enabled by the user.
3. Scoped to a clearly described feature.
4. Visible in the export preview.
5. Covered by retention and deletion behavior.

## Device-notification data

The active Step 7 collector records connection-state facts, not user input. It may persist the following when Windows supplies them:

- Arrival or removal time and interface class
- Interface path
- Friendly name, manufacturer, and device setup class
- Device and parent instance IDs
- USB VID/PID
- Serial number when it can be derived conservatively
- Metadata availability/error state

Interface paths, instance IDs, and serial numbers can identify hardware. They are retained only for troubleshooting, remain local, and will be disclosed in the export preview before any future export. Correlation uses a SHA-256 interface-path hash rather than duplicating the full path in its flat properties.

The collector never registers for raw keyboard input and never records keys, typed text, passwords, audio, file contents, or USB transfer payloads. A missing metadata lookup preserves only the base connection event and does not broaden collection.

## Local storage

Planned default locations:

```text
%LOCALAPPDATA%\SystemIncidentMonitor\data\
%LOCALAPPDATA%\SystemIncidentMonitor\logs\
%LOCALAPPDATA%\SystemIncidentMonitor\config\
```

Exports are written only to a location selected by the user.

The live database must not be stored in the installation directory or repository. The application should not silently move diagnostic data to a synchronized cloud directory.

## Retention and deletion

- Retention is configurable by age and maximum database size.
- Candidate defaults are 30 days and 500 MB, pending measurement.
- Cleanup deletes old records in bounded chunks.
- Session-only mode keeps a bounded in-memory history and does not persist monitored events.
- A suspected corrupt database is preserved when possible rather than silently deleted.
- Documentation must explain where local data is stored and how to remove it.

Database page reuse, WAL files, backups, and corruption recovery can affect immediate physical erasure. The final application must describe these limitations accurately.

## Internal application logs

Internal logs are separate from monitored diagnostic events. They may contain:

- Application version
- Component/collector IDs
- Health-state changes
- Error categories and sanitized exception details
- Retry and performance counters

They must not contain raw Event Log XML, typed text, document content, passwords, or unredacted diagnostic payloads. Logs have their own bounded retention policy.

## Export

No export is automatic.

Before creating an export, the application shows:

- Incident/time range
- Event and correlation counts
- Included field categories
- Application/Windows metadata included
- Enabled collectors and active configuration included
- Any sensitive options that are enabled
- Destination and output format

JSON Lines export uses an explicit field allowlist. CSV, text, and ZIP bundles are deferred but must use the same preview and redaction service.

Temporary or canceled exports must not be presented as complete. Export never implies upload.

## Network and IP addresses

The first milestone has no active network collector and sends no traffic. IP addresses are excluded from default collection and export. A future network collector must define a separate, explicit disclosure and data-minimization policy before implementation.

## Administrator privileges

Basic monitoring must run without administrator privileges. Individual Event Log channels or advanced future tracing modes may be inaccessible without elevation.

The application:

- Starts normally without prompting for elevation.
- Labels inaccessible/elevated features.
- Degrades individual collectors rather than failing the application.
- Never uses elevation to broaden collection silently.

## Privacy validation

Release-blocking tests and reviews include:

- Redaction of usernames, user-profile paths, machine names, IP addresses, and disallowed raw fields
- Export allowlist verification
- Internal-log inspection
- Database sample inspection
- Confirmation that keyboard use produces no text events
- Confirmation that no network connection is initiated
- Verification that disabled collectors acquire no data

Automated Step 8 tests cover user/machine/path/email/URL/IP redaction, nested structured strings, property allowlisting, and the permanent absence of raw XML from collector payloads.

Privacy regressions are defects even when the affected data never leaves the machine.

## Reporting a privacy issue

Until a public issue-reporting channel is established, do not attach real diagnostic databases or exports to bug reports. Reproduce with synthetic data where possible and describe the affected field/category without including personal content.
