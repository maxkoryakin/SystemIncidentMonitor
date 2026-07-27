using SystemIncidentMonitor.Application.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface IDiagnosticPersistenceHealthService
{
    DiagnosticPersistenceHealth GetSnapshot();
}
