namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public sealed class WindowsEventLogSubscriptionFactory :
    IWindowsEventLogSubscriptionFactory
{
    public IWindowsEventLogSubscription Create(
        EventLogSubscriptionDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new WindowsEventLogSubscription(definition);
    }
}
