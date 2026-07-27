using SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Windows;

public sealed class DeviceInterfaceIdentifierParserTests
{
    [Theory]
    [InlineData(
        @"USB\VID_1234&PID_ABCD\SERIAL-42",
        "1234",
        "ABCD",
        "SERIAL-42")]
    [InlineData(
        @"USB\VID_046D&PID_C539&MI_00\7&123&0&0000",
        "046D",
        "C539",
        null)]
    [InlineData(
        @"HID\DEVICE\INSTANCE",
        null,
        null,
        "INSTANCE")]
    public void ParsesIdentifiersWithoutInventingCompositeSerials(
        string instanceId,
        string? expectedVendorId,
        string? expectedProductId,
        string? expectedSerialNumber)
    {
        UsbIdentifiers result =
            DeviceInterfaceIdentifierParser.Parse(instanceId);

        Assert.Equal(expectedVendorId, result.VendorId);
        Assert.Equal(expectedProductId, result.ProductId);
        Assert.Equal(
            expectedSerialNumber,
            result.SerialNumber);
    }

    [Fact]
    public void UsesHardwareIdsWhenInstanceIdHasNoVidPid()
    {
        UsbIdentifiers result =
            DeviceInterfaceIdentifierParser.Parse(
                @"ROOT\DEVICE\0000",
                @"USB\VID_BEEF&PID_0102");

        Assert.Equal("BEEF", result.VendorId);
        Assert.Equal("0102", result.ProductId);
    }
}
