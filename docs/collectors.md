# Collector Design and Status

> Status: collector foundation and Step 7 production device collector implemented
>
> Last updated: 2026-07-27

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

**Status:** planned for Step 8

**Basic elevation:** normally no; channel-specific access may require elevation

**Source:** `System.Diagnostics.Eventing.Reader.EventLogWatcher`

Configuration:

- Channel name
- XPath query
- Enabled state
- Optional allowlisted provider/event IDs/keywords

Default candidates:

- `System`
- `Application`
- `Microsoft-Windows-DriverFrameworks-UserMode/Operational`
- Other hardware, driver, and reliability channels only after runtime availability checks

One invalid, disabled, missing, or inaccessible channel must not prevent other subscriptions. Raw XML is disabled by default. Watchers and every delivered `EventRecord` are disposed.

### Process collector

**Status:** planned for Step 9

**Basic elevation:** no for ordinary same-user processes; access varies

**Source:** implementation spike will choose trace events plus polling/handle fallback

Configuration:

- Arbitrary executable names
- Expected-running behavior, if explicitly configured
- Restart-loop time/count window
- Optional responsiveness interval

Planned events:

- Start
- Exit
- Reliably observed exit/crash information
- Unexpected restart
- Rapid restart loop
- Responsiveness degradation when Windows provides a meaningful result

Process instances are identified by PID plus observed start time. Missing exit code or permission is `unknown`, never automatically labeled a crash.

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
