using System.Globalization;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.App.ViewModels.Pages;

public sealed class CollectorHealthItemViewModel
{
    public CollectorHealthItemViewModel(CollectorHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);

        CollectorId = health.CollectorId;
        Status = health.Status.ToString();
        LastEvent = health.LastEventUtc.HasValue
            ? health.LastEventUtc.Value.ToLocalTime().ToString(
                "HH:mm:ss",
                CultureInfo.CurrentCulture)
            : "No event yet";
        DroppedEventCount = health.DroppedEventCount;
        Error = health.SanitizedError ??
                health.ErrorCode ??
                "No collector error";
        DisplayText =
            $"{CollectorId} · {Status} · {LastEvent} · drops {DroppedEventCount} · {Error}";
    }

    public string CollectorId { get; }

    public string Status { get; }

    public string LastEvent { get; }

    public long DroppedEventCount { get; }

    public string Error { get; }

    public string DisplayText { get; }
}
