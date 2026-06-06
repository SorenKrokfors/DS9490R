using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DS9490R;

public static class UsbPathFinder
{
    public static string? FindFirstMatchingUsbDevicePath(Guid interfaceGuid, string match)
    {
        var guid = interfaceGuid;

        var hDevInfo = NativeMethods.SetupDiGetClassDevs(
            ref guid,
            IntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);

        if (hDevInfo == NativeMethods.INVALID_HANDLE_VALUE)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "SetupDiGetClassDevs misslyckades.");

        try
        {
            uint index = 0;
            while (true)
            {
                var ifData = new SP_DEVICE_INTERFACE_DATA
                {
                    cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
                };

                var ok = NativeMethods.SetupDiEnumDeviceInterfaces(
                    hDevInfo,
                    IntPtr.Zero,
                    ref guid,
                    index,
                    ref ifData);

                if (!ok)
                {
                    var err = Marshal.GetLastWin32Error();
                    if (err == NativeMethods.ERROR_NO_MORE_ITEMS)
                        return null;

                    throw new Win32Exception(err, $"SetupDiEnumDeviceInterfaces misslyckades vid index {index}.");
                }

                index++;

                var path = GetDevicePath(hDevInfo, ifData);
                if (path.IndexOf(match, StringComparison.OrdinalIgnoreCase) >= 0)
                    return path;
            }
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(hDevInfo);
        }
    }

    private static string GetDevicePath(IntPtr hDevInfo, SP_DEVICE_INTERFACE_DATA ifData)
    {
        var ok = NativeMethods.SetupDiGetDeviceInterfaceDetail(
            hDevInfo,
            ref ifData,
            IntPtr.Zero,
            0,
            out var requiredSize,
            IntPtr.Zero);

        var err = Marshal.GetLastWin32Error();
        if (!ok && err != NativeMethods.ERROR_INSUFFICIENT_BUFFER)
            throw new Win32Exception(err, "SetupDiGetDeviceInterfaceDetail(size query) misslyckades.");

        var buffer = Marshal.AllocHGlobal(requiredSize);
        try
        {
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);

            ok = NativeMethods.SetupDiGetDeviceInterfaceDetail(
                hDevInfo,
                ref ifData,
                buffer,
                requiredSize,
                out _,
                IntPtr.Zero);

            if (!ok)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SetupDiGetDeviceInterfaceDetail misslyckades.");

            var pDevicePath = buffer + 4;
            return Marshal.PtrToStringUni(pDevicePath) ?? string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}

