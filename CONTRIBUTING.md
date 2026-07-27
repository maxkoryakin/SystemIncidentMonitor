# Contributing to System Incident Monitor

System Incident Monitor is being built incrementally. Contributions should complete one bounded development-plan step or one clearly scoped defect at a time.

## Before making changes

1. Read [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md).
2. Read [ARCHITECTURE.md](ARCHITECTURE.md), [PRIVACY.md](PRIVACY.md), and [AGENTS.md](AGENTS.md).
3. Inspect the repository and current working tree.
4. Identify the exact step, acceptance criterion, or defect being addressed.
5. Identify required automated and Windows/manual validation before implementation.

Do not bundle unrelated refactoring or future milestone work into the change.

## Standard commands

Run from the repository root:

```powershell
dotnet restore .\SystemIncidentMonitor.slnx
dotnet build .\SystemIncidentMonitor.slnx --configuration Debug --no-restore
dotnet test .\SystemIncidentMonitor.slnx --configuration Debug --no-build
```

Before milestone release:

```powershell
dotnet restore .\SystemIncidentMonitor.slnx
dotnet build .\SystemIncidentMonitor.slnx --configuration Release --no-restore
dotnet test .\SystemIncidentMonitor.slnx --configuration Release --no-build
```

## Architecture rules

- Keep Core independent of WPF, SQLite, and Windows implementation details.
- Keep SQL inside Infrastructure.Persistence.
- Keep P/Invoke and system-specific adapters inside Infrastructure.Windows.
- Keep WPF controls and dispatcher use inside the App project.
- Collectors publish normalized events; they do not write to the database or UI.
- Use DI and interfaces at component boundaries.
- Keep vendor-specific names and rules in editable profiles or documentation only.
- Use bounded channels, queues, caches, and visible collections.
- Keep internal application logs separate from diagnostic events.

An exception requires an architectural decision recorded in `ARCHITECTURE.md`.

## Windows integration rules

- Put native and system calls behind narrow adapters.
- Make ownership and disposal of every native handle explicit.
- Never block an OS callback, WPF message hook, or UI dispatcher with enrichment or I/O.
- Dispose `EventRecord`, `EventLogWatcher`, service/process handles, registrations, timers, and cancellation sources.
- Prevent duplicate registrations during restart and resume.
- Treat access denial and unavailable metadata as degraded/unknown states, not as application-fatal errors.
- Never infer a crash, hardware failure, or root cause without reliable evidence.

Mocks cannot replace required physical-device or real Windows acceptance checks.

## Privacy and security rules

- Do not collect typed text, passwords, clipboard data, screenshots, document/file contents, browser history, or unrelated personal data.
- Raw Event Log XML is disabled by default.
- Use allowlists and structured data at persistence/export boundaries.
- Keep sensitive values out of exception messages and internal logs.
- Do not add telemetry, update checks, remote calls, or automatic uploads.
- Require explicit confirmation and preview before export.
- Basic startup must not request elevation.

Review [PRIVACY.md](PRIVACY.md) for every collector, storage, logging, or export change.

## Testing expectations

Every behavior change should include the lowest practical test:

- Pure unit tests for normalization, parsing, correlation, validation, and redaction
- Fake adapters/collectors for orchestration and failure paths
- Temporary real SQLite databases for persistence behavior
- View-model tests for UI logic
- Categorized Windows integration tests for safe OS observations
- Documented manual checks for hardware, sleep/resume, shortcuts, and UI responsiveness

Tests should use injected clocks and deterministic triggers rather than arbitrary sleeps. An integration test that cannot run must report an explicit skip reason.

Automated tests must never stop a service, kill an unrelated process, disconnect hardware, require elevation, or write outside their temporary directory without an explicit opt-in.

## Documentation

Update documentation in the same change as behavior:

- Event fields: `docs/event-schema.md`
- Collector behavior/permissions: `docs/collectors.md`
- Profile configuration: `docs/profiles.md`
- Architectural decisions/measurements: `ARCHITECTURE.md`
- Privacy effects: `PRIVACY.md`
- User commands or limitations: `README.md` and `docs/troubleshooting.md`

Do not describe planned behavior as implemented.

## Definition of done

A contribution is complete when:

- Scope and non-scope are clear.
- Required code and documentation are complete.
- Restore/build/tests pass for the affected solution.
- Required Windows/manual validation is recorded.
- No new unbounded growth, UI-thread blocking, undisposed resource, or silent data loss is introduced.
- Error states are observable and privacy-safe.
- Compatibility and feature claims match actual evidence.
- Known limitations are listed.
