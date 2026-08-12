using System.Collections.Concurrent;
using System.Diagnostics;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Infrastructure.Windows.Processes;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Windows;

public sealed class WindowsProcessObservationSourceWindowsTests
{
    [Fact]
    [Trait("Category", "WindowsIntegration")]
    public async Task TraceOrNonElevatedPollingObservesWatchedProcessAndCleansUp()
    {
        SkipUnlessEnabled();
        var options = new ProcessCollectorOptions(
            pollingInterval: TimeSpan.FromMilliseconds(250));
        await using var source = new WindowsProcessObservationSource(
            options,
            new SystemClock());
        var observations =
            new ConcurrentQueue<RawProcessObservation>();
        string commandInterpreter =
            Environment.GetEnvironmentVariable("ComSpec") ??
            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.System),
                "cmd.exe");
        string executableName = Path.GetFileName(commandInterpreter);

        await source.StartAsync(
            [executableName],
            observations.Enqueue,
            TestContext.Current.CancellationToken);
        Assert.True(
            source.ActiveWatcherCount is 0 or 2,
            "The process source must own either both WMI watchers or neither watcher.");
        bool traceAvailable = source.ActiveWatcherCount == 2;

        if (!traceAvailable)
        {
            Assert.Contains(
                observations,
                observation =>
                    observation.Kind ==
                    ProcessObservationKind.SourceDegraded &&
                    observation.ErrorCode ==
                    "process-trace-unavailable");
        }

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = commandInterpreter,
                Arguments =
                    "/d /c ping 127.0.0.1 -n 3 >nul & exit 7",
                CreateNoWindow = true,
                UseShellExecute = false,
            },
        };
        Assert.True(process.Start());
        int processId = process.Id;
        await process.WaitForExitAsync(
            TestContext.Current.CancellationToken);
        await WaitForObservationAsync(
            observations,
            observation =>
                observation.Kind == ProcessObservationKind.Exited &&
                observation.ProcessId == processId,
            TestContext.Current.CancellationToken);

        Assert.Contains(
            observations,
            observation =>
                observation.Kind == ProcessObservationKind.Started &&
                observation.ProcessId == processId);
        RawProcessObservation exited = Assert.Single(
            observations,
            observation =>
                observation.Kind == ProcessObservationKind.Exited &&
                observation.ProcessId == processId);
        Assert.Equal(traceAvailable, exited.ExitCodeReliable);

        if (traceAvailable)
        {
            Assert.Equal(7U, exited.ExitCode);
        }
        else
        {
            Assert.Null(exited.ExitCode);
        }

        await source.StopAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal(0, source.ActiveWatcherCount);
    }

    private static async Task WaitForObservationAsync(
        ConcurrentQueue<RawProcessObservation> observations,
        Predicate<RawProcessObservation> predicate,
        CancellationToken cancellationToken)
    {
        DateTimeOffset deadline =
            DateTimeOffset.UtcNow.AddSeconds(10);

        while (!observations.Any(
                   observation => predicate(observation)))
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                Assert.Fail(
                    "The expected native process observation did not arrive within ten seconds.");
            }

            await Task.Delay(
                TimeSpan.FromMilliseconds(50),
                cancellationToken);
        }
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
