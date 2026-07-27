using SystemIncidentMonitor.App.Hosting;

namespace SystemIncidentMonitor.App.ViewModels.Pages;

public sealed class DashboardPageViewModel
{
    public DashboardPageViewModel(
        ApplicationFeatureState featureState)
    {
        CurrentStep = featureState.DeviceCollectorEnabled
            ? "Real-time Windows device monitoring"
            : "Diagnostic timeline foundation";
        StatusDescription = featureState.DeviceCollectorEnabled
            ? "The production device collector now listens for Windows device-interface " +
              "arrival and removal signals, enriches them when metadata is available, and " +
              "sends them through the bounded pipeline, local SQLite storage, and live timeline."
            : "The bounded pipeline, local storage, and live timeline are ready. " +
              "This session has no real Windows collector enabled.";
        TimelineTitle = "Live timeline";
        TimelineEmptyMessage = featureState.DeviceCollectorEnabled
            ? "Waiting for a device change"
            : "Timeline available";
        TimelineExplanation =
            "Choose Live timeline to watch events, pause only the display, " +
            "search persisted history, filter categories and severity, sort the list, " +
            "and expand a row for normalized details.";
    }

    public string CurrentStep { get; }

    public string StatusDescription { get; }

    public string TimelineTitle { get; }

    public string TimelineEmptyMessage { get; }

    public string TimelineExplanation { get; }
}
