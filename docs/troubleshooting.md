# Troubleshooting

> Status: Step 9 production device/Event Log/process collectors and live-timeline guidance
>
> Last updated: 2026-08-03

## Build or test the current shell

The root solution now contains six source projects, four test projects, and one disposable Step 6 tool project. Run:

```powershell
dotnet restore .\SystemIncidentMonitor.slnx
dotnet build .\SystemIncidentMonitor.slnx --configuration Debug --no-restore
dotnet test .\SystemIncidentMonitor.slnx --configuration Debug --no-build
```

Run the current application with:

```powershell
dotnet run --project .\src\SystemIncidentMonitor.App\SystemIncidentMonitor.App.csproj
```

The window should show `System monitoring active`. Choose **Live timeline** to see real Windows device-interface changes, configured Event Log records, and events for executable names added under **Configuration**. Service observation is not active yet.

## Step 9 process-monitoring checklist

1. Start the application without elevation.
2. Open **Configuration**, add `notepad.exe`, and confirm the status message says it is being watched.
3. Open **Live timeline**, enable the Process category, start and close Notepad, and confirm `process-started` plus `process-exited` appear.
4. Inspect `process.instance` and confirm it contains PID plus UTC start time. Confirm the raw payload has no path, command line, owner, window title, or document text.
5. If `windows-processes` is degraded with `process-trace-unavailable`, confirm the description says watched-name polling remains active. An unknown exit code and missed sub-second processes are expected limitations of this non-elevated fallback, not crash evidence.
6. Start/close the watched executable three times within 30 seconds and confirm one transparent `process-restart-loop` warning.
7. Remove the executable under Configuration and confirm later runs do not create new events.
8. Restart and confirm the Step 9 list is empty because it is session-only.

Run the source's opt-in Windows test with:

```powershell
$env:SIM_RUN_WINDOWS_INTEGRATION = "1"
dotnet test .\tests\SystemIncidentMonitor.Infrastructure.Tests --configuration Debug --no-build --filter FullyQualifiedName~WindowsProcessObservationSourceWindowsTests
Remove-Item Env:\SIM_RUN_WINDOWS_INTEGRATION
```

## Step 8 manual UI smoke checklist

1. Start the application without elevation and confirm the status says `System monitoring active`.
2. Open **Live timeline** and confirm separate collector-health entries exist for device notifications, System, Application, and Driver Frameworks User-Mode.
3. A disabled Driver Frameworks channel may show `Degraded`; confirm System, Application, device monitoring, storage, and the timeline remain usable.
4. Use the controlled Application-log trigger in `README.md` and confirm the new row appears without **Refresh**.
5. Select the row and verify channel, provider, Windows event ID, severity, UTC/local time, safe description, correlation properties, and `rawXmlIncluded: false`.
6. Search by provider and event ID, then reset the filter.
7. Restart twice and repeat one trigger per run; confirm no duplicate watcher delivery.
8. Close the window and confirm the process exits normally.

Run native registration/failure/cleanup tests with:

```powershell
$env:SIM_RUN_WINDOWS_INTEGRATION = "1"
dotnet test .\tests\SystemIncidentMonitor.Infrastructure.Tests --configuration Debug --no-build --filter FullyQualifiedName~WindowsEventLogCollectorWindowsTests
Remove-Item Env:\SIM_RUN_WINDOWS_INTEGRATION
```

## Step 7 manual UI smoke checklist

1. Start the application and confirm the title is `System Incident Monitor`.
2. Confirm the status says `Device monitoring active`.
3. Open **Live timeline**, connect or disconnect a safe test device, and confirm rows appear without manually refreshing.
4. Select a row and confirm normalized details and the allowlisted structured payload expand beneath it.
5. Enter part of the device summary, choose **Search**, and confirm only matching rows remain.
6. Reset filters, disable all categories except **Device**, and confirm only device rows remain.
7. Switch between **Newest first** and **Oldest first** and confirm timestamp order changes.
8. Choose **Pause display**, note the row count, make a safe device change, and confirm the visible row count stays fixed while collector activity/storage continue.
9. Choose **Resume display** and confirm recent persisted history returns.
10. Confirm collector status, last event, error/drop counts, storage mode, and display-loss count are visible below the grid.
11. Close the main window and confirm the process exits normally.

During a sustained automated burst, tests enforce a 2,000-event live-feed cap and a 1,000-event visible-collection cap. A non-zero display-loss counter means live presentation updates were displaced; search or refresh may still recover persisted history.

### Timeline fields appear white or their text is missing

Step 6 defines dark templates for text fields, buttons, selectors, grid headers/cells, and scrollbars. If the old white Windows control chrome remains:

1. Close every running `SystemIncidentMonitor.exe` process.
2. Rebuild the application rather than starting an older `bin` output.
3. Start through `Run-App.cmd` or `Run-App.ps1`.
4. Confirm the search field, sort selector, buttons, column headers, and scrollbar use dark backgrounds with readable light text.

The dark-field correction was visually smoke-tested on Windows 10 build 19045 x64.

## Step 6 device-notification spike

The spike is a separate console tool and does not populate the WPF timeline:

```powershell
dotnet run --project .\tools\SystemIncidentMonitor.DeviceNotificationSpike -- --approach both --duration 120 --classes usb,hid,keyboard,mouse
```

Use `--summary-only` to avoid printing interface paths and hardware identifiers. Use `--approach cm` and `--approach window` to compare the two APIs independently.

Run the native lifecycle and present-interface mapping tests explicitly:

```powershell
$env:SIM_RUN_WINDOWS_INTEGRATION = "1"
dotnet test .\tests\SystemIncidentMonitor.Infrastructure.Tests --filter Category=WindowsIntegration
Remove-Item Env:\SIM_RUN_WINDOWS_INTEGRATION
```

See [device-notification-spike.md](device-notification-spike.md) for the exact physical USB keyboard procedure, recorded Windows 10 evidence, expected composite-device duplication, privacy notes, and outstanding Windows 11 gate.

## Wrong or nested solution selected

The canonical solution is:

```text
<repository root>\SystemIncidentMonitor.slnx
```

The earlier nested empty `.sln` and `.slnx` placeholders were retired. If an IDE recreates or shows the old nested solution, close it and open the root-level `.slnx`. The retired `SystemIncidentMonitor/` directory and its `.vs` state are ignored and are not part of the build.

## Internal shell log

Step 1 logs sanitized application lifecycle records to:

```text
%LOCALAPPDATA%\SystemIncidentMonitor\logs\
```

The logger retains at most 10 files of up to 5 MiB each. These files contain application-internal records, not monitored diagnostic events.

## SDK is unavailable

The project baseline is .NET 10 LTS. Check:

```powershell
dotnet --info
dotnet --list-sdks
```

Beginning in Step 1, `global.json` will pin the required feature band. Install the documented SDK rather than changing the target ad hoc.

## Runtime troubleshooting

### Collector is degraded or failed

The UI should show:

- Collector/status
- Sanitized error
- Whether access/elevation is involved
- Retry count and next action
- Last successful observation

The user should be able to retry a failed collector without restarting unrelated collectors. Internal logs must not expose raw payloads.

### Event Log channel is missing or inaccessible

- Inspect the affected `windows-event-log.<subscription-id>` health row. Reason codes distinguish `channel-missing`, `channel-disabled`, `channel-access-denied`, `query-invalid`, and retryable watcher failures.
- Confirm the channel exists and is enabled in **Event Viewer > Applications and Services Logs** or with `wevtutil gli "<channel>"`.
- Confirm the configured channel spelling and XPath. The default `*` query matches all new records in that channel.
- Do not elevate the whole application automatically. If a particular channel requires access, disable it or choose a non-sensitive accessible source.
- Correct or disable only the affected subscription. Other collectors and Event Log subscriptions continue independently.

### Event Log row has no formatted message

Some providers do not have readable message resources in the current Windows installation. The collector preserves provider, event ID, channel, time, level, and other safe metadata and reports the formatted-description status as unavailable. It does not fall back to raw XML.

### Event Log records are missing

1. Confirm the specific channel collector is `Running`, not disabled or degraded.
2. Clear search and enable the EventLog category plus the record's expected severity.
3. Confirm the display is not paused. Collection and storage continue while paused, but the visible rows remain fixed until resume.
4. Remember that watchers subscribe to new records only; they do not replay existing Event Viewer history at startup.
5. Verify the XPath independently and use the controlled Application-log trigger documented in `README.md`.
6. Inspect `event-log-record-loss` and collector drop counters. A full callback queue is reported rather than silently ignored.

### Device unplug/reconnect does not appear

1. Confirm the collector is `Running`.
2. Clear category/severity/search filters.
3. Confirm monitoring is active rather than only the visual timeline being paused.
4. Try a direct physical USB port and a known working device.
5. Inspect collector health for registration or enrichment failures.
6. Restart only the collector and check for recovery.
7. Record Windows build, privilege level, device class, and connection path.

Do not infer that a missing event proves a hardware or driver failure.

### Device appears more than once

Composite USB devices expose multiple interfaces, such as HID keyboard, consumer control, audio, or vendor-defined interfaces. Multiple interface events can be valid. The timeline/correlation UI should identify grouping evidence without deleting the underlying observations.

### Watched process event is missing

- Confirm the executable appears under **Configuration** and enter only its filename, without a path or localized window title.
- Clear search and enable the Process category plus Information/Warning severities.
- Inspect the `windows-processes` health row. `process-trace-unavailable` means WMI was inaccessible and one-second watched-name polling is active.
- Very short-lived processes can start and stop between fallback polls. This limitation should be disclosed, never silently described as complete coverage.
- Access restrictions can make start time, exit code, or responsiveness unavailable.
- An unknown exit code must not be interpreted as a crash.

### Watched service event is missing

- Confirm the service name rather than display name.
- Confirm the service still exists and is selected.
- Some transient status changes may be shorter than a polling interval.
- The monitor observes only; it does not start, stop, or reconfigure services.

### Timeline is paused or behind

Pausing visual updates must not stop collection or persistence. On resume, the UI should query the missing time range rather than retaining an unbounded paused-event list.

If a display feed overflows, the application should show display lag/drop counters while persisted events remain queryable.

### Database is locked

The Step 4 behavior is:

- Retry for a finite period.
- Record a sanitized degraded persistence state.
- Continue in bounded session-only memory when retries are exhausted.
- Never block collectors or the UI indefinitely.

Do not place the runtime database in this OneDrive-hosted repository.

### Database appears damaged

The application does not silently delete, overwrite, or automatically repair it. Step 4 preserves the suspect file and continues with bounded session-only memory for the current run. A later recovery interface will let the user decide whether to preserve/rename it and create a clean database.

The live database path is:

```text
%LOCALAPPDATA%\SystemIncidentMonitor\data\events.db
```

Session-only history disappears when the application closes. The storage-health user interface and recovery controls are not connected yet.

### Export is incomplete

The final exporter will write through a temporary file and mark completion only after success. A canceled/failed temporary file must not look like a complete diagnostic report.

An incident may remain pending until its configured post-marker window closes. Export UI must clearly offer waiting or a labeled partial snapshot according to the final decision.

### Application requests administrator privileges

Ordinary startup must not prompt for elevation. If it does, treat that as a defect. Individual unavailable channels or future advanced tracing modes should be labeled and disabled/degraded instead.

## Information to record for a useful issue

Use synthetic/non-sensitive data where possible. Record:

- Application version/commit
- Windows edition, version, and build
- x64 architecture
- Whether the application was elevated
- Enabled collector IDs
- Sanitized collector health/error
- Reproduction steps and approximate UTC time
- Expected versus observed behavior
- Hardware class/connection path when relevant, without serial numbers unless explicitly needed

Do not attach:

- Real databases or raw Event Log XML
- Usernames or user-profile paths
- IP addresses
- Typed text, screenshots containing personal information, or document contents
- Unreviewed diagnostic bundles
