using Microsoft.Extensions.Logging.Abstractions;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Application.Tests.Fakes;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;
using Xunit;

namespace SystemIncidentMonitor.Application.Tests.Services;

public sealed class CollectorSupervisorTests
{
    [Fact]
    public async Task FailedCollectorDoesNotStopHealthyCollector()
    {
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        var sink = new RecordingEventSink(
            "recording",
            WaitOptions());
        await using var pipeline = CreatePipeline([sink]);
        var healthy = new SteadyFakeCollector(
            "healthy",
            TestEventFactory.Create(1, "healthy"));
        var failing = new FaultingFakeCollector("failing");
        CollectorHealthStore health = CreateHealthStore();
        await using CollectorSupervisor supervisor = CreateSupervisor(
            [healthy, failing],
            pipeline,
            health,
            new CollectorSupervisorOptions(
                maximumRetryAttempts: 0));

        await pipeline.StartAsync(cancellationToken);
        await supervisor.StartAsync(cancellationToken);
        await healthy.Published.WaitForAsync(1, cancellationToken);
        CollectorHealth failedHealth = await WaitForStatusAsync(
            health,
            "failing",
            CollectorStatus.Failed,
            cancellationToken);
        await pipeline.FlushIngressAsync(cancellationToken);

        CollectorHealth runningHealth = Assert.Single(
            health.GetSnapshot().Collectors,
            value => value.CollectorId == "healthy");

        Assert.Equal(CollectorStatus.Running, runningHealth.Status);
        Assert.NotNull(runningHealth.LastEventUtc);
        Assert.Equal(CollectorStatus.Failed, failedHealth.Status);
        Assert.Equal(
            nameof(SyntheticCollectorException),
            failedHealth.ErrorCode);
        Assert.True(supervisor.IsRunning);

        await supervisor.StopAsync(cancellationToken);
        await pipeline.StopAsync(cancellationToken);

        Assert.Single(
            sink.Batches.SelectMany(batch => batch));
    }

    [Fact]
    public async Task RetryLimitAndExponentialBackoffAreDeterministic()
    {
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        await using var pipeline = CreatePipeline();
        var collector = new FaultingFakeCollector("faulting");
        var delay = new ControlledAsyncDelay();
        CollectorHealthStore health = CreateHealthStore();
        await using CollectorSupervisor supervisor = CreateSupervisor(
            [collector],
            pipeline,
            health,
            new CollectorSupervisorOptions(
                maximumRetryAttempts: 2,
                initialRetryDelay: TimeSpan.FromMilliseconds(10),
                maximumRetryDelay: TimeSpan.FromMilliseconds(100),
                retryJitterRatio: 0),
            delay);

        await pipeline.StartAsync(cancellationToken);
        await supervisor.StartAsync(cancellationToken);

        await collector.Starts.WaitForAsync(1, cancellationToken);
        await delay.Requested.WaitForAsync(1, cancellationToken);
        delay.Release(0);

        await collector.Starts.WaitForAsync(2, cancellationToken);
        await delay.Requested.WaitForAsync(2, cancellationToken);
        delay.Release(1);

        await collector.Starts.WaitForAsync(3, cancellationToken);
        CollectorHealth failedHealth = await WaitForStatusAsync(
            health,
            collector.Id,
            CollectorStatus.Failed,
            cancellationToken);

        Assert.Equal(3, collector.Starts.Value);
        Assert.Equal(
            [
                TimeSpan.FromMilliseconds(10),
                TimeSpan.FromMilliseconds(20),
            ],
            delay.Durations);
        Assert.Equal(2, failedHealth.RetryAttempt);

        await supervisor.StopAsync(cancellationToken);
        await pipeline.StopAsync(cancellationToken);
    }

    [Fact]
    public async Task BurstCollectorFlowsThroughRealPipelineInBatches()
    {
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        var sink = new RecordingEventSink(
            "recording",
            new DiagnosticEventSinkOptions(
                capacity: 10,
                maximumBatchSize: 3,
                flushInterval: TimeSpan.FromMinutes(1),
                DiagnosticEventSinkFullMode.Wait));
        await using var pipeline = CreatePipeline([sink]);
        DiagnosticEvent[] events = Enumerable
            .Range(1, 5)
            .Select(index => TestEventFactory.Create(
                index,
                "burst"))
            .ToArray();
        var collector = new BurstFakeCollector("burst", events);
        CollectorHealthStore health = CreateHealthStore();
        await using CollectorSupervisor supervisor = CreateSupervisor(
            [collector],
            pipeline,
            health);

        await pipeline.StartAsync(cancellationToken);
        await supervisor.StartAsync(cancellationToken);
        await collector.Published.WaitForAsync(5, cancellationToken);
        await pipeline.FlushIngressAsync(cancellationToken);
        await supervisor.StopAsync(cancellationToken);
        await pipeline.StopAsync(cancellationToken);

        Assert.Equal(
            [3, 2],
            sink.Batches.Select(batch => batch.Count));
        Assert.Equal(
            5,
            pipeline.GetHealthSnapshot().SequencedEventCount);
    }

    [Fact]
    public async Task StartingSupervisorTwiceDoesNotDuplicateCollector()
    {
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        await using var pipeline = CreatePipeline();
        var collector =
            new CancellationObservingFakeCollector("cancellable");
        CollectorHealthStore health = CreateHealthStore();
        await using CollectorSupervisor supervisor = CreateSupervisor(
            [collector],
            pipeline,
            health);

        await pipeline.StartAsync(cancellationToken);
        await supervisor.StartAsync(cancellationToken);
        await supervisor.StartAsync(cancellationToken);
        await collector.Starts.WaitForAsync(1, cancellationToken);

        Assert.Equal(1, collector.Starts.Value);

        await supervisor.StopAsync(cancellationToken);
        await collector.CancellationObserved.WaitForAsync(
            1,
            cancellationToken);
        await pipeline.StopAsync(cancellationToken);

        Assert.Equal(1, collector.Stops.Value);
        Assert.Equal(
            CollectorStatus.Stopped,
            Assert.Single(
                health.GetSnapshot().Collectors).Status);
    }

    [Fact]
    public async Task HangingCollectorCanReleaseDuringGracefulStop()
    {
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        await using var pipeline = CreatePipeline();
        var collector = new HangingFakeCollector(
            "hanging",
            releaseOnStop: true);
        CollectorHealthStore health = CreateHealthStore();
        await using CollectorSupervisor supervisor = CreateSupervisor(
            [collector],
            pipeline,
            health);

        await pipeline.StartAsync(cancellationToken);
        await supervisor.StartAsync(cancellationToken);
        await collector.Starts.WaitForAsync(1, cancellationToken);

        await supervisor.StopAsync(cancellationToken);
        await pipeline.StopAsync(cancellationToken);

        Assert.Equal(1, collector.StopInvoked.Value);
        Assert.False(supervisor.IsRunning);
        Assert.Equal(
            CollectorStatus.Stopped,
            Assert.Single(
                health.GetSnapshot().Collectors).Status);
    }

    [Fact]
    public async Task ShutdownHonorsCallerCancellationForNonCooperativeCollector()
    {
        CancellationToken testCancellation =
            TestContext.Current.CancellationToken;
        await using var pipeline = CreatePipeline();
        var collector = new HangingFakeCollector(
            "non-cooperative",
            releaseOnStop: false);
        CollectorHealthStore health = CreateHealthStore();
        await using CollectorSupervisor supervisor = CreateSupervisor(
            [collector],
            pipeline,
            health);

        await pipeline.StartAsync(testCancellation);
        await supervisor.StartAsync(testCancellation);
        await collector.Starts.WaitForAsync(1, testCancellation);

        using var stopCancellation = new CancellationTokenSource();
        Task stopTask = supervisor.StopAsync(stopCancellation.Token);
        await collector.StopInvoked.WaitForAsync(
            1,
            testCancellation);
        stopCancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => stopTask);

        Assert.Equal(
            "shutdown-cancelled",
            Assert.Single(
                health.GetSnapshot().Collectors).ErrorCode);

        collector.Release();
        await pipeline.StopAsync(testCancellation);
    }

    [Fact]
    public async Task DuplicateCollectorIdsAreRejected()
    {
        await using var pipeline = CreatePipeline();
        var first =
            new CancellationObservingFakeCollector("duplicate");
        var second =
            new CancellationObservingFakeCollector("duplicate");
        CollectorHealthStore health = CreateHealthStore();

        Assert.Throws<ArgumentException>(
            () => CreateSupervisor(
                [first, second],
                pipeline,
                health));
    }

    [Fact]
    public async Task SupervisorRejectsStartBeforePipelineIsRunning()
    {
        await using var pipeline = CreatePipeline();
        CollectorHealthStore health = CreateHealthStore();
        await using CollectorSupervisor supervisor = CreateSupervisor(
            [],
            pipeline,
            health);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => supervisor.StartAsync(
                TestContext.Current.CancellationToken));
    }

    private static EventPipeline CreatePipeline(
        IEnumerable<IDiagnosticEventSink>? sinks = null) =>
        new(
            new EventPipelineOptions(16),
            sinks ?? [],
            new Version7EventIdGenerator(),
            NullLogger<EventPipeline>.Instance);

    private static CollectorHealthStore CreateHealthStore() =>
        new(new SystemClock());

    private static CollectorSupervisor CreateSupervisor(
        IEnumerable<IEventCollector> collectors,
        IEventPipeline pipeline,
        CollectorHealthStore health,
        CollectorSupervisorOptions? options = null,
        IAsyncDelay? delay = null) =>
        new(
            options ?? new CollectorSupervisorOptions(),
            collectors,
            pipeline,
            health,
            new SystemClock(),
            delay ?? new SystemAsyncDelay(),
            NullLogger<CollectorSupervisor>.Instance);

    private static async Task<CollectorHealth> WaitForStatusAsync(
        CollectorHealthStore health,
        string collectorId,
        CollectorStatus expectedStatus,
        CancellationToken cancellationToken)
    {
        CollectorHealthSnapshot snapshot = health.GetSnapshot();

        while (true)
        {
            CollectorHealth collectorHealth = Assert.Single(
                snapshot.Collectors,
                value => value.CollectorId == collectorId);

            if (collectorHealth.Status == expectedStatus)
            {
                return collectorHealth;
            }

            snapshot = await health.WaitForChangeAsync(
                snapshot.Revision,
                cancellationToken);
        }
    }

    private static DiagnosticEventSinkOptions WaitOptions() =>
        new(
            capacity: 16,
            maximumBatchSize: 4,
            flushInterval: TimeSpan.FromMinutes(1),
            DiagnosticEventSinkFullMode.Wait);
}
