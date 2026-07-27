using System.Threading.Channels;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Core.Contracts;

public interface IEventCollector : IAsyncDisposable
{
    string Id { get; }

    string DisplayName { get; }

    bool RequiresAdministrator { get; }

    CollectorStatus Status { get; }

    Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
