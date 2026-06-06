using System;

public sealed class WinUsbDs2490Device : IDisposable
{
    private readonly string _devicePath;
    private SafeFileHandle? _fileHandle;
    private IntPtr _winUsbHandle;

    public WinUsbDs2490Device(string devicePath)
    {
        _devicePath = devicePath;
    }

    public void Open()
    {
        _fileHandle = NativeMethods.CreateFile(
            _devicePath,
            NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
            NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
            IntPtr.Zero,
            NativeMethods.OPEN_EXISTING,
            NativeMethods.FILE_ATTRIBUTE_NORMAL | NativeMethods.FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (_fileHandle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateFile misslyckades.");

        if (!NativeMethods.WinUsb_Initialize(_fileHandle, out _winUsbHandle))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_Initialize misslyckades.");
    }

    public USB_INTERFACE_DESCRIPTOR GetInterfaceDescriptor(byte altSetting = 0)
    {
        EnsureOpen();

        if (!NativeMethods.WinUsb_QueryInterfaceSettings(_winUsbHandle, altSetting, out USB_INTERFACE_DESCRIPTOR desc))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_QueryInterfaceSettings misslyckades.");

        return desc;
    }

    public IReadOnlyList<WINUSB_PIPE_INFORMATION> GetPipes(byte altSetting = 0)
    {
        EnsureOpen();

        var iface = GetInterfaceDescriptor(altSetting);
        var result = new List<WINUSB_PIPE_INFORMATION>();

        for (byte i = 0; i < iface.bNumEndpoints; i++)
        {
            if (!NativeMethods.WinUsb_QueryPipe(_winUsbHandle, altSetting, i, out WINUSB_PIPE_INFORMATION pipe))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"WinUsb_QueryPipe misslyckades för index {i}.");

            result.Add(pipe);
        }

        return result;
    }

    //public void OneWireReset()
    //{
    //    EnsureOpen();

    //    // DS2490 reset-sekvens
    //    // bmRequestType = 0x40
    //    // bRequest      = 0x01
    //    // wValue        = 0x0C4B
    //    // wIndex        = 0x0001
    //    var setup = new WINUSB_SETUP_PACKET
    //    {
    //        RequestType = 0x40,
    //        Request = 0x01,
    //        Value = 0x0C4B,
    //        Index = 0x0001,
    //        Length = 0
    //    };

    //    if (!NativeMethods.WinUsb_ControlTransfer(
    //            _winUsbHandle,
    //            setup,
    //            IntPtr.Zero,
    //            0,
    //            out uint transferred,
    //            IntPtr.Zero))
    //    {
    //        throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_ControlTransfer (reset) misslyckades.");
    //    }

    //    Console.WriteLine($"Control transfer OK, transferred={transferred}");
    //}

    private void EnsureOpen()
    {
        if (_fileHandle is null || _fileHandle.IsInvalid || _winUsbHandle == IntPtr.Zero)
            throw new InvalidOperationException("Enheten är inte öppnad.");
    }

    public void WriteBulk(ReadOnlySpan<byte> data, byte pipeId = 0x02)
    {
        EnsureOpen();

        byte[] buffer = data.ToArray();

        if (!NativeMethods.WinUsb_WritePipe(
                _winUsbHandle,
                pipeId,
                buffer,
                (uint)buffer.Length,
                out uint written,
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_WritePipe misslyckades.");
        }

        if (written != buffer.Length)
            throw new InvalidOperationException($"Skrev {written} byte, förväntade {buffer.Length}.");
    }

    public byte[] ReadBulk(int length, byte pipeId = 0x83)
    {
        EnsureOpen();

        byte[] buffer = new byte[length];

        if (!NativeMethods.WinUsb_ReadPipe(
                _winUsbHandle,
                pipeId,
                buffer,
                (uint)buffer.Length,
                out uint read,
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_ReadPipe misslyckades.");
        }

        if (read != length)
            Array.Resize(ref buffer, (int)read);

        return buffer;
    }

    public byte[] ReadInterrupt(int length = 32, byte pipeId = 0x81)
    {
        EnsureOpen();

        byte[] buffer = new byte[length];

        if (!NativeMethods.WinUsb_ReadPipe(
                _winUsbHandle,
                pipeId,
                buffer,
                (uint)buffer.Length,
                out uint read,
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Interrupt read misslyckades.");
        }

        if (read != length)
            Array.Resize(ref buffer, (int)read);

        return buffer;
    }

    public void MatchRom(byte[] romId)
    {
        if (romId == null || romId.Length != 8)
            throw new ArgumentException("ROM ID måste vara exakt 8 byte.", nameof(romId));

        WriteBulk(romId, 0x02);

        var setup = new WINUSB_SETUP_PACKET
        {
            RequestType = 0x40,
            Request = 0x01,
            Value = 0x0065,
            Index = 0x0055,
            Length = 0
        };

        if (!NativeMethods.WinUsb_ControlTransfer(
                _winUsbHandle,
                setup,
                IntPtr.Zero,
                0,
                out uint transferred,
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "MatchRom control transfer misslyckades.");
        }
    }



    public void Dispose()
    {
        if (_winUsbHandle != IntPtr.Zero)
        {
            NativeMethods.WinUsb_Free(_winUsbHandle);
            _winUsbHandle = IntPtr.Zero;
        }

        _fileHandle?.Dispose();
        _fileHandle = null;
    }
}

public static class UsbPathFinder
{
    public static string? FindFirstMatchingUsbDevicePath(Guid interfaceGuid, string match)
    {
        Guid guid = interfaceGuid;

        IntPtr hDevInfo = NativeMethods.SetupDiGetClassDevs(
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
                var ifData = new SP_DEVICE_INTERFACE_DATA();
                ifData.cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>();

                bool ok = NativeMethods.SetupDiEnumDeviceInterfaces(
                    hDevInfo,
                    IntPtr.Zero,
                    ref guid,
                    index,
                    ref ifData);

                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == NativeMethods.ERROR_NO_MORE_ITEMS)
                        return null;

                    throw new Win32Exception(err, $"SetupDiEnumDeviceInterfaces misslyckades vid index {index}.");
                }

                index++;

                string path = GetDevicePath(hDevInfo, ifData);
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
        bool ok = NativeMethods.SetupDiGetDeviceInterfaceDetail(
            hDevInfo,
            ref ifData,
            IntPtr.Zero,
            0,
            out int requiredSize,
            IntPtr.Zero);

        int err = Marshal.GetLastWin32Error();
        if (!ok && err != NativeMethods.ERROR_INSUFFICIENT_BUFFER)
            throw new Win32Exception(err, "SetupDiGetDeviceInterfaceDetail(size query) misslyckades.");

        IntPtr buffer = Marshal.AllocHGlobal(requiredSize);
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

            IntPtr pDevicePath = buffer + 4;
            return Marshal.PtrToStringUni(pDevicePath) ?? string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}

internal static class NativeMethods
{
    public static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    public const uint GENERIC_READ = 0x80000000;
    public const uint GENERIC_WRITE = 0x40000000;
    public const uint FILE_SHARE_READ = 0x00000001;
    public const uint FILE_SHARE_WRITE = 0x00000002;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    public const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    public const uint DIGCF_PRESENT = 0x00000002;
    public const uint DIGCF_DEVICEINTERFACE = 0x00000010;

    public const int ERROR_NO_MORE_ITEMS = 259;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_Initialize(
        SafeFileHandle DeviceHandle,
        out IntPtr InterfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_Free(
        IntPtr InterfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_QueryInterfaceSettings(
        IntPtr InterfaceHandle,
        byte AlternateInterfaceNumber,
        out USB_INTERFACE_DESCRIPTOR UsbAltInterfaceDescriptor);

    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_QueryPipe(
        IntPtr InterfaceHandle,
        byte AlternateInterfaceNumber,
        byte PipeIndex,
        out WINUSB_PIPE_INFORMATION PipeInformation);

    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_ControlTransfer(
        IntPtr InterfaceHandle,
        WINUSB_SETUP_PACKET SetupPacket,
        IntPtr Buffer,
        uint BufferLength,
        out uint LengthTransferred,
        IntPtr Overlapped);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevs(
        ref Guid ClassGuid,
        IntPtr Enumerator,
        IntPtr hwndParent,
        uint Flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr DeviceInfoSet,
        IntPtr DeviceInfoData,
        ref Guid InterfaceClassGuid,
        uint MemberIndex,
        ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr DeviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData,
        IntPtr DeviceInterfaceDetailData,
        int DeviceInterfaceDetailDataSize,
        out int RequiredSize,
        IntPtr DeviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);


    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_WritePipe(
        IntPtr InterfaceHandle,
        byte PipeID,
        byte[] Buffer,
        uint BufferLength,
        out uint LengthTransferred,
        IntPtr Overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    public static extern bool WinUsb_ReadPipe(
        IntPtr InterfaceHandle,
        byte PipeID,
        byte[] Buffer,
        uint BufferLength,
        out uint LengthTransferred,
        IntPtr Overlapped);

}

[StructLayout(LayoutKind.Sequential)]
internal struct SP_DEVICE_INTERFACE_DATA
{
    public int cbSize;
    public Guid InterfaceClassGuid;
    public int Flags;
    public IntPtr Reserved;
}

[StructLayout(LayoutKind.Sequential)]
public struct USB_INTERFACE_DESCRIPTOR
{
    public byte bLength;
    public byte bDescriptorType;
    public byte bInterfaceNumber;
    public byte bAlternateSetting;
    public byte bNumEndpoints;
    public byte bInterfaceClass;
    public byte bInterfaceSubClass;
    public byte bInterfaceProtocol;
    public byte iInterface;
}

public enum USBD_PIPE_TYPE : int
{
    UsbdPipeTypeControl,
    UsbdPipeTypeIsochronous,
    UsbdPipeTypeBulk,
    UsbdPipeTypeInterrupt
}

[StructLayout(LayoutKind.Sequential)]
public struct WINUSB_PIPE_INFORMATION
{
    public USBD_PIPE_TYPE PipeType;
    public byte PipeId;
    public ushort MaximumPacketSize;
    public byte Interval;
}

[StructLayout(LayoutKind.Sequential)]
public struct WINUSB_SETUP_PACKET
{
    public byte RequestType;
    public byte Request;
    public ushort Value;
    public ushort Index;
    public ushort Length;
}