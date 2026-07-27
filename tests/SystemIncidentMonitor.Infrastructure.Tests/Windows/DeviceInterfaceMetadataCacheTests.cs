using SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Windows;

public sealed class DeviceInterfaceMetadataCacheTests
{
    [Fact]
    public void CacheIsCaseInsensitiveBoundedAndClearable()
    {
        var cache = new DeviceInterfaceMetadataCache(capacity: 2);
        DeviceInterfaceMetadata first =
            CreateMetadata("USB\\FIRST");
        DeviceInterfaceMetadata second =
            CreateMetadata("USB\\SECOND");
        DeviceInterfaceMetadata third =
            CreateMetadata("USB\\THIRD");

        cache.Remember(@"\\?\usb#first", first);
        cache.Remember(@"\\?\usb#second", second);

        Assert.True(
            cache.TryGet(
                @"\\?\USB#SECOND",
                out DeviceInterfaceMetadata? cachedSecond));
        Assert.Same(second, cachedSecond);

        cache.Remember(@"\\?\usb#third", third);

        Assert.False(
            cache.TryGet(
                @"\\?\usb#first",
                out _));
        Assert.True(
            cache.TryGet(
                @"\\?\usb#second",
                out _));
        Assert.True(
            cache.TryGet(
                @"\\?\usb#third",
                out _));
        Assert.Equal(2, cache.Count);

        cache.Clear();

        Assert.Equal(0, cache.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100_001)]
    public void CacheRejectsUnsafeCapacity(int capacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new DeviceInterfaceMetadataCache(capacity));
    }

    private static DeviceInterfaceMetadata CreateMetadata(
        string instanceId) =>
        new(
            instanceId,
            FriendlyName: null,
            Manufacturer: null,
            DeviceClass: null,
            ParentDeviceInstanceId: null,
            VendorId: null,
            ProductId: null,
            SerialNumber: null);
}
