using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Infrastructure.Persistence;

public sealed class PersistenceEventSink(
    IDiagnosticEventStore store,
    SqlitePersistenceOptions options) : IDiagnosticEventSink
{
    public string Id => "sqlite-storage";

    public DiagnosticEventSinkOptions Options => options.SinkOptions;

    public ValueTask HandleBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken) =>
        store.AppendBatchAsync(events, cancellationToken);
}
