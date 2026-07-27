using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.App.ViewModels.Pages;

public sealed class DocumentationSectionViewModel
{
    public DocumentationSectionViewModel(
        string title,
        string statusLabel,
        string summary,
        IReadOnlyList<string> details)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(statusLabel);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        ArgumentNullException.ThrowIfNull(details);

        Title = title;
        StatusLabel = statusLabel;
        Summary = summary;
        Details = new ReadOnlyCollection<string>(details.ToArray());
    }

    public string Title { get; }

    public string StatusLabel { get; }

    public string Summary { get; }

    public IReadOnlyList<string> Details { get; }
}
