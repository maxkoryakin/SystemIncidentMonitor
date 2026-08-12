# System Incident Monitor — Incremental Development Plan

> Status: Step 9 process collector implemented; manual WPF and cross-version acceptance records pending.
>
> Last updated: 2026-08-03

## 1. Purpose of this document

This is the working roadmap for building **System Incident Monitor** without trying to implement the entire product in one pass. It translates the product description into small, testable increments with an explicit exit condition for every step.

### Progress

| Step | Status |
|---|---|
| 0 — Confirm decisions and establish documentation | Complete (2026-07-27) |
| 1 — Scaffold the solution and application host | Implemented; validated on Windows 10 build 19045, Windows 11 pending |
| 2 — Define the event schema and collector contracts | Complete (2026-07-27) |
| 3 — Build the bounded pipeline and collector supervisor | Complete (2026-07-27) |
| 4 — Add SQLite persistence and retention | Complete (2026-07-27) |
| 5 — Prove the vertical slice with a fake collector | Complete (2026-07-27) |
| 6 — Device notification technical spike | Implemented; physical Win10/Win11 acceptance pending |
| 7 — Production device collector | Implemented; physical Win10/Win11 acceptance pending |
| 8 — Implement the Windows Event Log collector | Implemented; live delivery/Windows 11 acceptance pending |
| 9–16 | Not started |

Future development work should:

1. Select the first incomplete step.
2. Re-read the architectural constraints and risks in this document.
3. Implement only that step and its tests.
4. Build and run the relevant tests.
5. Record decisions or deviations in `ARCHITECTURE.md`.
6. Mark the step complete only when its exit criteria are met.

Passing a unit test is not sufficient proof that a Windows integration works. Hardware, Event Log, process, service, power, and global-shortcut integrations require targeted Windows testing as identified below.

## 2. Repository status at planning time

The repository currently contains:

- An empty Git repository with no commits.
- An untracked `SystemIncidentMonitor/` directory.
- An empty `SystemIncidentMonitor.sln`.
- A minimal `SystemIncidentMonitor.slnx` that currently lists the empty `.sln` as a solution item.
- No projects, source code, tests, packages, documentation, or `AGENTS.md`.

Step 0 selected the root-level `SystemIncidentMonitor.slnx` as canonical and removed the nested empty solution placeholders. The proposed project layout below keeps the Git repository root as the documentation and build root.

## 3. Product boundaries

### First milestone

The first milestone delivers one reliable vertical slice:

- WPF application shell using MVVM
- Shared normalized event pipeline
- SQLite event storage and session-only mode
- Native device arrival/removal collector
- Real-time Windows Event Log collector
- Configurable process collector
- Configurable Windows service collector
- Manual incident marker and configurable global shortcut
- Searchable and filterable live timeline
- JSON Lines incident export with preview and redaction
- A small initial set of deterministic correlation rules
- Collector isolation, bounded retry, health reporting, and graceful shutdown
- Automated tests and the requested documentation
- Non-functional placeholders for performance, ETW, network, Raw Input, and plugin loading

### Explicitly deferred from the first milestone

- Full performance monitoring and performance graphs
- ETW and deep USB controller tracing
- Active network-connectivity monitoring
- Windows Error Reporting collection
- Application-hang detection beyond a conservative process responsiveness check
- Raw Input diagnostics
- File-system activity collection
- GPU/display-driver collection
- Audio-endpoint collection
- Third-party plugin execution
- Full profile catalog and advanced profile-management UI
- CSV, text-report, and ZIP bundle exports
- AI-based diagnosis
- Telemetry, cloud features, or automatic uploads

Deferred work must not be simulated by empty data or presented as available in the UI. Placeholders should be clearly labeled **Not implemented** and must remain disabled.

## 4. Non-negotiable architectural rules

1. The core architecture is vendor-neutral. Vendor names may appear only in editable example profiles or documentation.
2. Collectors publish normalized `DiagnosticEvent` values to the event pipeline. They never write to SQLite or WPF collections directly.
3. The WPF UI does not own collector lifetimes and does not perform blocking I/O.
4. Internal application logs are separate from monitored diagnostic events.
5. All queues and in-memory histories are bounded.
6. Event timestamps are captured in UTC at the earliest reliable point and retain millisecond precision.
7. One failing collector cannot stop the pipeline or other collectors.
8. Elevated access is optional. Basic monitoring starts and remains useful without administrator privileges.
9. The application does not collect keyboard text, passwords, clipboard data, screenshots, browser history, document contents, or file contents.
10. No data leaves the machine automatically. Export always requires an explicit user action and an inclusion preview.
11. Correlation is deterministic, transparent, and testable. It suggests interpretations but does not assert causation.
12. Native handles, event records, watchers, cancellation sources, timers, and database resources are disposed deterministically.
13. A feature is not called complete until its automated checks pass and its required Windows/manual checks are recorded.

## 5. Technology baseline and compatibility decision

The initial recommendation is:

- C# on **.NET 10 LTS**, pinned with `global.json`
- WPF targeting `net10.0-windows`
- x64 as the supported application architecture
- Microsoft.Extensions.Hosting, DependencyInjection, Configuration, and Logging
- SQLite through `Microsoft.Data.Sqlite` with application-owned transactional migrations
- xUnit for unit and integration tests

As of this plan, .NET 10 is the current active LTS release and the installed development machine has .NET SDK 10.0.302. Step 1 will pin the SDK feature band and centralize exact package versions.

The planned minimum target is Windows 10 version 1809/build 17763 x64 and Windows 11 x64. Framework-dependent builds will be used for development/CI, while the primary release artifact will be a self-contained `win-x64` publish.

### Windows 10 support caveat

Microsoft's current modern-.NET support table limits supported Windows 10 combinations to listed LTSC/Enterprise releases because ordinary Windows 10 editions have reached end of support. The product requirement still targets Windows 10 x64 and Windows 11 x64.

This must be handled explicitly:

- Define the exact Windows 10 builds/editions on which the application is expected to run.
- Treat self-contained publishing as a deployment choice, not as a way to claim Microsoft support for an unsupported OS.
- Maintain a Windows 10 manual-test machine or VM and a Windows 11 test machine.
- State the tested OS builds in `README.md`; do not make a broader compatibility claim than the evidence supports.

References:

- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)
- [.NET supported Windows versions](https://learn.microsoft.com/en-us/dotnet/core/install/windows)
- [WPF overview](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/overview/)

## 6. Proposed solution structure

The exact names may change during scaffolding, but dependency direction should not.

```text
/
├─ AGENTS.md
├─ ARCHITECTURE.md
├─ CONTRIBUTING.md
├─ DEVELOPMENT_PLAN.md
├─ PRIVACY.md
├─ README.md
├─ Directory.Build.props
├─ Directory.Packages.props
├─ global.json
├─ SystemIncidentMonitor.slnx
├─ docs/
│  ├─ collectors.md
│  ├─ event-schema.md
│  ├─ profiles.md
│  └─ troubleshooting.md
├─ profiles/
│  └─ examples/
├─ src/
│  ├─ SystemIncidentMonitor.Core/
│  ├─ SystemIncidentMonitor.Application/
│  ├─ SystemIncidentMonitor.Infrastructure.Windows/
│  ├─ SystemIncidentMonitor.Infrastructure.Persistence/
│  ├─ SystemIncidentMonitor.Infrastructure.Export/
│  └─ SystemIncidentMonitor.App/
└─ tests/
   ├─ SystemIncidentMonitor.Core.Tests/
   ├─ SystemIncidentMonitor.Application.Tests/
   ├─ SystemIncidentMonitor.Infrastructure.Tests/
   └─ SystemIncidentMonitor.App.Tests/
```

### Project responsibilities

| Project | Responsibility | Must not depend on |
|---|---|---|
| Core | Event and incident models, value types, collector and rule contracts, validation, correlation results | WPF, SQLite, Windows APIs |
| Application | Pipeline orchestration, collector supervision, event fan-out, incidents, retention coordination, queries | WPF controls, P/Invoke details |
| Infrastructure.Windows | Device, Event Log, process, service, power/session integrations and native interop | WPF view models, SQLite |
| Infrastructure.Persistence | SQLite schema, migrations, batched writer, queries, retention | WPF, collectors |
| Infrastructure.Export | JSON Lines export, preview manifest, redaction | WPF controls, collectors |
| App | WPF views/view models, host composition, commands, navigation, UI batching | Direct P/Invoke and direct SQL |

The test projects should use fake clocks, fake collectors, temporary databases, and generated events. Windows-only integration tests must be categorized so ordinary unit-test runs remain deterministic.

## 7. Runtime design

### 7.1 Event flow

```text
Windows/native callbacks, watchers, and polling loops
                    │
                    ▼
          Independent event collectors
                    │
                    ▼
       Bounded shared ingress channel
                    │
                    ▼
   Validation, normalization, and sequencing
          │         │           │
          ▼         ▼           ▼
   Correlation   Persistence   Live-view feed
     window       batch queue    batch queue
          │         │           │
          └─────────┴─────┬─────┘
                          ▼
                 Incident/query services
```

The shared channel has one application-level reader. That reader validates each event once and fans it out to independently bounded downstream paths. SQLite and the UI are consumers of the application pipeline; collectors know nothing about them.

### 7.2 Backpressure strategy

The initial capacities must be measured during load testing and then documented in `ARCHITECTURE.md`. Start with conservative finite values rather than an unbounded queue.

- Shared ingress: bounded and configured to wait so normal producers slow down instead of silently discarding events.
- Native callback boundary: never block an OS callback or WPF message hook. Copy the minimum event data into a small collector-owned bounded buffer and return. A background collector task enriches and publishes it.
- Persistence queue: bounded and wait-based because persisted event integrity has priority.
- UI queue: bounded and allowed to coalesce or drop oldest display notifications. This must not drop stored diagnostic events. On resume or detected UI lag, reload the missing range through the query service.
- Correlation history: bounded by both time and count.
- Session-only history: bounded by configurable count and age because there is no database fallback.

Every overflow must increment a health counter and produce a visible collector/pipeline warning as soon as capacity permits. Never recursively flood the same full queue with overflow warnings.

### 7.3 Event normalization

`DiagnosticEvent` will include all fields in the product specification plus a schema version. Normalization rules:

- Generate a unique ID at ingestion if a collector cannot safely do so.
- Capture `TimestampUtc` immediately and normalize to UTC with millisecond precision.
- Preserve local time together with its UTC offset; never treat an unspecified `DateTime` as local implicitly.
- Use stable enum/string values for category, severity, and event type.
- Use empty/null optional fields consistently.
- Keep correlation properties small, flat, string-based, and case-consistent.
- Store only allowlisted structured raw fields by default.
- Never rely on display text as the only machine-correlatable value.
- Add a pipeline sequence number for stable same-timestamp display ordering, without treating it as globally durable identity.

The full field contract, nullability, enum values, size limits, and versioning rules belong in `docs/event-schema.md` before collectors are implemented.

### 7.4 Collector lifecycle and isolation

Each collector runs under a supervisor:

- Start collectors independently.
- Translate exceptions into collector health state and internal logs.
- Retry recoverable failures with capped exponential backoff and jitter.
- Stop retrying after a bounded threshold until manual retry or a relevant system transition.
- Prevent concurrent duplicate starts and subscriptions.
- Use linked cancellation and enforce a finite shutdown timeout.
- Report `Starting`, `Running`, `Degraded`, `Retrying`, `Stopped`, and `Failed` states.
- Re-establish subscriptions after sleep/resume where necessary.

The supervisor never interprets domain events. It manages lifecycle only.

### 7.5 Persistence

SQLite design goals:

- One background write path with transaction batching by maximum count or maximum delay.
- WAL mode, a finite busy timeout, parameterized statements, and schema migrations.
- UTC timestamps stored in a sortable lossless representation.
- Correlation properties and allowlisted raw payload stored as JSON text.
- Separate tables for events, incidents, incident markers/links, correlations, sessions, collector errors, and schema metadata.
- Useful indexes centered on UTC time, collector, severity/category, incident range lookup, and optional entity identifiers.
- Chunked retention deletion by age followed by size-based cleanup.
- Database-size calculation includes the main database and WAL behavior; purging rows alone must not be presented as immediate file shrinkage.
- No routine `VACUUM` on the UI path. Maintenance runs only under controlled idle/shutdown conditions.
- Locked database: finite retries, visible degraded state, and a user-selectable session-only fallback.
- Suspected corruption: never silently delete the file. Close it, preserve/rename it when possible, create a clean database, and report recovery details.

Default retention values should be selected only after volume measurements. Candidate starting values are 30 days and 500 MB, both user-configurable.

### 7.6 UI responsiveness

- Use a virtualized timeline control.
- Keep the displayed collection capped independently from persisted history.
- Batch view-model updates on the UI dispatcher at a measured interval rather than dispatching every event.
- Pause only visual updates; collection, persistence, and correlation continue.
- Search/filter through cancellable background queries for persisted ranges.
- Cancel stale queries when filters change.
- Load details and raw JSON on demand.
- Avoid synchronous database, Event Log, service, process, or device calls from commands and property getters.

### 7.7 Privacy boundary

Event Log messages and raw XML can contain usernames, paths, machine names, addresses, or application data. Therefore:

- Raw Event Log XML is off by default.
- Default collection uses an allowlist of metadata fields and a redacted formatted summary.
- A central redaction service runs during normalization and again during export as defense in depth.
- Export uses an allowlist, not a list of a few known forbidden fields.
- Sensitive-field enablement must be explicit, scoped, disclosed, and represented in the export preview.
- Collector health logs must avoid embedding unredacted payloads.
- First-milestone network support is a disabled placeholder and stores no IP addresses.

`PRIVACY.md` and export-redaction tests are release blockers.

## 8. Risky Windows integrations

These require an early technical spike and real-machine validation.

| Area | Risk | Planned mitigation and proof |
|---|---|---|
| Device notifications | WPF message lifetime, composite devices producing multiple notifications, metadata disappearing before removal is enriched | Isolate native registration behind a Windows adapter; use a dedicated hidden message window or an independently owned native callback; cache metadata by interface path/instance ID; test keyboard unplug/reconnect, composite USB, HID, and audio devices |
| Device metadata | Mapping interface paths to instance IDs and querying SetupAPI/Configuration Manager properties is error-prone | Wrap every native handle in a safe/disposable type; copy structures carefully; retain raw return codes in internal logs; create pure parsing tests for VID/PID/serial extraction |
| Event Log | Missing/disabled/inaccessible channels, malformed XPath, callbacks after disposal, and undisposed `EventRecord` objects | One isolated watcher per configured channel/query; validate configuration; dispose every record/watcher; degrade only the affected subscription; test invalid and access-denied channels |
| Processes | Events can be missed during rapid starts/exits; exit code and responsiveness may be unavailable without a retained handle or permission | Compare WMI trace events with a polling/handle fallback during a spike; identify instances by PID plus start time; report unknown instead of guessing crash state; test restart loops |
| Services | Managed polling is not truly instantaneous; service handles can deny access; transient states can be missed | Start with configurable low-cost polling for watched services, then evaluate native status notifications; preserve observed transitions only; correlate SCM logs without claiming causation |
| Global shortcut | Registration can conflict with other software and is tied to a window/message pump | Default to unassigned; validate modifiers; show registration failure; unregister deterministically; test app restart and shortcut reconfiguration |
| Sleep/resume and shutdown | Subscriptions and timers may become stale; shutdown time is short | Centralize power/session signals, trigger collector revalidation after resume, bound shutdown flushing, and test repeated sleep/resume cycles |
| SQLite/OneDrive | The repository is under OneDrive, but a live database in a synchronized development or user folder can be locked or copied mid-write | Store runtime data in the appropriate local application-data directory, not the repository or synced profile path; use temp locations in tests |

### Device collector implementation direction

The first spike should compare:

- `RegisterDeviceNotification` plus `WM_DEVICECHANGE`, hosted by a dedicated hidden `HwndSource`/message window; and
- Configuration Manager notification APIs available on supported Windows versions.

Selection criteria are: coverage across device-interface classes, removal metadata availability, independence from the main window, cleanup reliability, behavior through sleep/resume, and no elevation requirement.

The collector should cache enrichment data while the device is present. On removal, it should emit the cached identity together with the removal notification rather than querying a device that may no longer be enumerable. Composite-device notifications should remain individually observable, while a later deterministic rule may group them into a likely physical-device incident.

## 9. Incremental implementation sequence

Do not start the next step while the current step has compilation failures, failing required tests, or an undocumented architectural deviation.

### Step 0 — Confirm decisions and establish documentation — Complete 2026-07-27

Tasks:

- Decide the canonical solution format and repository layout.
- Confirm .NET target, minimum Windows builds/editions, deployment model, and SQLite provider.
- Create `ARCHITECTURE.md` and record assumptions and accepted tradeoffs.
- Create root `AGENTS.md` with architectural constraints, build/test commands, privacy rules, and definition of done.
- Create the remaining requested documentation as accurate skeletons with clearly marked future sections.
- Add ignore rules for IDE, build, test, database, and exported diagnostic artifacts.

Exit criteria:

- A new contributor can identify the target platform, dependency direction, standard commands, first-milestone scope, and privacy boundary without reading source code.
- No placeholder solution file ambiguities remain.

### Step 1 — Scaffold the solution and application host

Tasks:

- Create projects according to the chosen structure.
- Pin the SDK and centralize compiler/package settings.
- Configure nullable reference types, analyzers, warnings policy, x64, and deterministic builds.
- Create the WPF shell and generic host/DI composition root.
- Add internal file logging to a local application-data location.
- Add a basic CI-friendly restore/build/test command sequence.

Exit criteria:

- Clean restore and build succeed from the repository root.
- The WPF shell starts and exits cleanly on Windows 10 and Windows 11 test environments.
- The DI container can be created in an automated smoke test.

### Step 2 — Define the event schema and collector contracts

**Status:** Implemented and automatically validated on 2026-07-27. Windows-specific behavior is not part of this step.

Tasks:

- Define event, severity, category, collector status, incident, correlation, and health models.
- Define collector, clock, ID generator, correlation rule, query, persistence, redaction, and export contracts.
- Document schema versioning and serialization rules.
- Add model validation and timestamp tests.

Exit criteria:

- Normalization and timestamp tests pass, including UTC/local offset and millisecond round trips.
- Core has no Windows, WPF, or SQLite dependencies.
- `docs/event-schema.md` matches the tested model.

### Step 3 — Build the bounded pipeline and collector supervisor

**Status:** Implemented and automatically validated on 2026-07-27. The production host starts the runtime with no collectors or sinks until later steps register them.

Tasks:

- Implement bounded ingress and downstream fan-out.
- Implement start/stop orchestration, failure isolation, health states, bounded retry, and graceful cancellation.
- Add fake collectors for steady events, bursts, failures, hangs, and cancellation.
- Add overflow metrics and health reporting.

Exit criteria:

- A failed fake collector does not stop healthy fake collectors.
- Burst, batching, cancellation, retry-limit, duplicate-start, and shutdown tests pass.
- Tests prove queues remain bounded and make event-loss behavior visible.

### Step 4 — Add SQLite persistence and session-only history — Complete 2026-07-27

Tasks:

- Define the initial schema and migration mechanism.
- Add the single background batched writer.
- Add time-range and filter queries.
- Add age/size retention and recovery behavior.
- Add a bounded in-memory session store.

Exit criteria:

- Batch insert, ordering, structured-property round trip, lock/retry, migration, retention, and cancellation tests pass.
- No collector references the persistence project.
- Database work is absent from the UI thread.

### Step 5 — Prove the vertical slice with a fake collector — Complete 2026-07-27

Tasks:

- Connect a fake collector through the real pipeline, persistence, query layer, and WPF timeline.
- Implement batched dispatcher updates and UI virtualization.
- Add pause/resume display, search, filters, sorting, category/severity toggles, and event detail expansion.
- Display collector health and errors.

Exit criteria:

- Generated events appear live and remain searchable after being persisted.
- Pausing the view does not pause collection.
- A sustained synthetic burst does not freeze the UI or grow memory without limit.
- UI behavior is covered at the view-model level; a manual UI smoke checklist is recorded.

### Step 6 — Device notification technical spike — Implemented 2026-07-27; hardware acceptance pending

Tasks:

- Implement the smallest disposable prototype for each viable native notification approach.
- Measure which device classes are observed without elevation.
- Validate mapping from interface path to device instance and metadata.
- Validate cache behavior on removal and cleanup on shutdown.
- Record the selected approach and rejected alternative in `ARCHITECTURE.md`.

Exit criteria:

- On at least one Windows 10 x64 and one Windows 11 x64 machine, a physical USB keyboard unplug and reconnect produces timestamped prototype observations without Event Viewer.
- Native registrations and handles are released after repeated start/stop cycles.
- Known composite-device duplication behavior is documented.

This spike is disposable research. It is not the production collector.

### Step 7 — Implement the production device collector — Implemented; hardware acceptance pending

Tasks:

- Convert the selected native approach into an isolated collector.
- Enrich arrivals with friendly name, manufacturer, class, instance ID, interface path, VID/PID, serial when available, and parent when available.
- Cache present-device metadata for removals.
- Normalize arrival/removal events and expose degraded metadata states.
- Add pure parsing tests and Windows integration tests.

Exit criteria:

- A physical USB keyboard unplug and reconnect appears on the real application timeline without elevation and without depending on Event Viewer.
- Missing metadata does not suppress the base event.
- Start/stop/resume cycles do not create duplicate subscriptions.
- Native-resource review is complete.

### Step 8 — Implement the Windows Event Log collector

Implementation status (2026-08-03): production collectors, configuration models, runtime channel/query validation, redaction, failure isolation, bounded callback queues, health reporting, fake-adapter tests, and Windows 10 native lifecycle tests are implemented. A controlled new record reaching the WPF timeline without refresh and Windows 11 validation remain acceptance blockers.

Tasks:

- Add configurable channel and XPath-query models.
- Provide useful defaults that are checked for availability at runtime.
- Create independent `EventLogWatcher` subscriptions.
- Normalize provider, event ID, severity, time, channel, summary, and allowlisted properties.
- Redact messages and leave raw XML disabled by default.

Exit criteria:

- A new matching event appears without refresh.
- Missing, disabled, invalid, and inaccessible channels degrade individually and visibly.
- `EventRecord` and watcher disposal is verified.
- Restarting a watcher does not create duplicate subscriptions.

### Step 9 — Implement the process collector

**Implementation status:** Complete on 2026-08-03. Deterministic and non-elevated Windows 10 native fallback validation pass. Manual WPF timeline evidence, access-enabled WMI delivery, and Windows 11 validation remain acceptance records.

Tasks:

- Complete the process-observation spike and choose the event/fallback strategy.
- Add UI configuration for arbitrary executable names.
- Track instances by PID plus start time.
- Emit start and exit events; include exit code only when reliably available.
- Detect rapid restart loops deterministically.
- Add conservative periodic responsiveness checks only where Windows exposes a meaningful result.

Exit criteria:

- A watched process start and exit appears in the timeline.
- Rapid short-lived process instances are covered by tests and documented manual testing.
- Access denial or an unavailable exit code is represented as unknown, not as a crash.
- Restart-loop tests use a fake clock and deterministic event stream.

### Step 10 — Implement the Windows service collector

Tasks:

- Enumerate installed services for selection without requiring elevation.
- Poll or subscribe only to watched services.
- Emit observed start, stop, pause, resume, and transitional status changes.
- Detect observed stop/start cycles and label interpretations conservatively.

Exit criteria:

- A watched service status change appears in the timeline.
- Missing/deleted/inaccessible services degrade individually.
- Tests cover transition normalization, polling cancellation, and restart-cycle detection.
- The collector never changes service state.

### Step 11 — Implement incidents and the global marker

Tasks:

- Add a prominent **Mark Incident** command that captures time before requesting description text.
- Default the window to two minutes before and one minute after; make both values configurable.
- Represent the post-marker window as pending until it closes.
- Show markers in the timeline and support jumping to them.
- Add a global shortcut setting that is unassigned by default.
- Clearly show registration conflicts and unregister on shutdown.

Exit criteria:

- Clicking the button records the original click time even if description entry is delayed.
- Events before and after the marker are associated using tested boundary rules.
- Pending/complete incident state is clear.
- Shortcut registration, conflict, reconfiguration, and cleanup are tested manually.

### Step 12 — Implement JSON Lines incident export

Tasks:

- Build an immutable export snapshot for a selected incident.
- Show the exact fields, time range, counts, metadata, and privacy options before writing.
- Apply allowlist-based field selection and redaction.
- Write a schema/version header record followed by one valid JSON object per line.
- Use cancellation and atomic temporary-file replacement where appropriate.

Exit criteria:

- Exported times and event boundaries match the configured incident window.
- Every output line parses independently.
- Redaction tests cover usernames, Windows paths, machine names, IP addresses, and raw payload fields.
- Cancellation does not leave a file that looks complete.
- No export occurs without explicit confirmation.

### Step 13 — Add initial deterministic correlations

Implement a deliberately small, well-tested set first:

- Device disappears and returns within a configurable duration.
- Repeated disconnect/reconnect cycles.
- Process exit near a device removal.
- Watched application restart loop.
- Multiple events sharing a device, process, service, or provider.

Each result includes confidence, contributing event IDs, window, plain-language explanation, and non-causal possible interpretations.

Exit criteria:

- Each rule has positive, negative, boundary-time, ordering, and duplicate-event tests.
- Rules are vendor-neutral and independently registered.
- Explanations never state a guessed root cause as fact.
- Correlations can be highlighted from the timeline and included in an incident query.

Rules requiring performance samples remain deferred until the performance collector exists.

### Step 14 — Configuration, first-run behavior, and placeholders

Tasks:

- Add minimum configuration UI for collectors, processes, services, Event Log channels/queries, incident windows, retention, and privacy options.
- Validate and migrate versioned JSON configuration.
- Show which enabled features require elevation.
- Add disabled descriptors/placeholders for performance, ETW, network, Raw Input, and plugin loading.
- Document the full future profile schema and example-profile plan without hard-coding vendor behavior.

Exit criteria:

- Invalid configuration produces actionable errors and does not prevent safe startup.
- Settings survive restart.
- Disabled placeholders cannot start or imply collection.
- No administrator prompt occurs during ordinary startup/basic monitoring.

### Step 15 — Reliability, privacy, and load hardening

Tasks:

- Exercise collector restart limits and recovery after sleep/resume.
- Test large bursts, slow storage, locked database, long UI pause, and rapid filter changes.
- Audit callback paths for blocking calls.
- Audit all native and managed disposable resources.
- Measure memory, CPU, event latency, database growth, and dropped-display notifications.
- Verify internal logs and exports for sensitive-data leakage.

Exit criteria:

- Measured results and accepted thresholds are recorded in `ARCHITECTURE.md`.
- No queue or visible timeline collection grows without a documented bound.
- The app remains usable during synthetic bursts and individual collector failure.
- Shutdown completes within a documented bound and reports any unflushed events honestly.
- Privacy and resource-lifetime reviews have no unresolved release-blocking findings.

### Step 16 — Milestone validation and documentation completion

Tasks:

- Restore dependencies from a clean checkout.
- Build the complete solution.
- Run all unit and integration tests.
- Launch the packaged application on supported Windows 10 and Windows 11 test machines.
- Execute every acceptance test below and save a short evidence record with OS/app versions.
- Complete all requested documentation with exact reproducible commands.

Exit criteria:

- All first-milestone acceptance criteria pass.
- `README.md` contains reproducible restore, build, test, run, publish, and troubleshooting instructions.
- Known limitations are accurate and prominent.
- Manual USB unplug/reconnect instructions are exact and independently repeatable.

## 10. First-milestone acceptance test matrix

| Requirement | Automated evidence | Manual/integration evidence |
|---|---|---|
| Solution builds | Clean restore/build command | Packaged app launches |
| Tests pass | Full xUnit run | Test summary recorded |
| USB unplug/reconnect | Parsing, normalization, cache, lifecycle tests | Physical USB keyboard on Win10 and Win11 |
| Process start/exit | Fake observation and restart-loop tests | Start and close a selected test executable |
| Service status change | Fake service adapter state tests | Observe a safe user-selected service changed outside the app |
| Event Log real-time | Fake record mapping and invalid-channel tests | Generate/observe a safe matching event |
| Incident window/export | Fake-clock boundary and JSONL tests | Mark, wait through post-window, preview, export, inspect |
| Collector failure isolation | Faulting fake collector tests | Force one safe collector configuration error |
| No vendor dependency | Architecture/config review | Clean machine without peripheral suites |
| UI responsiveness | View-model batching and bounded-feed tests | Sustained synthetic event burst |
| Graceful shutdown | Cancellation/timeout tests | Exit during active collection and after resume |
| Privacy | Redaction and export allowlist tests | Review preview, JSONL, DB sample, and internal log |

No acceptance row may be marked complete based solely on visual observation when an automated test is feasible. Likewise, native hardware behavior may not be marked complete based solely on mocked tests.

## 11. Planned manual USB acceptance procedure

The final `README.md` must contain a refined version of this procedure:

1. Run the non-elevated x64 build on a supported/tested Windows machine.
2. Enable the Device Notification collector and clear any timeline filters.
3. Connect a physical USB keyboard directly to a known USB port.
4. Confirm an arrival event appears and inspect its instance ID, interface path, class, and VID/PID when available.
5. Type only in a separate harmless text box to confirm the keyboard functions; the monitor must show no typed content.
6. Unplug the keyboard and record the wall-clock time.
7. Confirm a removal event appears in the timeline promptly and retains cached device identity.
8. Reconnect the same keyboard to the same port.
9. Confirm a new arrival event appears and the disconnect/reconnect correlation links the appropriate events.
10. Repeat on a different port and after one sleep/resume cycle.
11. Stop and restart monitoring twice, then repeat once to check for duplicate subscriptions.
12. Export a marked incident around one cycle and inspect it for correctness and privacy.

Record OS build, application version, privilege level, device class, connection path, observed latency, duplicate count, and any unavailable metadata. Do not record keystrokes or other personal content.

## 12. Testing strategy

### Fast tests on every change

- Event normalization and serialization
- Timestamp and timezone handling
- Configuration/profile validation
- Correlation rules
- Pipeline ordering, bounding, and cancellation
- Collector supervisor failure isolation and retry
- Batching
- Retention selection logic
- Export preview and redaction
- View-model filtering and batching

### Storage integration tests

- Use a unique temporary database per test.
- Exercise real SQLite transactions, indexes, migrations, retention, locking, and recovery paths.
- Avoid timing-dependent assertions; inject clocks and batch triggers where possible.

### Windows adapter tests

- Put native/system calls behind narrow adapters.
- Test collectors with fake adapters in the normal suite.
- Categorize real Windows integration tests and skip them with an explicit reason when the required channel, service, or hardware is unavailable.
- Never let an automated test stop a service, disconnect hardware, register a conflicting shortcut, or require elevation without an explicit opt-in.

### UI tests

- Keep behavior in view models and application services where it can be tested without a window.
- Add a small Windows UI smoke suite for startup, navigation, timeline rendering, pause/resume, filters, incident marking, and shutdown.
- Use synthetic bursts to verify virtualization and batching.

## 13. Documentation deliverables

These are created in Step 0 and completed alongside the relevant feature:

- `README.md`: product status, prerequisites, privacy summary, build/run/test/publish commands, manual acceptance procedures, limitations
- `ARCHITECTURE.md`: decisions, assumptions, dependency diagram, pipeline/backpressure, storage schema, Windows integration choices, measured limits
- `PRIVACY.md`: collected/excluded data, local paths, retention, exports, redaction, elevation, offline operation
- `CONTRIBUTING.md`: workflow, style, tests, Windows integration rules, safe manual testing
- `docs/collectors.md`: collector lifecycle, permissions, configuration, emitted events, failure behavior, future collectors
- `docs/profiles.md`: versioned JSON schema, validation, migration, examples, vendor-neutral boundary
- `docs/event-schema.md`: complete normalized event contract and examples
- `docs/troubleshooting.md`: collector/database/export problems and recovery
- `AGENTS.md`: persistent constraints, exact commands, change discipline, required checks, and definition of done

Documentation changes are part of the same step as behavior changes; they are not postponed to the end.

## 14. Definition of done for an implementation step

A step is complete only when:

- Its scope and non-scope remain clear.
- Code follows the dependency and privacy boundaries.
- Relevant automated tests pass.
- The full solution still builds.
- Windows/manual validation required by the step is completed and recorded.
- No new unbounded queue, UI-thread I/O, undisposed resource, or silent data loss exists.
- Errors are observable without exposing sensitive data.
- Documentation and architectural decisions are current.
- Known limitations are stated.
- No unrelated feature was bundled into the step.

## 15. Open decisions to resolve during implementation

Step 0 resolved the platform/layout baseline, publishing modes, SQLite provider/migration approach, and local-data directory policy. The remaining decisions require implementation evidence:

1. Default database age/size retention after event-volume measurement?
2. Confirm the implemented `CM_Register_Notification` production choice with physical Windows 10/11 unplug/reconnect evidence?
3. Process observation mechanism and fallback selected by the Step 9 spike?
4. Service polling interval versus native notification complexity?
5. Timeline control choice and measurable responsiveness target?
6. Whether a first-milestone incident exported before its post-window closes must wait, export a clearly labeled partial snapshot, or offer both?
7. Exact sensitive-field allowlist and user-facing disclosure for Event Log formatted messages?

Until these decisions are recorded, implementation should use replaceable abstractions and avoid behavior that would make the decision expensive to change.

## 16. Work beyond the first milestone

After the first milestone is accepted, proceed in separate milestones:

1. Performance sampling, downsampling, retention tiers, and incident graphs.
2. Full versioned profile system and the five editable example profiles.
3. Power/session collector completion and recovery hardening.
4. CSV, human-readable report, and previewed ZIP diagnostic bundle export.
5. Network connectivity and Windows Error Reporting collectors.
6. Application-hang, audio endpoint, GPU/display, and file-system collectors.
7. ETW and deep USB tracing as clearly elevated/advanced modes.
8. Privacy-preserving Raw Input diagnostics limited to user-selected key state, never text reconstruction.
9. A documented and sandboxed third-party plugin model.

Each future collector must enter through the same normalized pipeline and satisfy the same lifecycle, privacy, backpressure, testing, and documentation requirements.
