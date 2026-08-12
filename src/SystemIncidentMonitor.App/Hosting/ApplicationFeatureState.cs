namespace SystemIncidentMonitor.App.Hosting;

public sealed record ApplicationFeatureState(
    bool DeviceCollectorEnabled,
    bool EventLogCollectorEnabled,
    bool ProcessCollectorEnabled,
    bool SyntheticCollectorEnabled)
{
    private int ProductionCollectorCount =>
        (DeviceCollectorEnabled ? 1 : 0) +
        (EventLogCollectorEnabled ? 1 : 0) +
        (ProcessCollectorEnabled ? 1 : 0);

    public string MonitoringStatus => ProductionCollectorCount > 0
        ? SyntheticCollectorEnabled
            ? "System monitoring + demo"
            : "System monitoring active"
        : SyntheticCollectorEnabled
            ? "Synthetic demo active"
            : "Monitoring inactive";

    public string HostDescription => ProductionCollectorCount > 0
        ? "Real-time Windows device, Event Log, and configured process monitoring routes observations through local storage and the live timeline."
        : SyntheticCollectorEnabled
            ? "The bounded synthetic collector, local storage, and live timeline runtime are active."
            : "Local storage and the live timeline runtime are ready; no collector is enabled.";

    public string FooterDescription => ProcessCollectorEnabled
        ? "Step 9 build — configured Windows process lifecycle monitoring is active alongside available device and Event Log monitoring."
        : EventLogCollectorEnabled
            ? "Step 8 build — independent Windows Event Log subscriptions are active alongside available device monitoring."
            : DeviceCollectorEnabled
                ? "Step 7 build — real Windows device arrival/removal monitoring is active."
                : SyntheticCollectorEnabled
                    ? "Development test mode — only clearly labeled synthetic events are active."
                    : "No collector is active.";

    public string TimelineLabel => ProcessCollectorEnabled
        ? "STEP 9 · WINDOWS MONITORING"
        : EventLogCollectorEnabled
            ? "STEP 8 · WINDOWS MONITORING"
            : DeviceCollectorEnabled
                ? "STEP 7 · DEVICE MONITORING"
                : SyntheticCollectorEnabled
                    ? "DEVELOPMENT · SYNTHETIC DATA"
                    : "TIMELINE · NO ACTIVE COLLECTOR";

    public string TimelineNotice => ProcessCollectorEnabled
        ? "Windows device changes, configured Event Log records, and only the executable names you add under Configuration are observed in real time. Process command lines, paths, user identities, and file contents are not collected."
        : DeviceCollectorEnabled && EventLogCollectorEnabled
            ? "Windows device changes and configured Event Log records are observed in real time. Event Log messages are redacted, allowlisted, and stored without raw XML."
            : DeviceCollectorEnabled
                ? "Windows device arrivals and removals are observed in real time. Device details appear only when Windows makes them available."
                : EventLogCollectorEnabled
                    ? "Configured Windows Event Log records are observed in real time. Messages are redacted, properties are allowlisted, and raw XML is disabled."
                    : SyntheticCollectorEnabled
                        ? "Development proof only — synthetic events are generated locally and do not represent observed Windows activity."
                        : "No collector is enabled. Previously stored events may still appear in this timeline.";
}
