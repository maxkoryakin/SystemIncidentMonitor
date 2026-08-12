using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.App.ViewModels.Pages;

public sealed class DocumentationPageViewModel
{
    public DocumentationPageViewModel()
    {
        Title = "How System Incident Monitor works";
        Introduction =
            "This guide explains the application in everyday language. " +
            "It will grow as each monitoring feature becomes available.";
        CurrentBuildNotice =
            "Available today: the desktop shell, private internal logging, " +
            "the common event vocabulary, the bounded collector/pipeline foundation, " +
            "private local event storage, a searchable live timeline, and real-time " +
            "Windows device, configured Event Log, and explicitly selected application " +
            "monitoring. Service, incident, and other features are still planned and clearly marked as unavailable.";
        Sections = new ReadOnlyCollection<DocumentationSectionViewModel>(
        [
            new(
                "The basic idea",
                "Concept",
                "The application is designed to build a time-ordered story of what Windows was doing around a problem.",
                [
                    "Small listeners called collectors will watch selected parts of Windows, such as devices, applications, services, and Event Log channels.",
                    "Every observation is translated into the same event format, making different kinds of activity easier to compare.",
                    "The timeline will let you review what happened before, during, and after an interruption.",
                ]),
            new(
                "What an event means",
                "Available foundation",
                "An event is one timestamped observation, not a diagnosis or proof of what caused a problem.",
                [
                    "Each event has a time, source, category, severity, short summary, and optional technical details.",
                    "Times are kept in UTC for reliable ordering and also shown in local time for readability.",
                    "Device, process, service, and Windows Event IDs are included only when they apply and Windows makes them available.",
                ]),
            new(
                "Collecting information",
                "Available",
                "A collector is a small listener responsible for one kind of Windows activity. Production collectors now watch device connections, selected Windows Event Log channels, and application names you explicitly add.",
                [
                    "The device collector listens to Windows directly for device-interface arrivals and removals; it does not wait for Event Viewer.",
                    "Each configured Event Log channel has its own live subscription, health state, bounded callback buffer, and supervised lifecycle.",
                    "The process collector remains idle until you add an executable name under Configuration; it does not scan unrelated application activity into the timeline.",
                    "Normal monitoring does not require administrator privileges. If a later feature needs elevation, the application will identify it separately.",
                    "A failing collector is isolated, receives only a limited number of retries, and exposes a clear health state.",
                    "Collectors publish events to a shared bounded pipeline; they do not write directly to the screen or database.",
                    "Every queue has a fixed capacity. Any rejected or deliberately displaced display event is counted instead of being silently lost.",
                ]),
            new(
                "Saving a private event history",
                "Available foundation",
                "When collectors are added, their normalized events can be saved in a local database so a short interruption on screen does not erase the troubleshooting record.",
                [
                    "Database writes are grouped and performed on a background worker, keeping collectors and the application window away from database work.",
                    "The database is stored only on this computer under your local application-data folder. It is not placed in the project folder or uploaded anywhere.",
                    "Searches are limited to a requested number of results and can filter by time, collector, category, severity, or ordinary words.",
                    "Age and database-size cleanup can remove the oldest records in small batches. Automatic scheduling and user-configurable limits will be connected in a later settings step.",
                    "If the database is locked, damaged, or unavailable after limited retries, the application changes to session-only mode instead of deleting the file. Session-only history is held in memory, is limited by age and count, and disappears when the application closes.",
                    "This build can save real device arrival/removal observations, redacted Event Log records, and limited lifecycle facts for explicitly watched applications. It does not record ordinary keyboard text, passwords, file contents, or screenshots.",
                ]),
            new(
                "Using the live timeline",
                "Available",
                "The Live timeline shows real device changes, configured Event Log records, and explicitly watched application events, and can display earlier events loaded from private local storage.",
                [
                    "New observations arrive in small screen updates so the window does not redraw once for every event.",
                    "Pause display freezes what you see, but monitoring and local storage continue. Resume reloads recent history from storage.",
                    "Search checks the event type, source, summary, and description. The result count is always capped.",
                    "Category and severity checkboxes can hide or show groups. Newest-first and oldest-first sorting use the same stored query.",
                    "Select a row to expand its normalized description, identifiers, correlation properties, and safe structured payload.",
                    "Collector status, last event time, errors, dropped-event count, storage mode, and display-loss count are shown below the timeline.",
                    "A non-zero display-loss counter means some recoverable live-display updates were displaced; persisted history may still be available through Refresh or Search.",
                ]),
            new(
                "Researching USB and device notifications",
                "Device monitoring available",
                "The production device collector uses the safer of the two Windows notification methods evaluated during development.",
                [
                    "Windows can report several interfaces for one physical device. The timeline preserves those observations instead of guessing that they are duplicates.",
                    "For an arrival, the collector asks Windows for a friendly name, manufacturer, class, device instance, parent, VID/PID, and serial number when available.",
                    "A limited cache remembers identity while a device is present. That lets a removal retain useful details after Windows has already removed the live record.",
                    "If descriptive details cannot be read, the arrival or removal still appears and is labeled as having unavailable metadata.",
                    "The collector never records keys you type. A keyboard is treated only as a device whose connection state changed.",
                    "Automated and non-elevated registration tests pass on the current Windows 10 machine. A controlled physical unplug/reconnect and Windows 11 validation are still required before hardware acceptance is claimed.",
                ]),
            new(
                "Reading Windows Event Logs",
                "Event Log monitoring available",
                "Windows records many system, driver, and application observations in named logs. This feature listens for new matching records as they are written; it does not repeatedly refresh Event Viewer.",
                [
                    "System and Application are enabled as useful defaults. The Driver Frameworks User-Mode Operational channel is also configured, but it may be disabled or unavailable on a particular computer.",
                    "A channel name and XPath filter define one independent subscription. A problem with one subscription does not stop device monitoring or other Event Log channels.",
                    "The timeline keeps the time, channel, provider, event ID, severity, safe summary, and explicitly allowlisted structured properties when Windows provides them.",
                    "Formatted messages are shortened and redacted before persistence. User paths, network paths, email addresses, web addresses, IP addresses, the current username, and the computer name are removed when detected.",
                    "Raw Event Log XML is never requested by this build. An unavailable formatted message does not hide the safer core metadata.",
                    "A yellow degraded collector status can simply mean that a configured channel is disabled, missing, inaccessible, or has an invalid filter. Check that channel's error; the remaining collectors may still be running normally.",
                    "Native registration and cleanup tests pass without elevation on the current Windows 10 machine. A manually generated live matching record and Windows 11 validation remain acceptance checks.",
                ]),
            new(
                "Watching applications",
                "Process monitoring available",
                "Add an executable name under Configuration when you want to know when that application starts, closes, restarts repeatedly, or stops answering a short window check.",
                [
                    "Enter only the executable file name, such as notepad.exe. Paths and command-line arguments are not collected or needed.",
                    "Each running instance is identified by its process ID plus observed start time, so a recycled process ID is not treated as the same application instance.",
                    "Windows process trace events are used when the current account can subscribe. If access is denied, the collector remains non-elevated and uses one-second watched-name polling; the yellow degraded status explains that very short runs may be missed.",
                    "An exit code appears only when Windows supplied it through the trace. When polling only sees that an application disappeared, the exit code is shown as unknown and the event is not called a crash.",
                    "Three starts within thirty seconds produce one transparent restart-loop warning by default. The warning describes timing evidence, not a confirmed cause.",
                    "Every five seconds, applications with a top-level window receive a short harmless WM_NULL probe. Console and background processes are labeled not applicable rather than unresponsive.",
                    "The watched list is capped and lasts for the current session in this step. Saved profiles and full configuration persistence arrive later.",
                ]),
            new(
                "Finding related activity",
                "Planned",
                "Correlation rules will group events that are close in time or share the same device, application, service, or provider.",
                [
                    "A relationship means the events may be useful to review together.",
                    "The application will show confidence and explain which events contributed to the group.",
                    "It will not present a timing coincidence as a confirmed cause.",
                ]),
            new(
                "Marking an incident",
                "Planned",
                "You will be able to mark the exact moment you notice a freeze, disconnect, crash, or other problem.",
                [
                    "By default, an incident will include two minutes before the marker and one minute after it.",
                    "The surrounding events, correlations, and available state will be shown together.",
                    "Export will always require your confirmation and a preview of what will be included.",
                ]),
            new(
                "Privacy and safety",
                "Policy active",
                "The application is a local diagnostic tool, not a keylogger or employee-monitoring product.",
                [
                    "It does not record normal keyboard text, passwords, clipboard contents, screenshots, documents, or browser history.",
                    "It has no telemetry or automatic upload and is designed to work offline.",
                    "Internal application logs are separate, bounded, and sanitized. The event database is also separate from those logs.",
                    "Device monitoring stores only connection facts and allowlisted device metadata. Interface paths and device identifiers can still be identifying, so exports will require an explicit preview and confirmation when export is implemented.",
                    "Event Log monitoring never requests raw XML. Formatted messages and selected string properties are redacted before they enter local storage.",
                ]),
            new(
                "What comes next",
                "Development status",
                "The production device, Event Log, and configurable process collectors are connected. Their remaining real-machine acceptance checks are tracked separately from later features.",
                [
                    "Configuration Manager callbacks were selected because they do not require a private window or message-pump thread.",
                    "Real USB behavior will not be claimed until unplug and reconnect tests are recorded on Windows 10 and Windows 11.",
                    "Event Log watcher registration, failure isolation, record disposal, redaction, and restart behavior are covered by automated and Windows-native lifecycle tests.",
                    "Process lifecycle, unknown/reliable exit handling, restart-loop rules, access-denied fallback, and cleanup are covered by deterministic and Windows-native tests.",
                    "The next development step will add Windows service observation without changing the existing collectors.",
                    "Incident, correlation, full configuration/profile persistence, and export features will still be added one at a time and tested separately.",
                    "This page will gain practical instructions, examples, and troubleshooting notes as features become usable.",
                    "Unavailable pages are marked Later so the shell never implies that a planned feature already works.",
                ]),
        ]);
    }

    public string Title { get; }

    public string Introduction { get; }

    public string CurrentBuildNotice { get; }

    public IReadOnlyList<DocumentationSectionViewModel> Sections { get; }
}
