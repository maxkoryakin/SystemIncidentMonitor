using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

internal static class NativeDeviceNotificationMethods
{
    internal const int ErrorInsufficientBuffer = 122;
    internal const int ErrorNoMoreItems = 259;
    internal const int DeviceInterfaceDetailPathOffset = 4;
    internal const uint DigcfPresent = 0x00000002;
    internal const uint DigcfDeviceInterface = 0x00000010;
    internal const uint SpdrpDeviceDescription = 0x00000000;
    internal const uint SpdrpHardwareId = 0x00000001;
    internal const uint SpdrpClass = 0x00000007;
    internal const uint SpdrpManufacturer = 0x0000000B;
    internal const uint SpdrpFriendlyName = 0x0000000C;
    internal const uint CrSuccess = 0;
    internal const uint CmNotifyFilterTypeDeviceInterface = 0;
    internal const int CmNotifyFilterSize = 416;
    internal const int CmNotifyFilterClassGuidOffset = 16;
    internal const int CmNotifyEventDataClassGuidOffset = 8;
    internal const int CmNotifyEventDataSymbolicLinkOffset = 24;
    internal const uint WmClose = 0x0010;
    internal const uint WmDestroy = 0x0002;
    internal const uint WmDeviceChange = 0x0219;
    internal const nuint DbtDeviceArrival = 0x8000;
    internal const nuint DbtDeviceRemoveComplete = 0x8004;
    internal const uint DbtDeviceTypeDeviceInterface = 0x00000005;
    internal const uint DeviceNotifyWindowHandle = 0;

    [DllImport(
        "setupapi.dll",
        EntryPoint = "SetupDiGetClassDevsW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    internal static extern SafeDeviceInfoSetHandle SetupDiGetClassDevs(
        ref Guid classGuid,
        string? enumerator,
        IntPtr parentWindow,
        uint flags);

    [DllImport(
        "setupapi.dll",
        EntryPoint = "SetupDiCreateDeviceInfoList",
        ExactSpelling = true,
        SetLastError = true)]
    internal static extern SafeDeviceInfoSetHandle
        SetupDiCreateDeviceInfoList(
            IntPtr classGuid,
            IntPtr parentWindow);

    [DllImport(
        "setupapi.dll",
        EntryPoint = "SetupDiEnumDeviceInterfaces",
        ExactSpelling = true,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetupDiEnumDeviceInterfaces(
        SafeDeviceInfoSetHandle deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport(
        "setupapi.dll",
        EntryPoint = "SetupDiOpenDeviceInterfaceW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetupDiOpenDeviceInterface(
        SafeDeviceInfoSetHandle deviceInfoSet,
        string devicePath,
        uint openFlags,
        ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport(
        "setupapi.dll",
        EntryPoint = "SetupDiGetDeviceInterfaceDetailW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetupDiGetDeviceInterfaceDetail(
        SafeDeviceInfoSetHandle deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        ref SpDevInfoData deviceInfoData);

    [DllImport(
        "setupapi.dll",
        EntryPoint = "SetupDiGetDeviceInstanceIdW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetupDiGetDeviceInstanceId(
        SafeDeviceInfoSetHandle deviceInfoSet,
        ref SpDevInfoData deviceInfoData,
        [Out] char[] deviceInstanceId,
        uint deviceInstanceIdSize,
        out uint requiredSize);

    [DllImport(
        "setupapi.dll",
        EntryPoint = "SetupDiGetDeviceRegistryPropertyW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetupDiGetDeviceRegistryProperty(
        SafeDeviceInfoSetHandle deviceInfoSet,
        ref SpDevInfoData deviceInfoData,
        uint property,
        out uint propertyRegistryDataType,
        byte[] propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize);

    [DllImport(
        "setupapi.dll",
        EntryPoint = "SetupDiDestroyDeviceInfoList",
        ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetupDiDestroyDeviceInfoList(
        IntPtr deviceInfoSet);

    [DllImport(
        "cfgmgr32.dll",
        EntryPoint = "CM_Get_Parent",
        ExactSpelling = true)]
    internal static extern uint CmGetParent(
        out uint parentDeviceInstance,
        uint deviceInstance,
        uint flags);

    [DllImport(
        "cfgmgr32.dll",
        EntryPoint = "CM_Get_Device_IDW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true)]
    internal static extern uint CmGetDeviceId(
        uint deviceInstance,
        [Out] char[] buffer,
        uint bufferLength,
        uint flags);

    [DllImport(
        "cfgmgr32.dll",
        EntryPoint = "CM_Register_Notification",
        ExactSpelling = true)]
    internal static extern uint CmRegisterNotification(
        IntPtr filter,
        IntPtr context,
        CmNotificationCallback callback,
        out IntPtr notificationContext);

    [DllImport(
        "cfgmgr32.dll",
        EntryPoint = "CM_Unregister_Notification",
        ExactSpelling = true)]
    internal static extern uint CmUnregisterNotification(
        IntPtr notificationContext);

    [DllImport(
        "user32.dll",
        EntryPoint = "RegisterClassW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    internal static extern ushort RegisterClass(
        ref WindowClass windowClass);

    [DllImport(
        "user32.dll",
        EntryPoint = "UnregisterClassW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterClass(
        string className,
        IntPtr instance);

    [DllImport(
        "user32.dll",
        EntryPoint = "CreateWindowExW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    internal static extern IntPtr CreateWindowEx(
        uint extendedStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr parameter);

    [DllImport(
        "user32.dll",
        EntryPoint = "DestroyWindow",
        ExactSpelling = true,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyWindow(IntPtr window);

    [DllImport(
        "user32.dll",
        EntryPoint = "DefWindowProcW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true)]
    internal static extern IntPtr DefWindowProc(
        IntPtr window,
        uint message,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport(
        "user32.dll",
        EntryPoint = "GetMessageW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    internal static extern int GetMessage(
        out NativeMessage message,
        IntPtr window,
        uint messageFilterMinimum,
        uint messageFilterMaximum);

    [DllImport(
        "user32.dll",
        EntryPoint = "TranslateMessage",
        ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool TranslateMessage(
        ref NativeMessage message);

    [DllImport(
        "user32.dll",
        EntryPoint = "DispatchMessageW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true)]
    internal static extern IntPtr DispatchMessage(
        ref NativeMessage message);

    [DllImport(
        "user32.dll",
        EntryPoint = "PostMessageW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool PostMessage(
        IntPtr window,
        uint message,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport(
        "user32.dll",
        EntryPoint = "PostQuitMessage",
        ExactSpelling = true)]
    internal static extern void PostQuitMessage(int exitCode);

    [DllImport(
        "user32.dll",
        EntryPoint = "RegisterDeviceNotificationW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    internal static extern IntPtr RegisterDeviceNotification(
        IntPtr recipient,
        IntPtr notificationFilter,
        uint flags);

    [DllImport(
        "user32.dll",
        EntryPoint = "UnregisterDeviceNotification",
        ExactSpelling = true,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterDeviceNotification(
        IntPtr notificationHandle);

    [DllImport(
        "kernel32.dll",
        EntryPoint = "GetModuleHandleW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true,
        SetLastError = true)]
    internal static extern IntPtr GetModuleHandle(string? moduleName);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate uint CmNotificationCallback(
        IntPtr notification,
        IntPtr context,
        uint action,
        IntPtr eventData,
        uint eventDataSize);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate IntPtr WindowProcedure(
        IntPtr window,
        uint message,
        IntPtr wParam,
        IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    internal struct SpDeviceInterfaceData
    {
        internal uint Size;
        internal Guid InterfaceClassGuid;
        internal uint Flags;
        internal UIntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SpDevInfoData
    {
        internal uint Size;
        internal Guid ClassGuid;
        internal uint DeviceInstance;
        internal UIntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WindowClass
    {
        internal uint Style;
        internal WindowProcedure WindowProcedure;
        internal int ClassExtraBytes;
        internal int WindowExtraBytes;
        internal IntPtr Instance;
        internal IntPtr Icon;
        internal IntPtr Cursor;
        internal IntPtr Background;
        internal string? MenuName;
        internal string ClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeMessage
    {
        internal IntPtr Window;
        internal uint Message;
        internal UIntPtr WParam;
        internal IntPtr LParam;
        internal uint Time;
        internal NativePoint Point;
        internal uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint
    {
        internal int X;
        internal int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceBroadcastInterface
    {
        internal uint Size;
        internal uint DeviceType;
        internal uint Reserved;
        internal Guid ClassGuid;
        internal char Name;
    }
}

internal sealed class SafeDeviceInfoSetHandle :
    SafeHandleMinusOneIsInvalid
{
    internal SafeDeviceInfoSetHandle()
        : base(ownsHandle: true)
    {
    }

    protected override bool ReleaseHandle() =>
        NativeDeviceNotificationMethods
            .SetupDiDestroyDeviceInfoList(handle);
}
