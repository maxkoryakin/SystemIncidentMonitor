using System.Threading.Channels;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface IEventPipeline
{
    ChannelWriter<DiagnosticEvent> Writer { get; }

    EventPipelineHealthSnapshot GetHealthSnapshot();

    ValueTask FlushIngressAsync(CancellationToken cancellationToken);
}
