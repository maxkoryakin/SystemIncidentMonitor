# Device notification technical spike

> Status: comparison implementation complete; Configuration Manager converted to the Step 7 production collector; physical unplug/reconnect validation pending on Windows 10 and Windows 11
>
> Last updated: 2026-07-27

This is the disposable Step 6 comparison tool. It remains separate from the WPF runtime and does not publish its comparison observations to the application pipeline, timeline, or SQLite database. Step 7 has since converted the selected Configuration Manager source into the production collector.

## Approaches compared

### Configuration Manager callback

`CM_Register_Notification` registers a callback for each selected device-interface class. It is available on Windows 8 and later and does not require a window handle. The callback copies the timestamp, action, interface class, and symbolic link into a bounded queue and immediately returns.

This is the **implemented production choice** because the supported Windows baseline is Windows 10/11 and it avoids owning a hidden window and message-pump thread. Hardware acceptance remains gated on physical unplug/reconnect evidence on both target operating systems.

### Window device notification

`RegisterDeviceNotification` registers a private hidden top-level window for `WM_DEVICECHANGE` messages. The prototype owns the window class, window, thread, message pump, notification registrations, and deterministic teardown.

This remains the comparison/fallback approach. It works on older Windows releases, but the additional window/thread lifetime and message parsing are unnecessary for this product's Windows 10/11 baseline.

Microsoft documents that native notification callbacks must return quickly and that every registration must be explicitly released. It also warns that `CM_Unregister_Notification` must not be called from inside its callback:

- [RegisterDeviceNotification](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerdevicenotificationw)
- [CM_Register_Notification](https://learn.microsoft.com/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_register_notification)
- [CM_Unregister_Notification](https://learn.microsoft.com/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_unregister_notification)

## Metadata and removal cache

After registrations are active, SetupAPI enumerates present interfaces. This ordering closes the gap where a device could arrive between enumeration and registration. Interface paths are opened through SetupAPI and mapped to:

- Device instance ID
- Friendly name or device description
- Manufacturer
- Device setup class
- Parent device instance ID
- VID and PID when represented by the identifiers
- Serial number only when a non-composite identifier can be identified safely

The cache is case-insensitive and capped at 4,096 interface paths. Arrival/present observations populate it. Removal observations prefer the cached metadata because the live devnode can disappear before enrichment runs. The complete cache is cleared when the spike session stops.

The raw callback queue is capped at 1,024 entries. A callback uses only non-blocking `TryWrite`; rejected observations are counted.

## Interface classes

The runner can monitor:

- `usb`
- `hid`
- `keyboard`
- `mouse`
- `audio-render`
- `audio-capture`
- `bluetooth-radio`

One physical composite USB device can expose several interfaces. A keyboard may generate USB, HID keyboard, HID consumer-control, mouse, audio, or vendor-defined observations. The spike intentionally preserves these interface-level facts. It does not silently collapse them into one guessed physical event.

Running both comparison approaches produces one observation from each approach for the same Windows interface notification. That duplication is intentional in the research tool and does not exist in the production collector, which registers only the Configuration Manager source.

## Commands

Run both approaches for two minutes:

```powershell
dotnet run --project .\tools\SystemIncidentMonitor.DeviceNotificationSpike -- --approach both --duration 120 --classes usb,hid,keyboard,mouse
```

Run each approach independently:

```powershell
dotnet run --project .\tools\SystemIncidentMonitor.DeviceNotificationSpike -- --approach cm --duration 120 --classes usb,hid,keyboard
dotnet run --project .\tools\SystemIncidentMonitor.DeviceNotificationSpike -- --approach window --duration 120 --classes usb,hid,keyboard
```

Exercise registration cleanup without printing identifiers:

```powershell
dotnet run --project .\tools\SystemIncidentMonitor.DeviceNotificationSpike -- --approach both --duration 1 --cycles 10 --summary-only
```

Run the opt-in native integration tests:

```powershell
$env:SIM_RUN_WINDOWS_INTEGRATION = "1"
dotnet test .\tests\SystemIncidentMonitor.Infrastructure.Tests --filter Category=WindowsIntegration
Remove-Item Env:\SIM_RUN_WINDOWS_INTEGRATION
```

The runner does not request elevation. Its first JSON record states whether the current process is elevated.

## Physical keyboard procedure

Perform this procedure once on Windows 10 x64 and once on Windows 11 x64:

1. Open a normal, non-administrator PowerShell window.
2. Record Windows edition, version, build, x64 architecture, app commit/version, keyboard connection path, and selected approach.
3. Start the `cm` command above.
4. Unplug one physical USB keyboard, wait five seconds, reconnect it, and wait ten seconds.
5. Confirm timestamped `removal` and `arrival` observations appear without opening Event Viewer.
6. Confirm at least one observation maps to the expected device instance and that removal reports `metadataFromCache: true`.
7. Record every interface class and count produced for that one physical cycle; duplicates from composite interfaces are expected.
8. Repeat with the `window` approach.
9. Run ten summary-only cycles and confirm `activeRegistrations` and `cachedInterfaces` are both zero after every stop.
10. Press ordinary keyboard keys and confirm no key text or key-state observations are produced.

Do not claim Step 6 accepted until both operating-system records exist.

## Evidence recorded on 2026-07-27

Machine: Windows 10 build 19045 x64, .NET 10.0.10, non-elevated process.

- Both native approaches registered successfully.
- All seven configured classes created 14 active registrations in the comparison run.
- Present-interface mapping produced 53 cached interfaces: USB 8, HID 32, audio render 10, audio capture 2, and Bluetooth radio 1.
- Keyboard and mouse interface-class enumeration returned zero on this machine; keyboard functions were represented through HID interfaces.
- The callback queue rejected zero observations and both prototypes reported zero callback failures.
- Ten full all-class comparison cycles, plus three lifecycle-test cycles per prototype, released all registrations.
- The session cache contained zero entries after every stop.
- Physical unplug/reconnect was **not** performed during this automated run.
- Windows 11 validation is **not** yet recorded.

These counts describe one machine only and are not product defaults or compatibility guarantees.

## Privacy

Normal output can include interface paths, device instance IDs, parent IDs, and hardware serial identifiers when Windows exposes them. Run `--summary-only` when identifiers are unnecessary. The tool writes only to its console, performs no export or network operation, and never captures keys or typed text. Review output before sharing it.
