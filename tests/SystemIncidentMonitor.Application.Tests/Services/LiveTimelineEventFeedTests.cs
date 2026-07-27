using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Application.Tests.Fakes;
using Xunit;

namespace SystemIncidentMonitor.Application.Tests.Services;

public sealed class LiveTimelineEventFeedTests
{
    [Fact]
    public async Task FeedRetainsBoundedWindowAndReportsMissedEvents()
    {
        var options = new LiveTimelineOptions(
            feedCapacity: 3,
            visibleCapacity: 3,
            readBatchSize: 2);
        var feed = new LiveTimelineEventFeed(options);

        await feed.HandleBatchAsync(
            Enumerable
                .Range(1, 5)
                .Select(index => TestEventFactory.Create(index))
                .ToArray(),
            TestContext.Current.CancellationToken);

        LiveEventFeedSnapshot first = feed.ReadAfter(
            afterRevision: 0,
            maximumEventCount: 2);
        LiveEventFeedSnapshot second = feed.ReadAfter(
            first.ReadThroughRevision,
            maximumEventCount: 2);

        Assert.Equal(5, feed.CurrentRevision);
        Assert.Equal(2, first.MissedEventCount);
        Assert.Equal(
            ["Synthetic event 3.", "Synthetic event 4."],
            first.Events.Select(item => item.Summary));
        Assert.Equal("Synthetic event 5.", Assert.Single(second.Events).Summary);
        Assert.Equal(5, second.ReadThroughRevision);
    }

    [Fact]
    public async Task WaitForChangeIsCoalescedAndCancellable()
    {
        var feed = new LiveTimelineEventFeed(
            new LiveTimelineOptions(
                feedCapacity: 10,
                visibleCapacity: 10,
                readBatchSize: 5));
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        ValueTask<long> wait = feed.WaitForChangeAsync(
            0,
            cancellationToken);

        Assert.False(wait.IsCompleted);

        await feed.HandleBatchAsync(
            [TestEventFactory.Create(1)],
            cancellationToken);

        Assert.Equal(1, await wait);

        using var cancellation = new CancellationTokenSource();
        ValueTask<long> cancelledWait = feed.WaitForChangeAsync(
            1,
            cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => cancelledWait.AsTask());
    }
}
