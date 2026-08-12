# System Incident Monitor Architecture

> Status: Step 9 production device, Event Log, and process collectors implemented; cross-version/manual acceptance pending
>
> Last updated: 2026-08-03

This document records the assumptions, constraints, and decisions that future implementation work must preserve or deliberately supersede. A changed decision must include the reason, consequences, and tests or measurements that justify it.

## 1. Goals

System Incident Monitor is a vendor-neutral, offline Windows desktop diagnostic application. It captures signals from independent system collectors, normalizes them into a common event schema, persists them locally, and applies transparent deterministic correlation rules.

The design prioritizes:

- Reliable observation without requiring administrator privileges for basic use
- Failure isolation between collectors
- Bounded memory and storage use
- UI responsiveness during bursts
- Explicit privacy boundaries
- Testability without requiring physical hardware for ordinary automated tests
- Replaceable Windows integrations and future collectors

## 2. Non-goals for the first milestone

- AI diagnosis or probabilistic root-cause claims
- Vendor-specific runtime dependencies
- Remote monitoring, telemetry, cloud storage, or automatic upload
- High-volume ETW, Raw Input, network, file-system, GPU, or audio capture
- Capturing typed text or user content
- Full performance sampling
- A stable third-party plugin ABI

## 3. Context and dependency direction

```mermaid
flowchart LR
    Win["Windows APIs and managed watchers"] --> IW["Infrastructure.Windows"]
    IW --> AppSvc["Application"]
    Persist["Infrastructure.Persistence"] --> AppSvc
    Export["Infrastructure.Export"] --> AppSvc
    AppSvc --> Core["Core"]
    IW --> Core
    Persist --> Core
    Export --> Core
    Wpf["WPF App"] --> AppSvc
    Wpf --> IW
    Wpf --> Persist
    Wpf --> Export
```

The WPF application is the composition root. Infrastructure projects implement contracts owned by Core or Application. Core must not depend on WPF, SQLite, P/Invoke, Event Log, process, or service implementations.

## 4. Project responsibilities

| Project | Owns | Excludes |
|---|---|---|
| Core | Normalized events, incidents, correlations, value types, collector/rule contracts, validation | UI, database, native integration |
| Application | Pipeline, fan-out, collector supervision, health, queries, incident coordination, retention coordination | WPF controls, SQL, P/Invoke |
| Infrastructure.Windows | Windows collectors, narrow OS adapters, native interop, handle ownership | UI state, database writes |
| Infrastructure.Persistence | SQLite connection/schema/migrations, batched writes, queries, retention | Collector lifecycle, UI |
| Infrastructure.Export | Preview manifests, redaction, JSON Lines output | UI controls, collector lifecycle |
| App | WPF views/view models, host and DI composition, commands, UI batching | Direct SQL and direct P/Invoke |

All six source projects and four test projects now exist in the root solution. The disposable Step 6 notification runner is isolated under `tools/` and is not a production runtime dependency.

## 5. Step 1 toolchain and package baseline

| Component | Pinned version |
|---|---|
| .NET SDK feature band | `10.0.300`, `latestPatch` roll-forward |
| SDK used for Step 1 validation | `10.0.302` |
| C# | `14.0` |
| Microsoft.Data.Sqlite | `10.0.10` (reserved for the persistence step) |
| System.Diagnostics.EventLog | `10.0.10` |
| Microsoft.Extensions.Hosting | `10.0.10` |
| Microsoft.Extensions.DependencyInjection | `10.0.10` |
| Microsoft.NET.Test.Sdk | `18.8.1` |
| xunit.v3 | `3.2.2` |
| xunit.runner.visualstudio | `3.1.5` |

Versions are centralized in `Directory.Packages.props`; compiler/analyzer settings are centralized in `Directory.Build.props`. Nullable references, .NET analyzers, deterministic builds, x64, and warnings-as-errors are enabled.

## 6. Runtime event flow

1. A collector receives an OS callback or performs a cancellable observation.
2. At callback boundaries, it copies only the data needed to a collector-owned bounded buffer and returns promptly.
3. The collector enriches and publishes a normalized event to the shared bounded ingress channel.
4. One application pipeline reader assigns the session ID and monotonically increasing sequence.
5. The application fans the event out to registered, independently bounded batch sinks.
6. SQLite batches writes on a background task.
7. WPF batches dispatcher updates and maintains only a capped visible collection.
8. Incident and timeline queries read through application query contracts, not directly from WPF.

Collectors never write to SQLite or WPF collections.

## 7. Backpressure implementation

All queues are finite:

- Shared ingress capacity is initially 4,096 items.
- Ingress uses `BoundedChannelFullMode.Wait`; asynchronous `WriteAsync` producers receive backpressure.
- A collector that intentionally uses non-blocking `TryWrite` receives `false` when ingress is full. The pipeline rejection counter and that collector's dropped-event health counter increment.
- Every downstream sink declares a capacity, maximum batch size, flush interval, and full mode.
- `Wait` sinks preserve backpressure and are intended for persistence/correlation paths.
- `DropOldest` sinks never block fan-out and are intended only for recoverable views such as the future live display. Evictions increment that sink's dropped-event counter.
- Sink capacity is restricted to 1–1,000,000; batch size must be within that capacity; flush interval is positive and at most one minute.
- The persistence sink uses `Wait` mode with capacity 8,192, a maximum transaction batch of 256 events, and a 100 ms flush interval. These are initial safety values, not final performance claims.

Pipeline health reports current queue counts, accepted/rejected/sequenced totals, and per-sink delivered, dropped, failed-batch, failed-event, and sanitized last-error values. An ingress flush checkpoint proves that all earlier ingress events were offered to each sink; it does not claim that a sink has persisted them.

Native/OS callbacks still require a separate collector-owned bounded buffer because they must not wait on pipeline capacity. The session-only history is bounded to 10,000 events and one hour by default; correlation windows will also be bounded when implemented.

## 8. Storage baseline

- Provider: `Microsoft.Data.Sqlite`
- Migration style: application-owned, ordered, explicit schema migrations executed transactionally
- Current database schema: version 1 in `PRAGMA user_version`, with one `diagnostic_events` table and time/collector/category indexes
- Write model: one background writer, transaction batches bounded by count and time
- Journal mode: WAL with normal synchronization and foreign-key checking
- Indexed representation: queryable UTC milliseconds and normalized scalar fields
- Canonical representation: complete event JSON for lossless structured-property rehydration
- Lock policy: one-second SQLite busy timeout per attempt, four retries after the first attempt, 50 ms exponential delay capped at two seconds
- Query policy: parameterized filters and a hard 10,000-event result limit; all materialization runs away from the WPF dispatcher
- Recovery policy: preserve the unavailable database, publish a sanitized health code, and continue in session-only memory for the rest of the run
- Location: `%LOCALAPPDATA%\SystemIncidentMonitor\data\events.db`
- Internal logs: `%LOCALAPPDATA%\SystemIncidentMonitor\logs\`
- Configuration/profiles: `%LOCALAPPDATA%\SystemIncidentMonitor\config\`
- Exports: a user-selected location only
- Tests: unique temporary directories and databases

The application must not place its live database in the repository, installation directory, or a synchronized OneDrive location. Corrupt databases are preserved; they are never silently deleted or overwritten. Lock, access, version, I/O, or recovery failures activate an observable session-only health mode; its dedicated WPF status display is future work. Automatic repair or replacement is intentionally not attempted in Step 4.

Age cleanup and size cleanup delete the oldest rows in bounded chunks. File compaction runs only as an explicit retention operation and never on the WPF thread. Automatic retention scheduling and user-configurable limits are not connected yet. Candidate defaults remain 30 days and 500 MB until event-volume and purge-cost measurements are recorded.

### Step 4 storage assumptions

- A single pipeline persistence sink is the only production write path. Collectors cannot reference or call the store.
- `Microsoft.Data.Sqlite` exposes synchronous underlying SQLite operations, so initialization, inserts, queries, migrations, and retention are explicitly dispatched to worker-pool tasks.
- Event JSON is retained beside indexed columns to keep the version 1 event contract as the only structured serialization authority.
- An event ID is idempotent: repeating an insert for the same ID does not create a duplicate.
- Falling back after a storage failure does not copy older SQLite history into memory. Session-only mode begins with the batch that could not be safely written.
- Session-only mode is volatile by definition and is cleared at process exit.

## Step 5 live timeline implementation

- Step 5 originally registered `SyntheticEventCollector` to prove this route. It remains available only for explicit test composition; the production host now registers real device and Event Log collectors instead.
- The pipeline owns a `live-timeline` `DropOldest` sink with capacity 2,048, batches of at most 100, and a 100 ms flush interval.
- `LiveTimelineEventFeed` retains only the latest 2,000 events and reports revision gaps when a consumer falls behind.
- `TimelinePageViewModel` displays at most 1,000 rows and applies dispatcher updates in batches of at most 100.
- WPF uses a recycling, row-virtualized `DataGrid`; selecting a row reveals normalized details and the structured payload.
- The page host stretches selected views in both dimensions so the timeline grid receives the card's remaining height at the supported 980 x 640 minimum window size; an STA WPF layout test guards against the grid collapsing when the window is not maximized.
- Pausing blocks only feed consumption and dispatcher changes. The collector, pipeline, and SQLite writer continue. Resume performs a bounded query reload and then consumes newer feed revisions.
- Search, category/severity selection, and newest/oldest order build bounded `DiagnosticEventQuery` values. Stale reloads are cancelled.
- Collector health, storage mode, sink/feed displacement, and sanitized errors are surfaced without placing event payloads in internal logs.
- The live display is recoverable by design. Its sink may drop oldest updates, but loss is counted and persistence retains its separate wait-based integrity path.

## 9. Time and identity

- UTC is the persistence and correlation authority.
- Draft timestamps are converted to UTC and truncated to millisecond precision.
- Local timestamp includes an explicit UTC offset and must preserve the same instant as the UTC timestamp.
- `DateTimeOffset` is used at the contract boundary; timezone-unspecified `DateTime` values are not accepted.
- Missing event IDs are generated with UUID version 7; supplied IDs must be non-empty.
- A pipeline sequence provides stable same-timestamp ordering within a running session.
- Process identity is PID plus observed start time, not PID alone.
- Device identity prefers instance ID and interface path; VID/PID alone is never assumed unique.

Collectors create `DiagnosticEventDraft` values. `IDiagnosticEventNormalizer` is the single boundary that trims and validates content, assigns missing application-owned identity/time values, copies structured data, and produces an immutable `DiagnosticEvent`. Invalid source facts are rejected rather than silently truncated or invented.

Canonical event JSON is versioned, compact, camel case, and uses kebab-case enum strings. UTC is written with `Z`; local time retains its explicit offset; both use exactly three fractional digits. `sessionId` and `sequence` are either both present or both null. See `docs/event-schema.md`.

## 10. Collector lifecycle

The application supervisor owns collector start, stop, cancellation, retry, and health:

- Collector failures are isolated.
- Retries use capped exponential backoff with jitter and a finite attempt policy.
- Duplicate starts/subscriptions are prevented.
- Sleep/resume can trigger subscription revalidation.
- Shutdown has a finite grace period and reports unflushed work honestly.
- Collectors and adapters own and dispose their native handles, watchers, timers, and event records.

Standard health states are `Stopped`, `Starting`, `Running`, `Degraded`, `Retrying`, `Stopping`, and `Failed`.

The implemented default supervisor policy is three retries after the initial attempt, 250-millisecond exponential backoff capped at five seconds, plus or minus 20-percent jitter, and a five-second shutdown limit. Each collector runs in its own task. A failure or unexpected normal return affects only that collector. Duplicate IDs are rejected, and repeated supervisor starts are idempotent while running.

Collector start/lifetime and stop calls are scheduled away from the WPF startup/shutdown thread. This does not permit collectors to block indefinitely: cancellation and the supervisor shutdown bound still apply, and a non-cooperative task is reported rather than awaited forever.

Collector health retains one latest record per configured collector and a monotonically increasing revision. Waiting consumers observe a coalesced change and then read a fresh immutable snapshot, avoiding an unbounded health-event history.

## 11. Internal logging implementation

Step 1 includes a small application-internal file logging provider:

- Default directory: `%LOCALAPPDATA%\SystemIncidentMonitor\logs\`
- Bounded channel capacity: 2,048 entries
- Producer behavior: non-blocking `TryWrite`; rejected entries are counted
- Consumer behavior: one background asynchronous writer
- File limit: 5 MiB per file
- Retention: 10 files
- Overflow: a later log line reports the dropped-entry count when capacity permits
- Sanitization: control characters, current username, machine name, and user-profile path are redacted
- Exception logging: type only; messages and stack traces are excluded from the Step 1 provider
- Tests: host lifecycle logs use a temporary directory, never the repository or real local application-data directory

The WPF startup and normal close path await host start/stop and bounded logger flushes without synchronous-over-async calls. The logger is operational infrastructure only; it does not receive or store monitored diagnostic events.

## 12. Privacy architecture

Privacy is enforced at more than one boundary:

1. Collectors avoid acquiring forbidden data.
2. Normalization keeps only allowlisted raw properties and applies redaction.
3. Persistence stores the normalized/redacted representation by default.
4. Export uses a separate allowlist and applies redaction again.
5. The export preview shows included categories and any explicitly enabled sensitive options.

Raw Event Log XML is disabled by default because it may contain usernames, paths, addresses, machine names, or application data. Internal logs must not become a bypass around the event privacy policy.

## 13. Correlation principles

- Rules implement a common `ICorrelationRule` contract.
- Rules receive a current event and a bounded recent-event view.
- Results include confidence, contributing event IDs, time window, explanation, and possible interpretations.
- Rules are deterministic and independently testable.
- Rules never embed vendor-specific behavior.
- A temporal association is not reported as a confirmed cause.

## 14. Windows integration strategy

Windows operations sit behind narrow adapters so collectors can be tested with fakes.

### Device notifications

Step 6 compares `RegisterDeviceNotification`/`WM_DEVICECHANGE` with `CM_Register_Notification`. Both prototypes publish minimal callback facts into the same 1,024-entry bounded research queue; SetupAPI enrichment runs only on its consumer. Registration precedes present-interface enumeration so an arrival in the handoff window is still observable.

`CM_Register_Notification` is the implemented Step 7 production source because it is supported throughout the Windows 10/11 baseline and does not require a hidden top-level window or dedicated message-pump thread. The window approach remains a disposable comparison/fallback. Hardware acceptance remains conditional until a physical keyboard unplug/reconnect is observed on Windows 10 and Windows 11.

A case-insensitive 4,096-interface cache retains present/arrival metadata for removal observations and clears completely at session shutdown. Composite-device interfaces remain separate observations. Correlation may later group them by instance and parent evidence, but the collector must not silently collapse several Windows interface events into one guessed physical event.

### Event Log

Step 8 uses `System.Diagnostics.Eventing.Reader.EventLogWatcher`. The host creates one `IEventCollector` per enabled channel/query definition, giving each subscription its own supervisor task, status, retry lifecycle, and 1,024-record callback queue. System, Application, and Driver Frameworks User-Mode Operational are the initial defaults and are checked at runtime.

The watcher callback owns each delivered `EventRecord`, wraps it, and performs only a non-blocking bounded-queue transfer. Formatting, property selection, redaction, normalization, and pipeline publishing run on the collector worker. A rejected wrapper is disposed immediately and increments visible loss. Cancellation stops the watcher before completing/draining the queue; all remaining records are disposed.

Startup uses a one-record `EventLogReader` query probe so missing/disabled/invalid/inaccessible configuration fails before the long-lived watcher is considered running. The probe and any record it returns are disposed. Watchers use `readExistingEvents: false`, so only records written after registration enter the timeline.

Permanent configuration failures publish one degraded health event and remain cancellably alive without retry churn. A runtime watcher failure returns to the existing bounded supervisor retry policy. Other subscription collectors and device monitoring continue independently.

Raw XML is never requested. Localized formatted descriptions are optional, bounded, and redacted before persistence. Structured event data starts with an empty allowlist and enters the raw payload only through explicit name/index selections. Core provider/event/time/level/channel metadata is preserved when optional formatting or fields are unreadable.

### Processes

Step 9 uses a two-tier, watched-name-only strategy. When allowed, two `System.Management.ManagementEventWatcher` subscriptions listen to `Win32_ProcessStartTrace` and `Win32_ProcessStopTrace`; their WQL predicates contain only the executable names explicitly configured by the user. The source never requests command lines, executable paths, SIDs, usernames, or unrelated process records. `TIME_CREATED` supplies the trace timestamp, and `ExitStatus` is included only from a readable stop trace.

WMI process-trace access was denied to the non-elevated account on Windows 10 build 19045. Basic monitoring therefore does not depend on WMI: a one-second background reconciliation calls `Process.GetProcessesByName` only for the bounded watched list (32 names by default). It discovers already-running processes and observed starts/exits, while visibly degrading the collector to disclose that sub-interval processes and reliable exit codes can be missed. Elevation is never requested automatically. Native non-elevated tests observe a longer-lived `cmd.exe` start/exit through this fallback and verify cleanup; WMI trace delivery remains an optional access-dependent optimization requiring separate validation.

Both paths identify an instance with PID plus UTC start time. `Process.StartTime` is used when accessible; otherwise the first observation time is preserved and explicitly marked as an observed fallback. A missing start time, access denial, disappearance between polls, or unavailable exit status remains `unknown` and is never relabeled as a crash.

The source owns both WMI watchers atomically and disposes partially created watchers if either registration fails. Native callbacks perform a minimal copy into the collector's 1,024-entry bounded queue. Polling, WMI object reading, normalization, and publishing run away from the WPF thread. Reconfiguration stops and disposes the old source before applying the new revision, and collector shutdown has a five-second bound.

Restart-loop detection uses event timestamps rather than wall-clock sleeps: three starts of the same executable inside 30 seconds produce one warning until the window falls below threshold. At most 20 recent starts are retained for each bounded watched name. A recent exit followed by a start is labeled as an observed restart without inferring cause.

Responsiveness checking runs every five seconds only for a process exposing a top-level window. A background `SendMessageTimeout(WM_NULL, SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT)` probe has a 75 ms bound and publishes only state transitions. A process without a top-level window is `not-applicable`, not hung. The generated `LibraryImport` stub is the only reason the Windows infrastructure project enables unsafe compilation; application code does not manipulate unmanaged memory.

The Step 9 WPF Configuration page edits the in-memory watched-name registry immediately. The list is session-only until the profile/persistent configuration work in Step 14.

### Services

The first implementation will favor low-cost observation of watched services and will evaluate native status notification against managed polling. The application never changes service state.

### Global shortcut

The shortcut is unassigned by default. Registration conflicts are visible, and native registration is released on reconfiguration and shutdown.

## 15. Architecture decisions

### ADR-001: Root-level `.slnx` is canonical

- **Decision:** Use `SystemIncidentMonitor.slnx` at the Git repository root. Remove the nested empty `.sln`/`.slnx` placeholders.
- **Reason:** The installed .NET 10 toolchain supports `.slnx`; the root layout makes documentation, commands, projects, and CI paths unambiguous.
- **Consequence:** Contributors need a toolchain that supports `.slnx`. If an integration later requires `.sln`, add it only through a documented decision and keep one authoritative project list.

### ADR-002: .NET 10 LTS, WPF, and x64

- **Decision:** Target `net10.0-windows` with x64 as the supported architecture.
- **Reason:** It is the current LTS baseline selected for a new Windows desktop application.
- **Consequence:** SDK and package versions will be pinned in Step 1. x86 and Arm64 are outside the first milestone.

### ADR-003: Windows compatibility baseline

- **Decision:** Planned minimum Windows 10 version is 1809/build 17763 x64; Windows 11 x64 is also targeted.
- **Reason:** This includes an actively relevant Windows 10 LTSC baseline while avoiding claims about every historical Windows 10 build.
- **Consequence:** Windows 10 consumer builds outside Microsoft support are best-effort targets. Exact tested editions/builds must be published, and no compatibility claim exists before manual validation.

### ADR-004: Two publish modes

- **Decision:** Use framework-dependent builds for development/CI and self-contained `win-x64` as the primary release artifact.
- **Reason:** Development remains fast while users are not required to install a matching runtime.
- **Consequence:** Release size and servicing implications must be documented. Self-contained publishing does not extend OS vendor support.

### ADR-005: Explicit SQLite migrations without EF Core

- **Decision:** Use `Microsoft.Data.Sqlite` and application-owned transactional migrations.
- **Reason:** The storage model is focused and benefits from direct control over batching, WAL, retention, and recovery without adding an object-relational layer.
- **Consequence:** Migration review and integration tests are mandatory. SQL remains confined to the persistence project.

### ADR-006: Generic host is the composition/lifetime root

- **Decision:** Use Microsoft.Extensions.Hosting/DI/Logging/Configuration to compose the WPF process and background services.
- **Reason:** It supplies consistent lifecycle, cancellation, configuration, and logging primitives.
- **Consequence:** WPF startup and shutdown must explicitly start/stop the host without blocking the UI thread.

### ADR-007: Vendor behavior is configuration only

- **Decision:** Core and collectors contain no vendor-specific process names, device rules, or service names.
- **Reason:** The product is general-purpose and must remain replaceable and testable.
- **Consequence:** Example vendor names are allowed only in editable profiles or documentation.

### ADR-008: Bounded asynchronous internal file logging

- **Decision:** Use a small built-in `ILoggerProvider` with a bounded channel and background rolling writer for the application shell.
- **Reason:** Step 1 requires local internal diagnostics without adding a third-party logging dependency or blocking WPF logging calls on disk I/O.
- **Consequence:** The full redaction/health system will replace or extend this baseline later. Logging overflow is observable in the log but does not block or terminate the application.

### ADR-009: Draft-to-immutable event normalization boundary

- **Decision:** Collectors prepare mutable-initialization `DiagnosticEventDraft` values; one injected normalizer produces immutable `DiagnosticEvent` values before downstream use.
- **Reason:** Identity generation, UTC/local time handling, size bounds, controlled vocabulary, and structured-data ownership must not drift between collectors.
- **Consequence:** Oversized or malformed events fail with field-level validation errors. Collectors may omit application-owned event ID/time values, but no layer may invent source facts.

### ADR-010: Canonical versioned event JSON

- **Decision:** Version 1 event JSON uses camel-case fields, kebab-case string enums, exact millisecond timestamps, explicit nulls for unavailable optional fields, and structured JSON objects for raw payloads.
- **Reason:** SQLite rehydration and JSON Lines export need one tested representation rather than separate implicit conventions.
- **Consequence:** Incompatible field renames, type changes, or semantic changes require a new event schema version. Unsupported versions are rejected explicitly.

### ADR-011: Extensible in-application documentation

- **Decision:** The WPF shell contains an MVVM-driven **How it works** page made of expandable plain-language sections with honest availability labels.
- **Reason:** Diagnostic concepts and privacy boundaries must be understandable without requiring a user to read repository documentation.
- **Consequence:** Each later feature step updates or adds guide sections alongside the feature. Planned functionality remains labeled as planned until it is built and tested.

### ADR-012: One bounded ingress with independently bounded batch sinks

- **Decision:** Use one 4,096-item wait-based ingress channel and one bounded channel per registered sink. Sinks explicitly choose `Wait` or `DropOldest`.
- **Reason:** Integrity-oriented consumers need backpressure while a recoverable live display must not stop collection. Per-sink batching and failure counters isolate consumers without hiding loss.
- **Consequence:** A slow `Wait` sink eventually applies backpressure to ingress by design. A `DropOldest` sink may lose presentation notifications only when its counter makes that loss visible. Initial capacities remain subject to Step 15 measurement.

### ADR-013: Independent collector runners with bounded retry

- **Decision:** The supervisor owns one task per collector, uses capped exponential retry with jitter, prevents duplicate starts, and publishes coalesced current health snapshots.
- **Reason:** A collector failure must not terminate healthy collectors or create an unbounded self-restart loop.
- **Consequence:** Collectors treat `StartAsync` as their lifetime task and must honor cancellation/`StopAsync`. A non-cooperative collector cannot be forcibly terminated in-process; shutdown stops waiting after its bound and reports failure.

### ADR-014: Prefer Configuration Manager callbacks for production device notifications

- **Decision:** Implement `CM_Register_Notification` over a `RegisterDeviceNotification` hidden-window implementation for the Step 7 production collector.
- **Reason:** The supported baseline is Windows 10/11, while Configuration Manager notifications are supported from Windows 8 onward and do not couple collector lifetime to an HWND, window class, or message thread.
- **Consequence:** The production callback copies only bounded interface facts and returns immediately. `CM_Unregister_Notification` runs outside the callback and completes before callback context is released. The implementation is shipped in the development build, but hardware acceptance remains conditional until physical USB keyboard removal/arrival is recorded on Windows 10 and Windows 11.

### ADR-015: One supervised collector per Event Log subscription

- **Decision:** Represent each enabled channel/XPath pair as its own `WindowsEventLogCollector` and `EventLogWatcher`, with a bounded callback queue and independent health identity.
- **Reason:** Channel access, enabled state, query validity, and runtime watcher reliability vary independently. Per-subscription supervision prevents a disabled optional channel from restarting or stopping healthy System/Application watchers.
- **Consequence:** Collector IDs are `windows-event-log.<subscription-id>` and IDs/channel-query pairs must be unique. Permanent configuration errors stay degraded without retry churn; retryable watcher failures use the common bounded supervisor. Configuration UI/profile loading will construct these definitions in a later step without changing the collector boundary.

## 16. Assumptions

1. The first milestone is a per-user desktop application, not a Windows service.
2. Basic device, Event Log, process, and service observation can provide useful data without elevation, although individual sources may be inaccessible.
3. Users explicitly select watched processes, services, devices/highlights, and extra Event Log channels.
4. Default Event Log collection can be useful while raw XML remains disabled.
5. Incident export before the post-marker window closes will offer a clearly labeled partial snapshot or allow the user to wait; the exact UI choice remains open.
6. Full profile import/export is a later milestone, but first-milestone configuration uses versioned JSON-compatible models.
7. Portable mode is deferred; runtime data stays under local application data.
8. Network access is neither required nor initiated.
9. The repository may remain in OneDrive, but runtime databases and logs do not.
10. Automated tests can cover orchestration through fake adapters; real hardware remains a separate acceptance requirement.

## 17. Step 1 validation record

Validated on 2026-07-27:

- Windows 10 build 19045 x64
- .NET SDK 10.0.302
- Clean dependency restore
- Debug solution build: zero warnings and zero errors
- Six xUnit tests passed
- WPF process created a main window titled `System Incident Monitor`
- Normal main-window close stopped the host and exited with code 0
- Internal log contained host start, shutdown request, and host stop records
- The inspected lifecycle log contained neither the current username nor machine name

Windows 11 startup/shutdown remains unverified and is a Step 1 acceptance gate.

## 18. Step 2 validation record

Validated on 2026-07-27:

- Event, severity, category, collector status, incident, correlation, and collector-health models implemented
- Collector, clock, ID generator, correlation rule, query, persistence, redaction, and export contracts implemented
- UUID version 7 event ID generation and system clock registered through DI
- Canonical version 1 event JSON serialization implemented
- UTC/local offset, millisecond truncation, JSON round-trip, invalid-input, immutability, and domain-model tests passed
- Core architecture test confirms no WPF, SQLite, or Windows implementation assembly dependency
- WPF **How it works** page and navigation covered through a host/view-model test

No collector, event pipeline, persistence implementation, or export implementation is active in Step 2.

## 19. Step 3 validation record

Validated on 2026-07-27:

- Wait-based ingress is bounded and rejected `TryWrite` events are counted
- Fan-out assigns one session ID and stable sequence order
- Wait and drop-oldest sink modes remain bounded and expose loss
- Maximum-size and final partial batches are delivered
- A failing sink does not stop a healthy sink
- A failing collector does not stop a healthy collector
- Retry count, exponential delays, duplicate-start behavior, health transitions, cancellation, and shutdown are deterministic in tests
- Steady, burst, faulting, hanging, and cancellation-aware fake collectors are present in test infrastructure
- The generic host starts pipeline before supervisor and stops supervisor before pipeline
- The production host registers zero collectors and zero sinks, so no monitored events are acquired

## 20. Step 6 validation record

Validated on 2026-07-27 on Windows 10 build 19045 x64 with an x64, non-elevated .NET 10.0.10 process:

- `CM_Register_Notification` and `RegisterDeviceNotification` both registered for the selected interface classes without elevation.
- Ten all-class comparison cycles each held 14 registrations and released all 14 at stop.
- SetupAPI mapped 53 present interfaces: USB 8, HID 32, audio render 10, audio capture 2, and Bluetooth radio 1.
- Keyboard and mouse class enumeration produced no present interfaces on this machine; HID interfaces represented the attached input devices.
- Three repeated start/stop cycles per prototype passed the opt-in native lifecycle test with zero active registrations after each stop.
- The shared callback queue reported zero rejected events and both prototypes reported zero callback exceptions.
- The 4,096-entry metadata cache held mapped interfaces while active and was empty after every session stop.
- VID/PID parsing, conservative serial parsing, cache bounds, case-insensitive lookup, and cleanup have ordinary automated tests.
- The WPF dark-control correction was checked in the real application: search, buttons, selector, grid header/cells, and scrollbar rendered with readable dark chrome; timeline navigation and clean shutdown succeeded.

Not yet validated:

- A physical USB keyboard unplug/reconnect on Windows 10
- Any Windows 11 behavior
- Composite-interface event counts for one controlled physical removal/arrival cycle

Step 6 therefore has an implemented, testable spike but has **not** met its cross-version hardware exit criteria.

## 21. Step 7 implementation and validation record

Implemented on 2026-07-27:

- The production host enables `windows-device-notifications` by default and disables the synthetic collector by default.
- `CM_Register_Notification` registers USB, HID, keyboard, mouse, audio render/capture, and Bluetooth radio interface classes without an HWND or Event Viewer dependency.
- Native callbacks copy only timestamp, change, interface class, and a path capped at 4,096 characters into a wait-mode bounded channel using non-blocking `TryWrite`.
- The raw callback channel holds 1,024 facts. Rejected callback facts are counted and a `device-notification-loss` event is emitted as soon as the consumer can publish again.
- SetupAPI enrichment and pipeline writes run on the collector worker, not in the native callback or WPF thread.
- Present enumeration seeds a case-insensitive 4,096-entry metadata cache after registration. Arrivals refresh the cache; removals prefer it; shutdown clears it.
- `device-arrival` and `device-removal` events preserve the base Windows observation even when metadata is unavailable or the resolver fails.
- Allowlisted device metadata includes friendly name, manufacturer, setup class, instance/parent ID, VID/PID, serial when safely derived, interface class, and interface path.
- Correlation fields use device/class identifiers plus a SHA-256 interface-path hash. Full interface paths stay in the size-limited structured payload.
- Concurrent duplicate collector starts are rejected before a second native registration, and Configuration Manager registration/teardown is lifecycle-serialized.
- Ordinary fake-adapter tests cover arrival enrichment, cached removal identity, unavailable/throwing metadata, duplicate starts, cancellation, and cleanup.
- The opt-in Windows integration suite covers repeated production-source registration/teardown and present-interface mapping.
- On Windows 10 build 19045, the non-elevated x64 Release integration run passed all four native tests, including a full production-collector start/stop and three repeated source registration/teardown cycles.
- The complete Release solution built with zero warnings/errors; 61 ordinary tests passed and four explicitly opt-in native tests skipped in the ordinary run.
- The default WPF host opened a real main window and closed through normal host shutdown with exit code 0; its internal log contained no collector/startup failure.

Not yet validated:

- A controlled physical USB keyboard removal/reconnect reaching the WPF timeline on Windows 10
- Any Windows 11 behavior
- Sleep/resume revalidation
- Measured interface counts/latency for a physical composite device

Step 7 is therefore implemented but **not accepted** against its hardware exit criteria.

## 22. Step 8 implementation and validation record

Implemented on 2026-08-03:

- The production host enables independent System, Application, and Driver Frameworks User-Mode Operational subscriptions alongside device monitoring; synthetic generation remains off.
- Channel name, XPath, enabled state, formatted-description choice, and indexed structured-property allowlist are immutable validated configuration.
- One unavailable subscription emits a normalized degraded event and health state without stopping other collectors.
- `EventLogWatcher` callbacks transfer owned `EventRecord` wrappers through a 1,024-entry bounded queue without blocking on formatting, SQLite, the shared pipeline, or WPF.
- Record timestamps, provider, event ID, standard level/severity, channel, process/record/activity identifiers, summary, description, and allowlisted safe properties normalize into schema version 1.
- Formatted descriptions and selected string properties are bounded and redacted before persistence; raw XML is never requested.
- Fake-adapter tests cover normalization, time/severity mapping, redaction/allowlisting, unreadable records, permanent and retryable failures, overflow reporting, disposal, duplicate starts, cancellation, and clean restart.
- On non-elevated Windows 10 build 19045 x64, native tests pass for three repeated System and Application watcher start/stop cycles, missing-channel classification, invalid-XPath classification, and zero retained watchers.
- On that machine, System and Application are enabled and accessible; Driver Frameworks User-Mode Operational is disabled and therefore expected to show an isolated degraded health state.
- The complete Debug and Release solutions build with zero warnings/errors; 75 ordinary tests pass and nine explicitly opt-in native tests skip in each ordinary run. All nine native tests pass when enabled in both configurations on the Windows 10 validation machine.
- The self-contained `win-x64` Release publish succeeds. The packaged WPF process creates its main window, starts the production host, accepts a normal close request, and exits with code 0; its sanitized internal log contains the expected start/stop lifecycle with no collector/startup failure.

Not yet validated:

- A newly written matching Event Log record reaching the production WPF timeline without refresh
- Duplicate-delivery behavior under the documented manual trigger across full application restarts
- Windows 11 registration, delivery, and cleanup
- Access-denied classification against a real restricted channel

Step 8 is implemented but **not accepted** against all of its Windows/manual exit criteria. `README.md` contains the controlled Application-log delivery procedure.

## 23. Step 9 implementation and validation record

Implemented on 2026-08-03:

- The production host enables `windows-processes`, while its watched list starts empty and therefore collects no process activity by default.
- The WPF Configuration page accepts arbitrary executable filenames, rejects paths/duplicates, applies changes through a revisioned registry, caps the default list at 32, and clearly labels the list as session-only.
- Filtered WMI start/stop traces are attempted only for configured names; one-second watched-name polling provides the non-elevated fallback and already-running reconciliation.
- Process instances use PID plus exact or explicitly approximate UTC start time. Unknown start/exit facts remain unknown, and a non-zero code is not itself labeled a crash.
- The collector publishes observed-running, start, exit, restart-loop, responsiveness transition, degraded-source, and visible-loss events through a 1,024-entry bounded raw queue.
- Active instance state is capped at 4,096. Each of the at most 32 watched names retains at most 20 restart timestamps, and one warning is active per name/window.
- Responsiveness probes run off the UI thread, apply only to top-level windows, have a 75 ms native timeout, and treat non-timeout failures as unknown.
- WMI watchers are registered as an atomic pair, partially created watchers are disposed on failure, runtime watcher stops are visible, polling cancellation is finite, and reconfiguration/shutdown release the source.
- Deterministic tests cover configuration validation/signaling/bounds, PID/start identity, unknown and reliable exit codes, rapid short-lived restart sequences, single loop-warning behavior, meaningful responsiveness transitions, instance bounds, source degradation, cancellation, and host/UI composition.
- The Debug and Release solutions build with zero warnings/errors. Each ordinary suite run contains 87 passing tests and 10 explicitly skipped native tests; the targeted native suite contains 10 passing tests when enabled in both configurations.
- On non-elevated Windows 10 build 19045 x64, WMI process trace registration returned access denied. The same native test confirmed that fallback polling observed a controlled longer-lived `cmd.exe` start/exit and released all source resources. The fallback correctly reported the exit code as unknown.
- The self-contained `win-x64` Release publish succeeds. The packaged WPF process creates a main window, accepts a normal close request, exits with code 0, and records expected sanitized host start/stop messages without an unhandled failure.

Not yet validated:

- A watched process start/exit reaching the production WPF timeline through the documented manual procedure
- WMI trace delivery and reliable `ExitStatus` on an account allowed to subscribe
- A real unresponsive GUI transition without intentionally destabilizing user work
- Windows 11 configuration, delivery, responsiveness, and cleanup

Step 9 is implemented but **not accepted** against every manual/cross-version exit criterion. `README.md` contains the exact watched-process procedure and current polling limitation.

## 24. Open decisions and validation gates

| Decision | Resolve by | Evidence needed |
|---|---|---|
| Production sink capacities and UI batch interval | Steps 4, 5, 15 | Burst/load measurements |
| SQLite batch size/delay and retention defaults | Steps 4, 15 | Latency, growth, purge measurements |
| Final device notification API acceptance | Step 6/7 | CM production source implemented; physical Win10/Win11 evidence still required |
| Process observation strategy | Step 9 | Filtered optional WMI plus non-elevated polling selected; WMI access-enabled and Windows 11 evidence remain |
| Service observation interval/API | Step 10 | Resource and transition tests |
| Incident partial-export behavior | Step 11/12 | UX decision and boundary tests |
| Event Log message allowlist/redaction | Step 12 | Step 8 persistence redaction is tested; export preview/second-pass adversarial review remains |
| Timeline control and performance target | Step 5 | Virtualization and sustained-burst test |

## 25. Definition of architectural completion

An architectural change is complete only when:

- Dependency direction remains valid or the change is explicitly documented.
- Queue and storage bounds are known.
- UI-thread behavior is reviewed.
- Native and managed resource ownership is clear.
- Privacy acquisition, persistence, and export effects are reviewed.
- Tests cover the decision where feasible.
- Windows-specific claims have matching manual evidence.
