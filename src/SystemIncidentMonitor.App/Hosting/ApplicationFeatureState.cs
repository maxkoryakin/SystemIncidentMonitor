namespace SystemIncidentMonitor.App.Hosting;

public sealed record ApplicationFeatureState(
    bool DeviceCollectorEnabled,
    bool SyntheticCollectorEnabled)
{
    public string MonitoringStatus =>
        DeviceCollectorEnabled
            ? SyntheticCollectorEnabled
                ? "Device monitoring + demo"
                : "Device monitoring active"
            : SyntheticCollectorEnabled
                ? "Synthetic demo active"
                : "Monitoring inactive";

    public string HostDescription =>
        DeviceCollectorEnabled
            ? "Real-time Windows device notifications, local storage, and the live timeline are active."
            : SyntheticCollectorEnabled
                ? "The bounded synthetic collector, local storage, and live timeline runtime are active."
                : "Local storage and the live timeline runtime are ready; no collector is enabled.";

    public string FooterDescription =>
        DeviceCollectorEnabled
            ? "Step 7 build — real Windows device arrival/removal monitoring is active; later collectors remain unavailable."
            : SyntheticCollectorEnabled
                ? "Development test mode — only clearly labeled synthetic events are active."
                : "No collector is active.";

    public string TimelineLabel =>
        DeviceCollectorEnabled
            ? "STEP 7 · DEVICE MONITORING"
            : SyntheticCollectorEnabled
                ? "DEVELOPMENT · SYNTHETIC DATA"
                : "TIMELINE · NO ACTIVE COLLECTOR";

    public string TimelineNotice =>
        DeviceCollectorEnabled
            ? SyntheticCollectorEnabled
                ? "Real Windows device arrivals and removals are active. Clearly labeled synthetic events are also enabled for this test session."
                : "Windows device arrivals and removals are observed in real time. Device details appear only when Windows makes them available."
            : SyntheticCollectorEnabled
                ? "Development proof only — synthetic events are generated locally and do not represent observed Windows activity."
                : "No collector is enabled. Previously stored events may still appear in this timeline.";
}
