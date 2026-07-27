using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface IDiagnosticEventSink
{
    string Id { get; }

    DiagnosticEventSinkOptions Options { get; }

    ValueTask HandleBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken);
}
