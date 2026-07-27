using System.Collections.ObjectModel;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Models;

public sealed record IncidentExportRequest
{
    public IncidentExportRequest(
        DiagnosticIncident incident,
        IReadOnlyList<DiagnosticEvent> events,
        IReadOnlyList<CorrelationResult> correlations,
        ExportFieldSelection fieldSelection)
    {
        ArgumentNullException.ThrowIfNull(incident);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(correlations);
        ArgumentNullException.ThrowIfNull(fieldSelection);

        Incident = incident;
        Events = new ReadOnlyCollection<DiagnosticEvent>(events.ToArray());
        Correlations = new ReadOnlyCollection<CorrelationResult>(
            correlations.ToArray());
        FieldSelection = fieldSelection;
    }

    public DiagnosticIncident Incident { get; }

    public IReadOnlyList<DiagnosticEvent> Events { get; }

    public IReadOnlyList<CorrelationResult> Correlations { get; }

    public ExportFieldSelection FieldSelection { get; }
}
