using Microsoft.Extensions.Hosting;
using SystemIncidentMonitor.Application.Contracts;

namespace SystemIncidentMonitor.Infrastructure.Persistence;

public sealed class PersistenceInitializationService(
    IDiagnosticEventStore eventStore) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        eventStore
            .InitializeAsync(cancellationToken)
            .AsTask();

    public Task StopAsync(CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
