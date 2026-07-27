# System Incident Monitor

System Incident Monitor is a planned vendor-neutral Windows desktop diagnostic application for capturing, normalizing, storing, and correlating system events in real time.

The application is intended to help troubleshoot intermittent failures involving USB and Plug and Play devices, applications, Windows services, Event Log entries, power transitions, and—after the first milestone—performance, network, audio, display, and other system signals.

## Project status

**Development Plan Step 7 is implemented; controlled physical USB unplug/reconnect acceptance on Windows 10 and Windows 11 remains pending.**

The repository now contains the pinned multi-project solution, a WPF/MVVM application shell, generic-host/DI composition, bounded asynchronous internal file logging, the tested version 1 event contract, bounded pipeline/collector supervision, local event storage, a searchable live timeline, and the production Windows device-notification collector. The shell also includes an extensible **How it works** guide written for non-technical users.

The default application listens for Windows device-interface arrivals and removals through `CM_Register_Notification`, enriches them through SetupAPI when possible, and sends normalized events through the supervisor, bounded pipeline, SQLite writer, filtered query service, and virtualized WPF timeline. The timeline supports pause/resume presentation, search, category/severity filters, newest/oldest sorting, expandable normalized details, collector health, storage state, and visible display-loss accounting.

The shell was launched and closed successfully on Windows 10 build 19045 x64. Windows 11 startup/shutdown validation remains outstanding, so Step 1 is not marked fully accepted across both target operating systems.

The normal application enables only the production device collector; synthetic generation is disabled. Application, service, Event Log, input, and network monitoring are not active yet.

The separate Step 6 comparison tool remains available for development evidence. It does not feed the application timeline or database. See [the device-notification spike guide](docs/device-notification-spike.md).

See [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md) for the ordered implementation steps. Work should proceed one step at a time and satisfy each step's exit criteria before moving forward.

## First milestone

The first functional milestone is limited to:

- WPF application shell using MVVM
- Shared bounded event pipeline
- SQLite persistence and session-only mode
- Device arrival/removal collector using native Windows notifications
- Real-time Windows Event Log collector
- Configurable process and Windows service collectors
- Manual incident marker and optional global shortcut
- Searchable and filterable live timeline
- JSON Lines incident export with preview and redaction
- Basic deterministic correlation rules
- Automated tests and documentation

Performance, ETW, network, Raw Input, and plugin loading will appear only as disabled placeholders in this milestone.

## Technology baseline

- C# and .NET 10 LTS
- WPF on Windows
- MVVM
- Microsoft.Extensions.Hosting, DependencyInjection, Configuration, and Logging
- Microsoft.Data.Sqlite with explicit transactional schema migrations
- JSON Lines and, in later milestones, CSV and diagnostic bundle exports
- xUnit
- x64

The primary release artifact is planned as a self-contained `win-x64` build. Framework-dependent builds will remain available for development and CI.

## Windows compatibility

The planned minimum target is Windows 10 version 1809/build 17763 x64 and Windows 11 x64. Windows 10 consumer editions may be outside Microsoft's operating-system and modern-.NET support windows even when an application can run on them.

Compatibility remains a **target**, not a verified claim, until the application is built and manually tested. Release documentation will identify the exact Windows editions and builds that were tested.

## Repository layout

The canonical solution is the root-level `SystemIncidentMonitor.slnx`:

```text
src/
  SystemIncidentMonitor.Core/
  SystemIncidentMonitor.Application/
  SystemIncidentMonitor.Infrastructure.Windows/
  SystemIncidentMonitor.Infrastructure.Persistence/
  SystemIncidentMonitor.Infrastructure.Export/
  SystemIncidentMonitor.App/

tests/
  SystemIncidentMonitor.Core.Tests/
  SystemIncidentMonitor.Application.Tests/
  SystemIncidentMonitor.Infrastructure.Tests/
  SystemIncidentMonitor.App.Tests/

tools/
  SystemIncidentMonitor.DeviceNotificationSpike/
```

## Build, run, and test

### Quick launcher

On Windows, double-click `Run-App.cmd` in the repository root. It restores
dependencies, builds the Debug configuration, and starts the application.

You can also launch it from PowerShell:

```powershell
.\Run-App.ps1
```

Useful options:

```powershell
# Build without starting the application
.\Run-App.ps1 -BuildOnly

# Use the Release configuration
.\Run-App.ps1 -Configuration Release

# Skip restore when dependencies are already available
.\Run-App.ps1 -SkipRestore
```

The launcher stops immediately if restore or build fails and displays the
failing command. `Run-App.cmd` keeps its window open when an error occurs so
the message can be read.

### Individual commands

Run the standard commands from the repository root:

```powershell
dotnet restore .\SystemIncidentMonitor.slnx
dotnet build .\SystemIncidentMonitor.slnx --configuration Debug --no-restore
dotnet test .\SystemIncidentMonitor.slnx --configuration Debug --no-build
dotnet run --project .\src\SystemIncidentMonitor.App\SystemIncidentMonitor.App.csproj
```

Run the optional Step 6 research tool separately:

```powershell
dotnet run --project .\tools\SystemIncidentMonitor.DeviceNotificationSpike -- --approach both --duration 120 --classes usb,hid,keyboard,mouse
```

The planned release validation commands are:

```powershell
dotnet restore .\SystemIncidentMonitor.slnx
dotnet build .\SystemIncidentMonitor.slnx --configuration Release --no-restore
dotnet test .\SystemIncidentMonitor.slnx --configuration Release --no-build
dotnet publish .\src\SystemIncidentMonitor.App\SystemIncidentMonitor.App.csproj --configuration Release --runtime win-x64 --self-contained true
```

Internal application logs are written to:

```text
%LOCALAPPDATA%\SystemIncidentMonitor\logs\
```

The logger is bounded and asynchronous; it does not contain monitored system events.

The local event database is written to:

```text
%LOCALAPPDATA%\SystemIncidentMonitor\data\events.db
```

This location is outside the repository and normally outside synchronized folders. Starting in session-only mode is supported by the storage composition API; a user-facing setting will be added with configuration work.

In the application, choose **How it works** in the left navigation to read the plain-language guide. Sections identify whether a concept is available now or planned for a later step. This guide is an incremental documentation surface and will be extended as features become operational.

## Manually test USB unplug/reconnect

This is the controlled acceptance check for the Step 7 collector:

1. Start the x64 application normally, without **Run as administrator**.
2. Confirm the header says **Device monitoring active**.
3. Open **Live timeline**, clear the search box, select the **Device** category, and leave Information and Notice severities enabled.
4. Connect a physical USB keyboard directly to a known working USB port.
5. Confirm one or more `device-arrival` rows appear without refreshing. Composite devices can legitimately expose several interfaces.
6. Select a row and inspect the interface class/path, metadata status, device instance, friendly name, VID/PID, serial, and parent values that Windows supplied. Missing values are valid.
7. Unplug the keyboard and note the time. Confirm one or more `device-removal` rows appear promptly and that previously known identity reports `metadataStatus` as `cached`.
8. Reconnect the keyboard and confirm new arrival rows appear.
9. Stop and restart the application twice, then repeat one cycle. Record any duplicate set beyond the device's consistent composite-interface pattern.
10. Repeat once after sleep/resume and once on the other target operating system.

Record Windows edition/build, app version, x64/non-elevated state, device class, direct/hub connection, approximate latency, interface count per physical action, metadata availability, and duplicate behavior. The monitor must never display or store the text typed on the keyboard.

## Privacy summary

System Incident Monitor is a local diagnostic utility, not employee-monitoring software.

It must never record normal keyboard text, passwords, clipboard content, screenshots, browser history, document contents, or file contents. It does not send telemetry or diagnostic data over the network. Export requires explicit confirmation and a preview of included data.

See [PRIVACY.md](PRIVACY.md) for the complete boundary.

## Documentation

- [Development plan](DEVELOPMENT_PLAN.md)
- [Architecture and decisions](ARCHITECTURE.md)
- [Privacy policy](PRIVACY.md)
- [Contributing](CONTRIBUTING.md)
- [Collector design](docs/collectors.md)
- [Device notification spike](docs/device-notification-spike.md)
- [Profile design](docs/profiles.md)
- [Event schema](docs/event-schema.md)
- [Troubleshooting](docs/troubleshooting.md)

## Current limitations

- The only active application collector is the Windows device-notification collector. Event Log, process, service, power, performance, and network collection are not active yet.
- Production registration, present-interface mapping, bounded caching, normalization, missing-metadata handling, duplicate-start rejection, and cleanup have automated or opt-in native coverage. Physical keyboard unplug/reconnect and all Windows 11 checks remain pending.
- The live timeline is functional for normalized device data; incident markers, export, correlation, configuration, and user-facing storage settings do not exist yet.
- Retention can be invoked by the storage contract, but automatic scheduling and user-selected age/size limits are not connected yet. Dedicated storage-health and damaged-database recovery screens are also future work.
- No broad compatibility, resource-use, or hardware-detection claim has been proven beyond the recorded Windows 10 shell, Step 6 registration/enumeration checks, and Step 7 native lifecycle tests.
- Startup/shutdown has been validated on Windows 10 build 19045 x64, not Windows 11.
- The initial ingress capacity is 4,096 events. Persistence holds at most 8,192 queued events; the recoverable live sink holds 2,048, the live feed retains 2,000, and the visible WPF collection retains 1,000. Final performance targets remain subject to later load measurement.
