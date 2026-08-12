# Collector Design and Status

> Status: collector foundation plus Step 7 device, Step 8 Event Log, and Step 9 process collectors implemented
>
> Last updated: 2026-08-03

Collectors are independent, replaceable event sources. They observe Windows state, normalize observations, and publish them to the shared event pipeline.

## Contract

The `IEventCollector` interface exposes:

- Stable collector ID
- User-facing display name
- Whether some or all capabilities require administrator privileges
- Current health/status
- Cancellable start and stop operations
- A bounded-pipeline writer for normalized `DiagnosticEvent` values

`StartAsync` receives a `ChannelWriter<DiagnosticEvent>` and cancellation token. `StopAsync` is cancellable, and the collector itself is asynchronously disposable. The application supervisor—not the collector—owns retry policy.

## Collector rules

- Never write to SQLite.
- Never update WPF collections.
- Never invoke UI controls or dispatcher operations.
- Never block a Windows/native callback on enrichment or pipeline capacity.
- Emit normalized events, not collector-specific database records.
- Keep buffers bounded and report overflow.
- Treat access denial and unavailable metadata as degraded states.
- Dispose registrations, handles, watchers, records, timers, and cancellation resources.
- Prevent duplicate starts and subscriptions.
- Remain vendor-neutral.
- Do not collect forbidden content described in `PRIVACY.md`.

## Lifecycle

Collectors are supervised by the application:

1. `Stopped`
2. `Starting`
3. `Running`
4. `Degraded` when partially useful
5. `Retrying` after a recoverable failure
6. `Stopping`
7. `Failed` after the bounded retry policy is exhausted

A failure affects only the collector/subscription involved. The supervisor owns retry timing; collectors do not create unbounded self-restart loops.

Default supervisor policy:

- Three retry attempts after the initial run
- Exponential delay beginning at 250 milliseconds
- Delay capped at five seconds
- Bounded random jitter of plus or minus 20 percent
- Five-second shutdown bound
- Duplicate collector IDs rejected during composition
- Repeated supervisor start calls do not start a collector twice

Health is held as one current immutable record per configured collector rather than an event history. Consumers can wait for a coalesced revision change and then read the latest snapshot. Health includes status, retry attempt, next retry, last published event time, sanitized error code/description, elevation requirement, and rejected ingress-event count.

Step 3 test fakes cover steady publishing, bursts, repeated failure, cancellation, and cooperative/non-cooperative hangs. They are test infrastructure, not application features and are not registered in the production host.

## First-milestone collectors

### Device notification collector

**Status:** implemented and enabled by default; physical cross-version hardware acceptance pending

**Basic elevation:** no

**Source:** native Windows device notifications, with SetupAPI/Configuration Manager enrichment

Emitted events:

- `device-arrival`
- `device-removal`
- `device-notification-loss` when callback facts could not be queued or copied

Allowlisted properties when available:

- Friendly name
- Manufacturer
- Device class and interface class
- Device instance ID
- Interface path
- VID and PID
- Serial number
- Parent hub/controller
- Arrival/removal status

Removal metadata uses a case-insensitive cache populated by present enumeration and arrivals. The cache is limited to 4,096 interface paths and is cleared at collector shutdown. Composite devices may produce multiple interface events; these events remain observable and may later be grouped by deterministic correlation without being silently collapsed into one guessed physical event.

The production source uses Configuration Manager callbacks because they avoid a hidden window/message-pump dependency on the supported Windows 10/11 baseline. Registration happens before present-interface enumeration. The callback copies only timestamp, action, interface class, and a path capped at 4,096 characters into a 1,024-entry bounded buffer, then returns. Enrichment and pipeline writes happen on the collector worker.

If SetupAPI cannot resolve an interface, the base event still appears with `metadataStatus: unavailable` and a bounded error code where available. Removal events report `metadataStatus: cached` when identity came from the present cache. Interface paths are stored only in the structured raw payload; correlation uses a SHA-256 path hash plus available device/class identifiers.

Non-elevated registration, present-interface mapping, bounded removal-cache cleanup, repeated teardown, normalization, missing-metadata handling, and duplicate-start protection pass on Windows 10 build 19045 x64. A physical USB keyboard unplug/reconnect on both Windows 10 and Windows 11 is still required before Step 7 is accepted. See [device-notification-spike.md](device-notification-spike.md).

### Windows Event Log collector

**Status:** implemented and enabled by default; controlled live-delivery and Windows 11 acceptance pending

**Basic elevation:** normally no; channel-specific access may require elevation

**Source:** `System.Diagnostics.Eventing.Reader.EventLogWatcher`

Configuration:

- Channel name
- XPath query
- Enabled state
- Whether the localized formatted description is included
- Optional indexed structured-property allowlist

Default candidates:

- `System`
- `Application`
- `Microsoft-Windows-DriverFrameworks-UserMode/Operational`
- Other hardware, driver, and reliability channels only after runtime availability checks

One invalid, disabled, missing, or inaccessible channel must not prevent other subscriptions. Raw XML is disabled by default. Watchers and every delivered `EventRecord` are disposed.

The production host creates one independently supervised collector per enabled subscription. Default definitions are `System`, `Application`, and `Microsoft-Windows-DriverFrameworks-UserMode/Operational`, each with the `*` XPath query. Windows availability and enabled state are checked at startup. A permanent channel problem emits `event-log-subscription-degraded`, updates that collector's health, and keeps the collector alive without retry churn; a transient watcher failure returns to the supervisor's bounded retry policy.

Each watcher callback wraps the delivered `EventRecord` and attempts a non-blocking write to its collector-owned 1,024-record bounded queue. All property access, message formatting, normalization, redaction, and pipeline publishing run on the collector worker. A record rejected at either callback boundary is disposed immediately and counted; `event-log-record-loss` makes observed loss visible. Records remaining during cancellation are drained and disposed.

Before a watcher starts, a bounded one-record `EventLogReader` probe verifies that the configured query can execute and disposes the validation record. Watchers subscribe only to future records (`readExistingEvents: false`). Repeated start/stop native integration tests verify that no watcher remains registered.

Normalized `event-log-record` values include the best available UTC timestamp, provider, Windows event ID, channel, standard level mapping, process ID, record/activity identifiers, and safe description. Only explicitly selected indexed properties enter the structured payload. Unsupported property types become `null`; individual field/formatting failures do not discard the safer core metadata. Raw XML is never requested.

Formatted descriptions and selected string properties are bounded and redacted before persistence. Each selected string is capped at 1,024 UTF-8 bytes and the selected values share a 16,384-byte payload budget. The current redactor removes detected user-profile/drive/UNC paths, email addresses, HTTP(S) URLs, IPv4/IPv6 addresses, and the current username/computer name. If redaction cannot complete, that text is omitted and the collector becomes visibly degraded. Redaction is defense in depth, so users must still review later exports.

Automated fake-adapter tests cover normalization, severity/time mapping, allowlisting, redaction, unreadable records, permanent/retryable failures, overflow, disposal, duplicate starts, and restarts. Non-elevated native lifecycle tests pass for System and Application on Windows 10 build 19045 x64; missing-channel and invalid-query classification also pass. The Driver Frameworks default channel is disabled on that machine and correctly remains an independent degraded subscription. See `README.md` for the outstanding live-record and Windows 11 procedure.

### Process collector

**Status:** implemented in Step 9

**Basic elevation:** no for ordinary same-user processes; access varies

**Source:** filtered WMI process start/stop trace when accessible, with non-elevated watched-name polling reconciliation

Configuration:

- Arbitrary executable names
- Expected-running behavior, if explicitly configured
- Restart-loop time/count window
- Optional responsiveness interval

Events:

- `process-observed-running`
- `process-started`
- `process-exited`
- `process-restart-loop`
- `process-not-responding`
- `process-responsive`
- `process-observation-degraded`
- `process-observation-loss`

The configuration page accepts a filename such as `notepad.exe`, rejects paths, applies changes immediately, and caps the list at 32 names by default. The list is session-only until Step 14 profile persistence. The production source never requests command lines, paths, owners/SIDs, window titles, loaded modules, or unrelated process records.

When accessible, two filtered `ManagementEventWatcher` instances subscribe to `Win32_ProcessStartTrace` and `Win32_ProcessStopTrace`. `TIME_CREATED` supplies a millisecond-normalized UTC time and the stop trace can supply `ExitStatus`. If WMI access is denied, the source reports a sanitized degraded state and continues with one-second `Process.GetProcessesByName` reconciliation only for watched names. The fallback detects already-running and longer-lived processes without elevation, but can miss processes shorter than one polling interval and normally reports exit code as unknown.

Process instances are identified by PID plus observed UTC start time. `Process.StartTime` access failure uses the first observation timestamp and marks it as approximate. Missing exit code or permission is `unknown`, never automatically labeled a crash. Three starts in the default 30-second window produce one deterministic restart-loop warning; each watched name retains at most 20 start samples.

Every five seconds, a process with a top-level window receives a 75 ms `WM_NULL` probe through `SendMessageTimeout`. Only not-responding/recovered transitions are emitted. Console/background processes are not applicable, not unresponsive.

The native callback queue holds 1,024 observations by default and rejects non-blockingly with a visible loss event. Watcher registration is atomic, partial startup is disposed, reconfiguration releases old watchers, and shutdown is bounded. Non-elevated Windows 10 build 19045 validation confirmed the polling fallback observes a controlled `cmd.exe` start/exit and releases all resources. WMI access was denied in that session; WMI live delivery, manual WPF evidence, and Windows 11 validation remain outstanding.

### Windows service collector

**Status:** planned for Step 10

**Basic elevation:** enumeration/observation should normally be non-elevated; service-specific access varies

**Source:** managed polling or native service-status notification selected through measurement

Configuration:

- Service name selected from installed services
- Observation interval where polling is used
- Expected-running behavior, if explicitly configured

Planned events:

- Start/running
- Stop
- Pause
- Resume
- Transitional status
- Observed stop/start cycle
- Missing/inaccessible watched service

The collector never changes service state. A stop/start cycle is evidence of an observed transition, not proof of a crash or automatic recovery.

## Incident marker

The manual incident marker is an application command, not an OS collector. It still creates a normalized marker event so it can participate in timeline display, persistence, correlation, and export.

The timestamp is captured before requesting description text. The default incident range is two minutes before and one minute after the marker. The global shortcut is unassigned by default and uses a separately owned/disposed Windows registration.

## First-milestone placeholders

The following capabilities are registered only as disabled descriptors labeled **Not implemented**:

| Capability | First-milestone behavior | Future direction |
|---|---|---|
| Performance | No sampling | CPU, memory, disk, network throughput with downsampling |
| ETW | No trace session | Opt-in real-time ETW with explicit provider/session controls |
| Network | No network observation and no IP collection | Connectivity/state events with separate privacy design |
| Raw Input | No input registration | Selected key up/down diagnostics without text reconstruction |
| Plugin loading | No external code loading | Versioned, permissioned, documented plugin contract |

Disabled placeholders must not allocate watchers, start threads, request elevation, or imply data collection.

## Other planned collectors

These are documented but are outside the first milestone:

- Power and session
- Deep USB controller tracing
- Windows Error Reporting
- Application-hang detector
- File-system activity
- GPU/display-driver
- Audio endpoint
- Third-party plugins

Each future collector must use the same normalized pipeline, lifecycle, health, privacy, and test contracts.

## Collector health

Health information is internal operational state, separate from monitored system events. The UI will show:

- Current state
- Last successful observation
- Last sanitized error
- Retry count/next retry
- Buffer/overflow count
- Whether the collector is partially unavailable due to permissions

A diagnostic health event may be emitted when useful, but health reporting must not recursively flood a full pipeline.

## Testing contract

Every collector needs:

- Fake adapter tests for normal events
- Invalid/missing metadata tests
- Access-denied tests
- Start/stop idempotence tests
- Cancellation tests
- Duplicate-subscription tests
- Burst/overflow tests where callbacks can be frequent
- Disposal/lifetime review
- Privacy review

Real Windows integrations additionally require categorized integration tests and the manual evidence listed in `DEVELOPMENT_PLAN.md`.
