# Persistent Development Instructions

These instructions apply to all work in this repository.

## Current state

- Step 0 is complete.
- Step 1 implementation is complete and validated on Windows 10 build 19045 x64.
- Step 1 Windows 11 startup/shutdown validation remains outstanding.
- Step 2 event models, contracts, normalization, canonical event JSON, tests, and in-application guide are complete.
- Step 3 bounded pipeline, independent sink batching, overflow metrics, collector supervision, deterministic fakes, and lifecycle tests are complete.
- Step 4 SQLite migration, background batched persistence, bounded queries, retention operations, degraded health, and session-only fallback are complete.
- Step 5 synthetic collector, bounded live feed, persistent search, virtualized WPF timeline, pause/resume presentation, filters, details, and health display are complete.
- Step 6 contains disposable Configuration Manager and window-message device-notification prototypes, SetupAPI metadata mapping, a bounded removal cache, an opt-in runner, and native lifecycle tests.
- Step 6 registration/enumeration/cleanup validation passed without elevation on Windows 10 build 19045 x64. Physical unplug/reconnect on Windows 10 and all Windows 11 validation remain acceptance blockers.
- Step 7 contains the production `CM_Register_Notification` device collector, SetupAPI enrichment, bounded callback queue and removal cache, normalized device events, live-timeline integration, and fake/native lifecycle tests.
- Step 8 contains one production `EventLogWatcher` collector per configured channel/XPath, runtime availability/query validation, bounded callback queues, redacted/allowlisted normalized records, independent degraded health, and fake/native lifecycle tests.
- Step 9 contains the production configurable process collector, a bounded session watched-name registry and WPF Configuration page, PID-plus-start-time identity, start/exit and responsiveness events, deterministic restart-loop detection, filtered optional WMI traces, and non-elevated watched-name polling fallback.
- The production host enables the real device collector, System/Application/Driver Frameworks Event Log subscriptions, and the configurable process collector, and disables synthetic generation by default. The watched-process list starts empty.
- Step 8 native System/Application registration, missing-channel, invalid-XPath, and cleanup validation passed without elevation on Windows 10 build 19045 x64. Controlled live-record delivery and all Windows 11 validation remain acceptance blockers.
- Step 9 deterministic tests and the non-elevated Windows 10 build 19045 polling-fallback start/exit/cleanup test pass. WMI trace access was denied in that non-elevated session; manual WPF timeline evidence, access-enabled WMI delivery, and Windows 11 validation remain acceptance records.
- Physical USB unplug/reconnect on Windows 10/11 remains the Step 7 acceptance blocker.
- `SystemIncidentMonitor.slnx` at the repository root is canonical and contains six source projects, four test projects, and one disposable Step 6 tool project.
- The current executable observes and persists Windows device-interface changes, configured new Event Log records, and lifecycle/responsiveness observations for executable names explicitly added under Configuration. Service collection remains unavailable.
- Do not mark Step 7 accepted until the physical hardware records required by `README.md` and `docs/device-notification-spike.md` exist.
- Follow [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md) in order unless the user explicitly changes priorities.

## Required workflow

Before changing implementation:

1. Read the relevant development-plan step.
2. Inspect the repository and preserve unrelated user changes.
3. Read `ARCHITECTURE.md` and `PRIVACY.md`.
4. State the intended scope and required validation.
5. Implement only the selected step or defect.

After changing implementation:

1. Restore dependencies when project/package files changed.
2. Build the complete solution.
3. Run all relevant tests, then the complete suite when practical.
4. Fix compilation and test failures caused by the change.
5. Review UI-thread work, queue bounds, cancellation, and resource disposal.
6. Update documentation and architectural decisions.
7. Report completed work, validation performed, and known limitations.

Do not claim a feature works unless it was built and tested at the level the claim requires.

## Standard commands

Run from the repository root:

```powershell
dotnet restore .\SystemIncidentMonitor.slnx
dotnet build .\SystemIncidentMonitor.slnx --configuration Debug --no-restore
dotnet test .\SystemIncidentMonitor.slnx --configuration Debug --no-build
dotnet run --project .\src\SystemIncidentMonitor.App\SystemIncidentMonitor.App.csproj
```

Release validation:

```powershell
dotnet restore .\SystemIncidentMonitor.slnx
dotnet build .\SystemIncidentMonitor.slnx --configuration Release --no-restore
dotnet test .\SystemIncidentMonitor.slnx --configuration Release --no-build
dotnet publish .\src\SystemIncidentMonitor.App\SystemIncidentMonitor.App.csproj --configuration Release --runtime win-x64 --self-contained true
```

Windows/hardware integration tests must be opt-in and categorized. Step 6–9 native integration tests use category `WindowsIntegration` and require `SIM_RUN_WINDOWS_INTEGRATION=1`. The Step 8 live-record and Step 9 process procedures are documented in `README.md`.

## Technology and layout

- C# on pinned .NET 10 LTS
- WPF, MVVM, and x64
- Microsoft.Extensions.Hosting/DependencyInjection/Logging/Configuration
- Microsoft.Data.Sqlite with explicit transactional migrations
- xUnit
- Root-level `.slnx`
- Projects under `src/`; tests under `tests/`
- Central package and build settings beginning in Step 1

The primary release artifact is self-contained `win-x64`. Framework-dependent builds are used for development/CI.

## Dependency constraints

- Core has no WPF, SQLite, or Windows implementation dependency.
- Application owns pipeline, supervision, health, incidents, and query orchestration.
- Infrastructure.Windows owns collectors, P/Invoke, watchers, and Windows adapters.
- Infrastructure.Persistence owns all SQL, migrations, batching, queries, and retention.
- Infrastructure.Export owns preview, redaction, and output formats.
- App owns WPF views/view models and is the DI composition root.
- Collectors never write directly to SQLite or UI collections.
- WPF never calls SQL or P/Invoke directly.

Do not create circular project references. Record any dependency-direction change in `ARCHITECTURE.md` before implementation.

## Event pipeline and reliability constraints

- Every collector publishes `DiagnosticEvent` values through the shared bounded pipeline.
- Every queue, cache, channel, correlation window, and visible collection is bounded.
- Native/OS callbacks copy minimal data and return; they do not block on enrichment, storage, or UI work.
- One collector failure cannot stop other collectors.
- Retry uses bounded attempts and capped delay.
- Duplicate starts/subscriptions are prevented.
- Cancellation and shutdown have finite timeouts.
- Overflow/loss is measurable and visible; never silently discard diagnostic events.
- UI pause stops presentation only, not collection/persistence.
- Internal logs are separate from monitored diagnostic events.
- SQLite work runs away from the WPF thread through the persistence boundary.
- Preserve unavailable or damaged databases; never silently delete, overwrite, or auto-repair them.
- Keep SQLite queries bounded and parameterized, migrations explicit, retries finite, and event IDs idempotent.

## Windows integration constraints

- Basic monitoring must work without administrator privileges.
- Elevation-dependent sources are optional and labeled.
- Wrap Windows operations behind narrow, fakeable adapters.
- Make ownership/disposal explicit for native handles, notification registrations, `EventRecord`, watchers, process/service handles, timers, and cancellation sources.
- Preserve device identity for removal through a cache populated while present.
- Identify process instances by PID plus start time.
- Treat missing permissions/metadata as degraded or unknown.
- Never change Windows service state.
- Real hardware behavior requires real-machine evidence; mocks alone are insufficient.

## Privacy constraints

Never collect:

- Normal keyboard text or reconstructed words
- Passwords
- Clipboard contents
- Screenshots
- Document/file contents
- Browser history
- Unrelated personal activity

Additionally:

- No telemetry, remote calls, or automatic upload.
- Raw Event Log XML is disabled by default.
- Use allowlists and size limits for structured raw payload.
- Apply redaction at normalization and export.
- Require explicit export action and inclusion preview.
- Exclude IP addresses and sensitive identity data by default.
- Keep sensitive payloads out of internal logs.

`PRIVACY.md` is a release constraint, not optional guidance.

## Coding and testing guidance

- Enable nullable reference types and analyzers in Step 1.
- Prefer immutable models and explicit cancellation.
- Avoid synchronous-over-async calls.
- Do not use arbitrary sleeps in deterministic tests; inject clocks/triggers.
- Use fake collectors/adapters for failure, burst, retry, and cancellation tests.
- Use unique temporary SQLite databases in integration tests.
- Keep unsafe/P/Invoke code minimal and reviewed.
- Add positive, negative, boundary, duplicate, and cancellation tests where applicable.
- An unavailable Windows prerequisite must produce an explicit skipped integration test, not a false pass.

## Documentation rules

- Update docs with behavior; do not defer them to milestone end.
- Do not describe placeholders as available features.
- Vendor examples belong only in editable profiles or documentation.
- Record OS build, app version, privilege level, and hardware/source when reporting manual evidence.
- Keep `README.md` commands reproducible from a clean checkout.
- Add architectural choices, measurements, and deviations to `ARCHITECTURE.md`.

## Definition of done

A task is done only when:

- Requested scope is implemented and unrelated scope is untouched.
- The complete solution builds.
- Relevant automated tests pass.
- Required Windows/manual tests are completed and recorded.
- No new UI-thread blocking, unbounded growth, unmanaged-resource leak, duplicate subscription, or silent loss is present.
- Errors and degraded states are visible without leaking sensitive data.
- Documentation and known limitations are current.
- Claims are limited to verified behavior.
