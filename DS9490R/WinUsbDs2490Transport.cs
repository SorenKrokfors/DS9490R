using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DS9490R;

public sealed class WinUsbDs2490Transport(string devicePath) : IDisposable
{
    private readonly string _devicePath = devicePath ?? throw new ArgumentNullException(nameof(devicePath));
    private SafeFileHandle? _fileHandle;
    private IntPtr _winUsbHandle;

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
        {
            int err = Marshal.GetLastWin32Error();
            throw new Win32Exception(err, $"WinUsb_Initialize misslyckades. GetLastError={err}");
        }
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
        var pipes = new List<WINUSB_PIPE_INFORMATION>();

        for (byte i = 0; i < iface.bNumEndpoints; i++)
        {
            if (!NativeMethods.WinUsb_QueryPipe(_winUsbHandle, altSetting, i, out WINUSB_PIPE_INFORMATION pipe))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"WinUsb_QueryPipe misslyckades för index {i}.");

            pipes.Add(pipe);
        }

        return pipes;
    }

    public void SetPipeTimeout(byte pipeId, uint timeoutMs)
    {
        EnsureOpen();

        uint value = timeoutMs;

        if (!NativeMethods.WinUsb_SetPipePolicy(
                _winUsbHandle,
                pipeId,
                NativeMethods.PIPE_TRANSFER_TIMEOUT,
                (uint)sizeof(uint),
                ref value))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"SetPipeTimeout misslyckades för pipe 0x{pipeId:X2}.");
        }
    }

    public uint ControlTransfer(byte requestType, byte request, ushort value, ushort index)
    {
        EnsureOpen();

        var setup = new WINUSB_SETUP_PACKET
        {
            RequestType = requestType,
            Request = request,
            Value = value,
            Index = index,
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
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_ControlTransfer misslyckades.");
        }

        return transferred;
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

    public byte[] ReadBulk(int maxLength, byte pipeId = 0x83)
    {
        EnsureOpen();

        byte[] buffer = new byte[maxLength];

        var read = ReadPipe(pipeId, buffer, 0, buffer.Length);

        if (read == buffer.Length)
            return buffer;

        Array.Resize(ref buffer, read);
        return buffer;
    }

    public byte[] ReadBulkExact(int length, byte pipeId = 0x83)
    {
        EnsureOpen();

        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));

        byte[] buffer = new byte[length];
        var totalRead = 0;

        while (totalRead < length)
        {
            var read = ReadPipe(pipeId, buffer, totalRead, length - totalRead);
            if (read == 0)
                break;

            totalRead += read;
        }

        if (totalRead == length)
            return buffer;

        Array.Resize(ref buffer, totalRead);
        return buffer;
    }

    private int ReadPipe(byte pipeId, byte[] buffer, int offset, int length)
    {
        byte[] readBuffer;

        if (offset == 0 && length == buffer.Length)
        {
            readBuffer = buffer;
        }
        else
        {
            readBuffer = new byte[length];
        }

        if (!NativeMethods.WinUsb_ReadPipe(
                _winUsbHandle,
                pipeId,
                readBuffer,
                (uint)length,
                out uint read,
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_ReadPipe misslyckades.");
        }

        if (!ReferenceEquals(readBuffer, buffer) && read > 0)
            Array.Copy(readBuffer, 0, buffer, offset, (int)read);

        return (int)read;
    }

    public byte[] ReadInterrupt(int maxLength = 32, byte pipeId = 0x81)
    {
        EnsureOpen();

        byte[] buffer = new byte[maxLength];

        if (!NativeMethods.WinUsb_ReadPipe(
                _winUsbHandle,
                pipeId,
                buffer,
                (uint)buffer.Length,
                out uint read,
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb interrupt read misslyckades.");
        }

        if (read == buffer.Length)
            return buffer;

        Array.Resize(ref buffer, (int)read);
        return buffer;
    }

    public void DrainBulk(byte pipeId = 0x83, uint timeoutMs = 10)
    {
        DrainPipe(pipeId, timeoutMs);
    }

    public void DrainInterrupt(byte pipeId = 0x81, uint timeoutMs = 10)
    {
        DrainPipe(pipeId, timeoutMs);
    }

    private void DrainPipe(byte pipeId, uint timeoutMs)
    {
        EnsureOpen();
        SetPipeTimeout(pipeId, timeoutMs);

        var buffer = new byte[64];

        while (true)
        {
            try
            {
                var read = ReadPipe(pipeId, buffer, 0, buffer.Length);
                if (read == 0)
                    break;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 121)
            {
                break;
            }
        }
    }

    private void EnsureOpen()
    {
        if (_fileHandle is null || _fileHandle.IsInvalid || _winUsbHandle == IntPtr.Zero)
            throw new InvalidOperationException("Enheten är inte öppnad.");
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

