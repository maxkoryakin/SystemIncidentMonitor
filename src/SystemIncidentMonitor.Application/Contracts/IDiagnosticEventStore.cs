using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface IDiagnosticEventStore : IAsyncDisposable
{
    ValueTask InitializeAsync(CancellationToken cancellationToken);

    ValueTask AppendBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken);

    IAsyncEnumerable<DiagnosticEvent> QueryAsync(
        DiagnosticEventQuery query,
        CancellationToken cancellationToken);

    ValueTask<RetentionResult> PurgeAsync(
        RetentionPolicy retentionPolicy,
        CancellationToken cancellationToken);
}
