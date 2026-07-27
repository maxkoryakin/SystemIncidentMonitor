using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Core.Contracts;

public interface ICorrelationRule
{
    string Id { get; }

    CorrelationResult? Evaluate(
        DiagnosticEvent currentEvent,
        IReadOnlyList<DiagnosticEvent> recentEvents);
}
