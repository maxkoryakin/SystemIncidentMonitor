using System.Runtime.InteropServices;
using System.Text;

namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed class WindowsDeviceInterfaceMetadataResolver :
    IDeviceInterfaceMetadataResolver
{
    private const int MaximumEnumeratedInterfaces = 4096;
    private const int MaximumPropertyBytes = 16 * 1024;
    private const int MaximumDeviceIdCharacters = 1024;

    public IReadOnlyList<PresentDeviceInterface> EnumeratePresent(
        IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses)
    {
        ArgumentNullException.ThrowIfNull(interfaceClasses);
        var results = new List<PresentDeviceInterface>();

        foreach (DeviceInterfaceClassDefinition interfaceClass in
                 interfaceClasses)
        {
            if (results.Count >= MaximumEnumeratedInterfaces)
            {
                break;
            }

            Guid classGuid = interfaceClass.ClassGuid;
            using SafeDeviceInfoSetHandle deviceInfoSet =
                NativeDeviceNotificationMethods.SetupDiGetClassDevs(
                    ref classGuid,
                    enumerator: null,
                    IntPtr.Zero,
                    NativeDeviceNotificationMethods.DigcfPresent |
                    NativeDeviceNotificationMethods
                        .DigcfDeviceInterface);

            if (deviceInfoSet.IsInvalid)
            {
                continue;
            }

            for (uint index = 0;
                 results.Count < MaximumEnumeratedInterfaces;
                 index++)
            {
                var interfaceData =
                    CreateDeviceInterfaceData();

                if (!NativeDeviceNotificationMethods
                        .SetupDiEnumDeviceInterfaces(
                            deviceInfoSet,
                            IntPtr.Zero,
                            ref classGuid,
                            index,
                            ref interfaceData))
                {
                    if (Marshal.GetLastWin32Error() ==
                        NativeDeviceNotificationMethods
                            .ErrorNoMoreItems)
                    {
                        break;
                    }

                    break;
                }

                if (!TryGetInterfaceDetail(
                        deviceInfoSet,
                        ref interfaceData,
                        out string? interfacePath,
                        out NativeDeviceNotificationMethods
                            .SpDevInfoData deviceInfoData))
                {
                    continue;
                }

                DeviceInterfaceMetadata? metadata =
                    CreateMetadata(
                        deviceInfoSet,
                        ref deviceInfoData);

                if (metadata is not null)
                {
                    results.Add(
                        new PresentDeviceInterface(
                            interfaceClass,
                            interfacePath,
                            metadata));
                }
            }
        }

        return results;
    }

    public bool TryResolve(
        string interfacePath,
        out DeviceInterfaceMetadata? metadata,
        out string? errorCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(interfacePath);
        metadata = null;
        errorCode = null;

        using SafeDeviceInfoSetHandle deviceInfoSet =
            NativeDeviceNotificationMethods
                .SetupDiCreateDeviceInfoList(
                    IntPtr.Zero,
                    IntPtr.Zero);

        if (deviceInfoSet.IsInvalid)
        {
            errorCode =
                CreateWin32ErrorCode("setupapi-create");
            return false;
        }

        var interfaceData = CreateDeviceInterfaceData();

        if (!NativeDeviceNotificationMethods
                .SetupDiOpenDeviceInterface(
                    deviceInfoSet,
                    interfacePath,
                    openFlags: 0,
                    ref interfaceData))
        {
            errorCode =
                CreateWin32ErrorCode("setupapi-open");
            return false;
        }

        if (!TryGetInterfaceDetail(
                deviceInfoSet,
                ref interfaceData,
                out _,
                out NativeDeviceNotificationMethods
                    .SpDevInfoData deviceInfoData))
        {
            errorCode =
                CreateWin32ErrorCode("setupapi-detail");
            return false;
        }

        metadata = CreateMetadata(
            deviceInfoSet,
            ref deviceInfoData);

        if (metadata is null)
        {
            errorCode =
                CreateWin32ErrorCode("setupapi-instance");
            return false;
        }

        return true;
    }

    private static NativeDeviceNotificationMethods
        .SpDeviceInterfaceData CreateDeviceInterfaceData() =>
        new()
        {
            Size = checked((uint)Marshal.SizeOf<
                NativeDeviceNotificationMethods
                    .SpDeviceInterfaceData>()),
        };

    private static NativeDeviceNotificationMethods.SpDevInfoData
        CreateDeviceInfoData() =>
        new()
        {
            Size = checked((uint)Marshal.SizeOf<
                NativeDeviceNotificationMethods
                    .SpDevInfoData>()),
        };

    private static bool TryGetInterfaceDetail(
        SafeDeviceInfoSetHandle deviceInfoSet,
        ref NativeDeviceNotificationMethods
            .SpDeviceInterfaceData interfaceData,
        out string interfacePath,
        out NativeDeviceNotificationMethods
            .SpDevInfoData deviceInfoData)
    {
        interfacePath = string.Empty;
        deviceInfoData = CreateDeviceInfoData();

        _ = NativeDeviceNotificationMethods
            .SetupDiGetDeviceInterfaceDetail(
                deviceInfoSet,
                ref interfaceData,
                IntPtr.Zero,
                deviceInterfaceDetailDataSize: 0,
                out uint requiredSize,
                ref deviceInfoData);

        if (requiredSize == 0 ||
            Marshal.GetLastWin32Error() !=
            NativeDeviceNotificationMethods
                .ErrorInsufficientBuffer)
        {
            return false;
        }

        IntPtr detailBuffer =
            Marshal.AllocHGlobal(checked((int)requiredSize));

        try
        {
            Marshal.WriteInt32(
                detailBuffer,
                IntPtr.Size == 8 ? 8 : 6);
            deviceInfoData = CreateDeviceInfoData();

            if (!NativeDeviceNotificationMethods
                    .SetupDiGetDeviceInterfaceDetail(
                        deviceInfoSet,
                        ref interfaceData,
                        detailBuffer,
                        requiredSize,
                        out _,
                        ref deviceInfoData))
            {
                return false;
            }

            interfacePath =
                Marshal.PtrToStringUni(
                    IntPtr.Add(
                        detailBuffer,
                        NativeDeviceNotificationMethods
                            .DeviceInterfaceDetailPathOffset)) ??
                string.Empty;
            return interfacePath.Length > 0;
        }
        finally
        {
            Marshal.FreeHGlobal(detailBuffer);
        }
    }

    private static DeviceInterfaceMetadata? CreateMetadata(
        SafeDeviceInfoSetHandle deviceInfoSet,
        ref NativeDeviceNotificationMethods
            .SpDevInfoData deviceInfoData)
    {
        var instanceId = new char[
            MaximumDeviceIdCharacters];

        if (!NativeDeviceNotificationMethods
                .SetupDiGetDeviceInstanceId(
                    deviceInfoSet,
                    ref deviceInfoData,
                    instanceId,
                    MaximumDeviceIdCharacters,
                    out _))
        {
            return null;
        }

        string? friendlyName = ReadRegistryProperty(
            deviceInfoSet,
            ref deviceInfoData,
            NativeDeviceNotificationMethods
                .SpdrpFriendlyName);
        string? description = ReadRegistryProperty(
            deviceInfoSet,
            ref deviceInfoData,
            NativeDeviceNotificationMethods
                .SpdrpDeviceDescription);
        string? manufacturer = ReadRegistryProperty(
            deviceInfoSet,
            ref deviceInfoData,
            NativeDeviceNotificationMethods
                .SpdrpManufacturer);
        string? deviceClass = ReadRegistryProperty(
            deviceInfoSet,
            ref deviceInfoData,
            NativeDeviceNotificationMethods.SpdrpClass);
        string? hardwareIds = ReadRegistryProperty(
            deviceInfoSet,
            ref deviceInfoData,
            NativeDeviceNotificationMethods
                .SpdrpHardwareId);
        string normalizedInstanceId =
            Limit(ReadNullTerminated(instanceId));
        UsbIdentifiers identifiers =
            DeviceInterfaceIdentifierParser.Parse(
                normalizedInstanceId,
                hardwareIds);

        return new DeviceInterfaceMetadata(
            normalizedInstanceId,
            LimitNullable(friendlyName ?? description),
            LimitNullable(manufacturer),
            LimitNullable(deviceClass),
            ReadParentInstanceId(deviceInfoData.DeviceInstance),
            identifiers.VendorId,
            identifiers.ProductId,
            identifiers.SerialNumber);
    }

    private static string? ReadRegistryProperty(
        SafeDeviceInfoSetHandle deviceInfoSet,
        ref NativeDeviceNotificationMethods
            .SpDevInfoData deviceInfoData,
        uint property)
    {
        var buffer = new byte[MaximumPropertyBytes];

        if (!NativeDeviceNotificationMethods
                .SetupDiGetDeviceRegistryProperty(
                    deviceInfoSet,
                    ref deviceInfoData,
                    property,
                    out _,
                    buffer,
                    checked((uint)buffer.Length),
                    out uint requiredSize) ||
            requiredSize == 0)
        {
            return null;
        }

        int usableSize = checked(
            (int)Math.Min(
                requiredSize,
                checked((uint)buffer.Length)));
        string value = Encoding.Unicode
            .GetString(buffer, 0, usableSize)
            .TrimEnd('\0')
            .Replace('\0', ';');
        return value.Length == 0 ? null : value;
    }

    private static string? ReadParentInstanceId(
        uint deviceInstance)
    {
        if (NativeDeviceNotificationMethods.CmGetParent(
                out uint parent,
                deviceInstance,
                flags: 0) !=
            NativeDeviceNotificationMethods.CrSuccess)
        {
            return null;
        }

        var buffer = new char[MaximumDeviceIdCharacters];
        return NativeDeviceNotificationMethods.CmGetDeviceId(
                   parent,
                   buffer,
                   MaximumDeviceIdCharacters,
                   flags: 0) ==
               NativeDeviceNotificationMethods.CrSuccess
            ? LimitNullable(ReadNullTerminated(buffer))
            : null;
    }

    private static string ReadNullTerminated(char[] buffer)
    {
        int length = Array.IndexOf(buffer, '\0');
        return new string(
            buffer,
            startIndex: 0,
            length < 0 ? buffer.Length : length);
    }

    private static string CreateWin32ErrorCode(string operation) =>
        $"{operation}-{Marshal.GetLastWin32Error()}";

    private static string Limit(string value) =>
        value.Length <= 1024
            ? value
            : value[..1024];

    private static string? LimitNullable(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : Limit(value.Trim());
}
