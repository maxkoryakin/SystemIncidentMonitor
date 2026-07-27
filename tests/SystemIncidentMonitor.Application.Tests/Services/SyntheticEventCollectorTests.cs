using System.Threading.Channels;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Services;
using Xunit;

namespace SystemIncidentMonitor.Application.Tests.Services;

public sealed class SyntheticEventCollectorTests
{
    [Fact]
    public async Task CollectorProducesClearlyLabeledNormalizedEvents()
    {
        var collector = new SyntheticEventCollector(
            new SyntheticCollectorOptions(
                TimeSpan.FromMilliseconds(10),
                eventsPerInterval: 5),
            new DiagnosticEventNormalizer(
                new TestClock(),
                new Version7EventIdGenerator()));
        Channel<DiagnosticEvent> channel =
            Channel.CreateBounded<DiagnosticEvent>(
                new BoundedChannelOptions(20)
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = true,
                });
        using var cancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.Current.CancellationToken);
        Task collectorTask = collector.StartAsync(
            channel.Writer,
            cancellation.Token);
        var events = new List<DiagnosticEvent>();

        while (events.Count < 5)
        {
            events.Add(
                await channel.Reader.ReadAsync(
                    TestContext.Current.CancellationToken));
        }

        cancellation.Cancel();
        Exception? cancellationResult =
            await Record.ExceptionAsync(() => collectorTask);
        Assert.True(
            cancellationResult is null or OperationCanceledException,
            $"Collector shutdown failed with {cancellationResult}");

        Assert.Equal("synthetic-demo", collector.Id);
        Assert.False(collector.RequiresAdministrator);
        Assert.Equal(5, events.Select(item => item.Category).Distinct().Count());
        Assert.All(
            events,
            diagnosticEvent =>
            {
                Assert.Equal("synthetic-demo", diagnosticEvent.CollectorId);
                Assert.StartsWith("[Synthetic]", diagnosticEvent.Summary);
                Assert.True(
                    diagnosticEvent.RawPayload?
                        .GetProperty("synthetic")
                        .GetBoolean());
            });

        await collector.DisposeAsync();
    }

    private sealed class TestClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public DateTimeOffset ToLocalTime(
            DateTimeOffset timestampUtc) =>
            timestampUtc.ToLocalTime();
    }
}
