namespace SystemIncidentMonitor.Application.Models;

public sealed record EventPipelineOptions
{
    public EventPipelineOptions(int ingressCapacity = 4_096)
    {
        if (ingressCapacity is < 1 or > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ingressCapacity),
                "Ingress capacity must be between 1 and 1,000,000.");
        }

        IngressCapacity = ingressCapacity;
    }

    public int IngressCapacity { get; }
}
