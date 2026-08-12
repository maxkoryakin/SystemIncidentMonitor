using System.Diagnostics.Eventing.Reader;
using SystemIncidentMonitor.Infrastructure.Windows.EventLogs;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Windows;

public sealed class WindowsEventLogCollectorWindowsTests
{
    [Theory]
    [InlineData("System")]
    [InlineData("Application")]
    [Trait("Category", "WindowsIntegration")]
    public async Task EnabledDefaultChannelReleasesRepeatedWatchers(
        string channelName)
    {
        SkipUnlessEnabled();
        var definition = new EventLogSubscriptionDefinition(
            channelName.ToLowerInvariant(),
            channelName);
        await using var subscription =
            new WindowsEventLogSubscription(definition);

        for (int cycle = 0; cycle < 3; cycle++)
        {
            await subscription.StartAsync(
                record => record.Dispose(),
                TestContext.Current.CancellationToken);
            Assert.Equal(1, subscription.ActiveWatcherCount);

            await subscription.StopAsync(
                TestContext.Current.CancellationToken);
            Assert.Equal(0, subscription.ActiveWatcherCount);
        }
    }

    [Fact]
    [Trait("Category", "WindowsIntegration")]
    public async Task MissingChannelProducesSanitizedPermanentFailure()
    {
        SkipUnlessEnabled();
        var definition = new EventLogSubscriptionDefinition(
            "missing-test-channel",
            $"SystemIncidentMonitor-Missing-{Guid.NewGuid():N}");
        await using var subscription =
            new WindowsEventLogSubscription(definition);

        EventLogSubscriptionException exception =
            await Assert.ThrowsAsync<EventLogSubscriptionException>(
                () => subscription.StartAsync(
                    record => record.Dispose(),
                    TestContext.Current.CancellationToken));

        Assert.Equal("channel-missing", exception.Failure.ReasonCode);
        Assert.False(exception.Failure.Retryable);
        Assert.Equal(0, subscription.ActiveWatcherCount);
    }

    [Fact]
    [Trait("Category", "WindowsIntegration")]
    public async Task InvalidXPathDoesNotRetainWatcher()
    {
        SkipUnlessEnabled();
        var definition = new EventLogSubscriptionDefinition(
            "invalid-query",
            "System",
            "*[System[");
        await using var subscription =
            new WindowsEventLogSubscription(definition);

        EventLogSubscriptionException exception =
            await Assert.ThrowsAsync<EventLogSubscriptionException>(
                () => subscription.StartAsync(
                    record => record.Dispose(),
                    TestContext.Current.CancellationToken));

        Assert.Equal("query-invalid", exception.Failure.ReasonCode);
        Assert.False(exception.Failure.Retryable);
        Assert.Equal(0, subscription.ActiveWatcherCount);
    }

    [Fact]
    [Trait("Category", "WindowsIntegration")]
    public async Task DisabledChannelProducesSanitizedPermanentFailure()
    {
        SkipUnlessEnabled();
        const string Channel =
            "Microsoft-Windows-DriverFrameworks-UserMode/Operational";
        using (var configuration =
               new EventLogConfiguration(Channel))
        {
            if (configuration.IsEnabled)
            {
                Assert.Skip(
                    "The optional Driver Frameworks channel is enabled on this machine.");
            }
        }

        var definition = new EventLogSubscriptionDefinition(
            "driver-frameworks-user-mode",
            Channel);
        await using var subscription =
            new WindowsEventLogSubscription(definition);

        EventLogSubscriptionException exception =
            await Assert.ThrowsAsync<EventLogSubscriptionException>(
                () => subscription.StartAsync(
                    record => record.Dispose(),
                    TestContext.Current.CancellationToken));

        Assert.Equal("channel-disabled", exception.Failure.ReasonCode);
        Assert.False(exception.Failure.Retryable);
        Assert.Equal(0, subscription.ActiveWatcherCount);
    }

    private static void SkipUnlessEnabled()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable(
                    "SIM_RUN_WINDOWS_INTEGRATION"),
                "1",
                StringComparison.Ordinal))
        {
            Assert.Skip(
                "Set SIM_RUN_WINDOWS_INTEGRATION=1 to run native Windows integration tests.");
        }
    }
}
