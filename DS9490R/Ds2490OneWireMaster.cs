using System.ComponentModel;

namespace DS9490R;

public sealed class Ds2490OneWireMaster(WinUsbDs2490Transport transport)
{
    private const byte BulkInPipeId = 0x83;
    private const byte InterruptInPipeId = 0x81;
    private const uint CommandPipeTimeoutMs = 500;
    private const ushort CommIm = 0x0001;
    private const ushort CommSm = 0x0008;
    private const ushort CommRts = 0x4000;
    private const ushort CommF = 0x0800;
    private const ushort CommIcp = 0x0200;
    private const ushort CommRst = 0x0100;
    private const ushort Comm1WireReset = 0x0042;
    private const ushort CommMatchAccess = 0x0064;
    private const ushort CommByteIo = 0x0052;
    private const ushort CommBlockIo = 0x0074;
    private const ushort CommSearchAccess = 0x00F4;
    private const ushort SpeedNormal = 0x0000;
    private const ushort SearchRomCommand = 0x00F0;
    private const ushort MatchRomCommand = 0x0055;
    private const byte StatusIdle = 0x20;
    private const byte StatusHalt = 0x10;
    private const int StatusHeaderLength = 16;

    public byte[]? LastResetStatus { get; private set; }
    public byte[]? LastMatchRomStatus { get; private set; }
    public byte[]? LastBlockIoStatus { get; private set; }
    public byte[]? LastSearchRomStatus { get; private set; }

    public void Reset()
    {
        transport.SetPipeTimeout(InterruptInPipeId, CommandPipeTimeoutMs);

        transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: (ushort)(Comm1WireReset | CommIm),
            index: SpeedNormal);

        LastResetStatus = WaitForCommandCompletion("Reset");
    }

    public void MatchRom(byte[] romId)
    {
        if (romId == null || romId.Length != 8)
            throw new ArgumentException("ROM ID måste vara exakt 8 byte.", nameof(romId));

        transport.SetPipeTimeout(InterruptInPipeId, CommandPipeTimeoutMs);

        transport.WriteBulk(romId);

        // Match Access enligt ADI-appnoten.
        transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: (ushort)(CommMatchAccess | CommIm | CommRst),
            index: MatchRomCommand);

        LastMatchRomStatus = WaitForCommandCompletion("Match ROM");
    }

    public void SkipRom()
    {
        WriteByte(0xCC);
    }

    public void BlockIoWrite(byte[] data)
    {
        WriteBlock(data);
    }

    public byte WriteByte(byte value)
    {
        transport.SetPipeTimeout(InterruptInPipeId, CommandPipeTimeoutMs);
        transport.SetPipeTimeout(BulkInPipeId, CommandPipeTimeoutMs);

        transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: (ushort)(CommByteIo | CommIm),
            index: value);

        LastBlockIoStatus = WaitForCommandCompletion("Byte I/O");
        var rx = transport.ReadBulkExact(1);
        return rx[0];
    }

    public byte ReadByte()
    {
        return WriteByte(0xFF);
    }

    public byte[] ReadBlock(int length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (length == 0)
            return [];

        transport.SetPipeTimeout(InterruptInPipeId, CommandPipeTimeoutMs);
        transport.SetPipeTimeout(BulkInPipeId, CommandPipeTimeoutMs);

        var tx = new byte[length];
        Array.Fill(tx, (byte)0xFF);
        transport.WriteBulk(tx);

        transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: (ushort)(CommBlockIo | CommIm),
            index: (ushort)length);

        LastBlockIoStatus = WaitForCommandCompletion("Block I/O");
        return transport.ReadBulkExact(length);
    }

    public byte[] WriteBlock(byte[] data)
    {
        if (data == null || data.Length == 0)
            throw new ArgumentException("Data saknas.", nameof(data));

        transport.SetPipeTimeout(InterruptInPipeId, CommandPipeTimeoutMs);
        transport.SetPipeTimeout(BulkInPipeId, CommandPipeTimeoutMs);

        transport.WriteBulk(data);
        transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: (ushort)(CommBlockIo | CommIm),
            index: (ushort)data.Length);

        LastBlockIoStatus = WaitForCommandCompletion("Block I/O");
        return transport.ReadBulkExact(data.Length);
    }

    public byte[] BlockIoExchange(byte[] txData, int rxBytes)
    {
        if (txData == null || txData.Length == 0)
            throw new ArgumentException("txData saknas.", nameof(txData));
        if (rxBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(rxBytes));

        if (rxBytes == 0)
        {
            WriteBlock(txData);
            return [];
        }

        transport.SetPipeTimeout(InterruptInPipeId, CommandPipeTimeoutMs);
        transport.SetPipeTimeout(BulkInPipeId, CommandPipeTimeoutMs);

        transport.WriteBulk(txData);

        transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: (ushort)(CommBlockIo | CommIm),
            index: (ushort)txData.Length);

        LastBlockIoStatus = WaitForCommandCompletion("Block I/O");

        return transport.ReadBulkExact(rxBytes);
    }

    public byte[] ReadRomSingleDeviceRaw()
    {
        Reset();
        WriteByte(0x33);
        return ReadBlock(8);
    }

    public byte[] ReadRomSingleDevice()
    {
        var rx = ReadRomSingleDeviceRaw();

        if (rx.Length < 8)
            throw new InvalidOperationException($"För kort svar från Read ROM: {rx.Length} byte.");

        if (TryExtractValidRom(rx, out var rom))
            return rom;

        throw new InvalidOperationException($"Ogiltigt ROM-svar från Read ROM: {Convert.ToHexString(rx)}");
    }

    public IReadOnlyList<byte[]> SearchRom(int maxDevicesToReturn = 16)
    {
        if (maxDevicesToReturn <= 0 || maxDevicesToReturn > 255)
            throw new ArgumentOutOfRangeException(nameof(maxDevicesToReturn));

        transport.SetPipeTimeout(InterruptInPipeId, CommandPipeTimeoutMs);
        transport.SetPipeTimeout(BulkInPipeId, CommandPipeTimeoutMs);

        // DS2490 Search Access kräver 8 byte i EP2:
        // "ROM ID with which to start the search" när SM=1.
        // För första sökningen börjar vi med 00..00.
        var startRom = new byte[8];
        transport.WriteBulk(startRom);

        // SEARCH ACCESS från DS2490-datasheeten:
        // byte2: 0 RTS 0 0 F NTF ICP RST
        // byte1: 1 1 1 1 SM 1 0 IM
        //
        // Här väljer vi:
        // RTS=1  -> discrepancy info om fler enheter finns än gränsen
        // F=0    -> ingen flush-on-error
        // NTF=0  -> ingen notifiering/resultat behövs just nu
        // ICP=1  -> vi skippar result-register-data och läser EP3-data direkt
        // RST=0  -> vi gör reset separat
        // SM=1   -> faktisk sökning
        // IM=1   -> omedelbar exekvering
        //
        // => high byte = 0b01000010 = 0x42
        // => low  byte = 0b11110101 = 0xF5
        // => wValue    = 0x42F5
        //
        // wIndex:
        // high byte = antal enheter att hitta i denna körning
        // low  byte = 0xF0 (Search ROM)
        ushort wValue = (ushort)(CommSearchAccess | CommIm | CommRst | CommSm | CommF | CommRts);
        var wIndex = (ushort)((maxDevicesToReturn << 8) | SearchRomCommand);

        Reset();

        transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: wValue,
            index: wIndex);

        var raw = new List<byte>();
        byte[] status;

        do
        {
            try
            {
                status = transport.ReadInterrupt();
            }
            catch (Win32Exception ex) when (IsTimeout(ex))
            {
                return [];
            }

            LastSearchRomStatus = status;

            if (status.Length > 13 && status[13] > 0)
            {
                var chunkLength = Math.Min(status[13], (byte)(maxDevicesToReturn * 8 + 8 - raw.Count));
                if (chunkLength > 0)
                    raw.AddRange(transport.ReadBulk(chunkLength));
            }
        }
        while (status.Length > 8 && (status[8] & (StatusIdle | StatusHalt)) == 0);

        if (raw.Count == 0)
            return [];

        var result = ExtractValidRoms([.. raw], maxDevicesToReturn);
        if (result.Count > 0)
            return result;

        if (result.Count == 0)
        {
            try
            {
                result.Add(ReadRomSingleDevice());
            }
            catch
            {
            }
        }

        return result;
    }

    private byte[] WaitForCommandCompletion(string operation)
    {
        try
        {
            return transport.ReadInterrupt();
        }
        catch (Win32Exception ex) when (IsTimeout(ex))
        {
            throw new TimeoutException($"DS2490 returnerade ingen status för {operation} innan timeout.", ex);
        }
    }

    private static bool IsTimeout(Win32Exception ex)
    {
        // vanlig Win32-timeout
        return ex.NativeErrorCode == 121;
    }

    private static List<byte[]> ExtractValidRoms(byte[] raw, int maxDevicesToReturn)
    {
        var result = new List<byte[]>();

        for (var i = 0; i <= raw.Length - 8 && result.Count < maxDevicesToReturn; i++)
        {
            var candidate = raw[i..(i + 8)];
            if (!IsValidDallasRom(candidate))
                continue;

            if (result.Any(existing => existing.AsSpan().SequenceEqual(candidate)))
                continue;

            result.Add(candidate);
        }

        return result;
    }

    private static bool TryExtractValidRom(byte[] raw, out byte[] rom)
    {
        for (var i = 0; i <= raw.Length - 8; i++)
        {
            var candidate = raw[i..(i + 8)];
            if (!IsValidDallasRom(candidate))
                continue;

            rom = candidate;
            return true;
        }

        rom = [];
        return false;
    }

    private static bool IsValidDallasRom(byte[] rom)
    {
        return rom.Length == 8
            && rom[0] is 0x10 or 0x22 or 0x28
            && ComputeDallasCrc8(rom, 0, 7) == rom[7];
    }

    private static byte ComputeDallasCrc8(byte[] data, int offset, int length)
    {
        byte crc = 0;

        for (var i = offset; i < offset + length; i++)
        {
            var inByte = data[i];

            for (var b = 0; b < 8; b++)
            {
                var mix = (crc ^ inByte) & 0x01;
                crc >>= 1;
                if (mix != 0)
                    crc ^= 0x8C;

                inByte >>= 1;
            }
        }

        return crc;
    }

}


