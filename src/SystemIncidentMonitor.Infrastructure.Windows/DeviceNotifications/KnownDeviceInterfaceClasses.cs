using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public static class KnownDeviceInterfaceClasses
{
    private static readonly ReadOnlyCollection<
        DeviceInterfaceClassDefinition> Definitions =
        new(
        [
            new(
                "usb",
                "USB device",
                new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED")),
            new(
                "hid",
                "Human Interface Device",
                new Guid("4D1E55B2-F16F-11CF-88CB-001111000030")),
            new(
                "keyboard",
                "Keyboard",
                new Guid("884B96C3-56EF-11D0-BC8C-00A0C91405DD")),
            new(
                "mouse",
                "Mouse",
                new Guid("378DE44C-56EF-11D0-BC8C-00A0C91405DD")),
            new(
                "audio-render",
                "Audio render endpoint",
                new Guid("E6327CAD-DCEC-4949-AE8A-991E976A79D2")),
            new(
                "audio-capture",
                "Audio capture endpoint",
                new Guid("2EEF81BE-33FA-4800-9670-1CD474972C3F")),
            new(
                "bluetooth-radio",
                "Bluetooth radio",
                new Guid("0850302A-B344-4FDA-9BE9-90576B8D46F0")),
        ]);

    public static IReadOnlyList<DeviceInterfaceClassDefinition> All =>
        Definitions;

    public static DeviceInterfaceClassDefinition? Find(Guid classGuid) =>
        Definitions.FirstOrDefault(
            definition => definition.ClassGuid == classGuid);

    public static DeviceInterfaceClassDefinition? Find(string id) =>
        Definitions.FirstOrDefault(
            definition =>
                string.Equals(
                    definition.Id,
                    id,
                    StringComparison.OrdinalIgnoreCase));
}
