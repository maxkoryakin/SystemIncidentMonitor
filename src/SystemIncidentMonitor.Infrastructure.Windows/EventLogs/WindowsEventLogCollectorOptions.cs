using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public sealed record WindowsEventLogCollectorOptions
{
    private static readonly ReadOnlyCollection<
        EventLogSubscriptionDefinition> DefaultDefinitions =
        new(
        [
            new(
                "system",
                "System"),
            new(
                "application",
                "Application"),
            new(
                "driver-frameworks-user-mode",
                "Microsoft-Windows-DriverFrameworks-UserMode/Operational"),
        ]);

    public WindowsEventLogCollectorOptions(
        IReadOnlyList<EventLogSubscriptionDefinition>? subscriptions = null,
        int callbackBufferCapacity = 1_024,
        TimeSpan? stopTimeout = null)
    {
        EventLogSubscriptionDefinition[] normalizedSubscriptions =
            (subscriptions ?? DefaultDefinitions).ToArray();

        if (normalizedSubscriptions.Length is < 1 or > 64 ||
            normalizedSubscriptions.Any(definition => definition is null))
        {
            throw new ArgumentException(
                "Event Log options require between 1 and 64 non-null subscriptions.",
                nameof(subscriptions));
        }

        if (normalizedSubscriptions
                .Select(definition => definition.Id)
                .Distinct(StringComparer.Ordinal)
                .Count() != normalizedSubscriptions.Length)
        {
            throw new ArgumentException(
                "Event Log subscription IDs must be unique.",
                nameof(subscriptions));
        }

        if (normalizedSubscriptions
                .GroupBy(
                    definition =>
                        $"{definition.ChannelName}\0{definition.XPathQuery}",
                    StringComparer.OrdinalIgnoreCase)
                .Any(group => group.Count() > 1))
        {
            throw new ArgumentException(
                "Duplicate channel and XPath subscriptions are not allowed.",
                nameof(subscriptions));
        }

        if (callbackBufferCapacity is < 1 or > 65_536)
        {
            throw new ArgumentOutOfRangeException(
                nameof(callbackBufferCapacity),
                "Callback buffer capacity must be between 1 and 65,536.");
        }

        TimeSpan normalizedStopTimeout =
            stopTimeout ?? TimeSpan.FromSeconds(5);

        if (normalizedStopTimeout < TimeSpan.FromMilliseconds(100) ||
            normalizedStopTimeout > TimeSpan.FromSeconds(30))
        {
            throw new ArgumentOutOfRangeException(
                nameof(stopTimeout),
                "Stop timeout must be between 100 milliseconds and 30 seconds.");
        }

        Subscriptions =
            new ReadOnlyCollection<EventLogSubscriptionDefinition>(
                normalizedSubscriptions);
        CallbackBufferCapacity = callbackBufferCapacity;
        StopTimeout = normalizedStopTimeout;
    }

    public IReadOnlyList<EventLogSubscriptionDefinition> Subscriptions
    {
        get;
    }

    public int CallbackBufferCapacity { get; }

    public TimeSpan StopTimeout { get; }
}
