using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface IRedactionService
{
    string RedactText(string value, RedactionPurpose purpose);

    DiagnosticEvent Redact(
        DiagnosticEvent diagnosticEvent,
        RedactionPurpose purpose);
}
