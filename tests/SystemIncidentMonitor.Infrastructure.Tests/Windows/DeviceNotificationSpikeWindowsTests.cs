using SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Services;
using System.Threading.Channels;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Windows;

public sealed class DeviceNotificationSpikeWindowsTests
{
    [Fact]
    [Trait("Category", "WindowsIntegration")]
    public async Task NativePrototypesReleaseRepeatedRegistrations()
    {
        SkipUnlessEnabled();
        DeviceInterfaceClassDefinition usb =
            Assert.IsType<DeviceInterfaceClassDefinition>(
                KnownDeviceInterfaceClasses.Find("usb"));

        for (int cycle = 0; cycle < 3; cycle++)
        {
            await VerifyLifecycleAsync(
                new ConfigurationManagerNotificationPrototype(),
                usb);
            await VerifyLifecycleAsync(
                new WindowMessageDeviceNotificationPrototype(),
                usb);
        }
    }

    [Fact]
    [Trait("Category", "WindowsIntegration")]
    public async Task ProductionSourceReleasesRepeatedRegistrations()
    {
        SkipUnlessEnabled();
        DeviceInterfaceClassDefinition usb =
            Assert.IsType<DeviceInterfaceClassDefinition>(
                KnownDeviceInterfaceClasses.Find("usb"));

        await using var source =
            new ConfigurationManagerDeviceNotificationSource();

        for (int cycle = 0; cycle < 3; cycle++)
        {
            await source.StartAsync(
                [usb],
                _ => { },
                TestContext.Current.CancellationToken);
            Assert.Equal(1, source.ActiveRegistrationCount);

            await source.StopAsync(
                TestContext.Current.CancellationToken);
            Assert.Equal(0, source.ActiveRegistrationCount);
        }
    }

    [Fact]
    [Trait("Category", "WindowsIntegration")]
    public async Task ProductionCollectorStartsAndStopsWithNativeSource()
    {
        SkipUnlessEnabled();
        DeviceInterfaceClassDefinition usb =
            Assert.IsType<DeviceInterfaceClassDefinition>(
                KnownDeviceInterfaceClasses.Find("usb"));
        var source =
            new ConfigurationManagerDeviceNotificationSource();
        await using var collector =
            new DeviceNotificationCollector(
                new DeviceNotificationCollectorOptions([usb]),
                source,
                new WindowsDeviceInterfaceMetadataResolver(),
                new DiagnosticEventNormalizer(
                    new SystemClock(),
                    new Version7EventIdGenerator()));
        Channel<DiagnosticEvent> output =
            Channel.CreateUnbounded<DiagnosticEvent>();
        using var cancellation = new CancellationTokenSource();

        Task runTask = collector.StartAsync(
            output.Writer,
            cancellation.Token);

        await WaitForRegistrationAsync(
            source,
            TestContext.Current.CancellationToken);
        Assert.Equal(CollectorStatus.Running, collector.Status);

        await collector.StopAsync(
            TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runTask);

        Assert.Equal(CollectorStatus.Stopped, collector.Status);
        Assert.Equal(0, source.ActiveRegistrationCount);
        Assert.Equal(0, collector.CachedInterfaceCount);
    }

    [Fact]
    [Trait("Category", "WindowsIntegration")]
    public void PresentUsbInterfacesMapToDeviceInstances()
    {
        SkipUnlessEnabled();
        DeviceInterfaceClassDefinition usb =
            Assert.IsType<DeviceInterfaceClassDefinition>(
                KnownDeviceInterfaceClasses.Find("usb"));
        var resolver =
            new WindowsDeviceInterfaceMetadataResolver();

        IReadOnlyList<PresentDeviceInterface> present =
            resolver.EnumeratePresent([usb]);

        if (present.Count == 0)
        {
            Assert.Skip(
                "This machine exposes no present USB device interfaces.");
        }

        Assert.All(
            present,
            item =>
            {
                Assert.NotEmpty(item.InterfacePath);
                Assert.NotEmpty(
                    item.Metadata.DeviceInstanceId);
            });
    }

    private static async Task VerifyLifecycleAsync(
        INativeDeviceNotificationPrototype prototype,
        DeviceInterfaceClassDefinition interfaceClass)
    {
        await using (prototype)
        {
            await prototype.StartAsync(
                [interfaceClass],
                _ => { },
                TestContext.Current.CancellationToken);

            Assert.Equal(
                1,
                prototype.ActiveRegistrationCount);

            await prototype.StopAsync(
                TestContext.Current.CancellationToken);

            Assert.Equal(
                0,
                prototype.ActiveRegistrationCount);
        }
    }

    private static async Task WaitForRegistrationAsync(
        ConfigurationManagerDeviceNotificationSource source,
        CancellationToken cancellationToken)
    {
        DateTimeOffset deadline =
            DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);

        while (source.ActiveRegistrationCount == 0 &&
               DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(
                TimeSpan.FromMilliseconds(10),
                cancellationToken);
        }

        Assert.Equal(1, source.ActiveRegistrationCount);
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
