namespace SystemIncidentMonitor.Application.Models;

public enum EventPipelineStatus
{
    NotStarted = 0,
    Running = 1,
    Stopping = 2,
    Stopped = 3,
    Faulted = 4,
}
