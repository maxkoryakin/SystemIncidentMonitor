using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface IDiagnosticEventQueryService
{
    IAsyncEnumerable<DiagnosticEvent> QueryAsync(
        DiagnosticEventQuery query,
        CancellationToken cancellationToken);
}
