using System.IO;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface IIncidentExporter
{
    string Id { get; }

    string DisplayName { get; }

    string FileExtension { get; }

    ValueTask<IncidentExportPreview> CreatePreviewAsync(
        DiagnosticIncident incident,
        IReadOnlyList<DiagnosticEvent> events,
        IReadOnlyList<CorrelationResult> correlations,
        ExportFieldSelection fieldSelection,
        CancellationToken cancellationToken);

    Task ExportAsync(
        IncidentExportRequest request,
        Stream destination,
        CancellationToken cancellationToken);
}
