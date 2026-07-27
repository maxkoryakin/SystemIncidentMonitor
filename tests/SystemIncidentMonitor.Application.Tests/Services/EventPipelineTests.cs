using Microsoft.Extensions.Logging.Abstractions;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Application.Tests.Fakes;
using SystemIncidentMonitor.Core.Models;
using Xunit;

namespace SystemIncidentMonitor.Application.Tests.Services;

public sealed class EventPipelineTests
{
    [Fact]
    public async Task IngressTryWriteRejectsOverflowAndReportsIt()
    {
        await using var pipeline = CreatePipeline(
            ingressCapacity: 2);

        Assert.True(
            pipeline.Writer.TryWrite(TestEventFactory.Create(1)));
        Assert.True(
            pipeline.Writer.TryWrite(TestEventFactory.Create(2)));
        Assert.False(
            pipeline.Writer.TryWrite(TestEventFactory.Create(3)));

        EventPipelineHealthSnapshot health =
            pipeline.GetHealthSnapshot();

        Assert.Equal(2, health.IngressCapacity);
        Assert.Equal(2, health.IngressQueuedEventCount);
        Assert.Equal(2, health.AcceptedEventCount);
        Assert.Equal(1, health.RejectedEventCount);
        Assert.Equal(0, health.SequencedEventCount);
    }

    [Fact]
    public async Task FanOutBatchesAndSequencesBurstInOrder()
    {
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        var sink = new RecordingEventSink(
            "recording",
            WaitOptions(capacity: 10, batchSize: 3));
        await using var pipeline = CreatePipeline(
            [sink],
            ingressCapacity: 10);

        await pipeline.StartAsync(cancellationToken);

        for (int index = 1; index <= 5; index++)
        {
            await pipeline.Writer.WriteAsync(
                TestEventFactory.Create(index),
                cancellationToken);
        }

        await pipeline.FlushIngressAsync(cancellationToken);
        await pipeline.StopAsync(cancellationToken);

        IReadOnlyList<IReadOnlyList<DiagnosticEvent>> batches =
            sink.Batches;
        DiagnosticEvent[] delivered = batches
            .SelectMany(batch => batch)
            .ToArray();
        EventPipelineHealthSnapshot health =
            pipeline.GetHealthSnapshot();

        Assert.Equal([3, 2], batches.Select(batch => batch.Count));
        Assert.Equal(
            [1L, 2L, 3L, 4L, 5L],
            delivered.Select(value => value.Sequence));
        Assert.All(
            delivered,
            value => Assert.Equal(health.SessionId, value.SessionId));
        Assert.Equal(5, health.AcceptedEventCount);
        Assert.Equal(5, health.SequencedEventCount);
        Assert.Equal(
            5,
            health.Sinks["recording"].DeliveredEventCount);
    }

    [Fact]
    public async Task DropOldestSinkRemainsBoundedAndReportsLoss()
    {
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        var sink = new BlockingEventSink(
            "live-view",
            new DiagnosticEventSinkOptions(
                capacity: 2,
                maximumBatchSize: 1,
                flushInterval: TimeSpan.FromMinutes(1),
                DiagnosticEventSinkFullMode.DropOldest));
        await using var pipeline = CreatePipeline(
            [sink],
            ingressCapacity: 10);

        await pipeline.StartAsync(cancellationToken);
        await pipeline.Writer.WriteAsync(
            TestEventFactory.Create(1),
            cancellationToken);
        await pipeline.FlushIngressAsync(cancellationToken);
        await sink.EnteredFirstBatch.WaitForAsync(
            1,
            cancellationToken);

        for (int index = 2; index <= 6; index++)
        {
            await pipeline.Writer.WriteAsync(
                TestEventFactory.Create(index),
                cancellationToken);
        }

        await pipeline.FlushIngressAsync(cancellationToken);

        EventSinkHealthSnapshot blockedHealth =
            pipeline.GetHealthSnapshot().Sinks["live-view"];

        Assert.Equal(2, blockedHealth.QueuedEventCount);
        Assert.Equal(3, blockedHealth.DroppedEventCount);

        sink.Release();
        await pipeline.StopAsync(cancellationToken);

        EventSinkHealthSnapshot finalHealth =
            pipeline.GetHealthSnapshot().Sinks["live-view"];

        Assert.Equal(3, finalHealth.DeliveredEventCount);
        Assert.Equal(3, finalHealth.DroppedEventCount);
        Assert.Equal(0, finalHealth.QueuedEventCount);
    }

    [Fact]
    public async Task FailingSinkDoesNotStopHealthySink()
    {
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        DiagnosticEventSinkOptions options =
            WaitOptions(capacity: 8, batchSize: 2);
        var failing = new FailingEventSink("failing", options);
        var healthy = new RecordingEventSink("healthy", options);
        await using var pipeline = CreatePipeline(
            [failing, healthy],
            ingressCapacity: 8);

        await pipeline.StartAsync(cancellationToken);

        for (int index = 1; index <= 4; index++)
        {
            await pipeline.Writer.WriteAsync(
                TestEventFactory.Create(index),
                cancellationToken);
        }

        await pipeline.StopAsync(cancellationToken);

        EventPipelineHealthSnapshot health =
            pipeline.GetHealthSnapshot();

        Assert.Equal(
            4,
            healthy.Batches.SelectMany(batch => batch).Count());
        Assert.Equal(2, failing.Attempts.Value);
        Assert.Equal(
            2,
            health.Sinks["failing"].FailedBatchCount);
        Assert.Equal(
            4,
            health.Sinks["failing"].FailedEventCount);
        Assert.Equal(
            4,
            health.Sinks["healthy"].DeliveredEventCount);
    }

    private static EventPipeline CreatePipeline(
        IEnumerable<SystemIncidentMonitor.Application.Contracts
            .IDiagnosticEventSink>? sinks = null,
        int ingressCapacity = 4) =>
        new(
            new EventPipelineOptions(ingressCapacity),
            sinks ?? [],
            new Version7EventIdGenerator(),
            NullLogger<EventPipeline>.Instance);

    private static DiagnosticEventSinkOptions WaitOptions(
        int capacity,
        int batchSize) =>
        new(
            capacity,
            batchSize,
            TimeSpan.FromMinutes(1),
            DiagnosticEventSinkFullMode.Wait);
}
