using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Core.Contracts;

public interface IDiagnosticEventNormalizer
{
    DiagnosticEvent Normalize(DiagnosticEventDraft draft);
}
