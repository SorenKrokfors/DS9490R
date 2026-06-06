using System;


public sealed class DS2490OneWireMaster
{
    private readonly WinUsbDs2490Transport _transport;

    public DS2490OneWireMaster(WinUsbDs2490Transport transport)
    {
        _transport = transport;
    }

    public void Reset()
    {
        // Bekräftat från DS2490-dokumentationen/appnoten:
        // bmRequestType=0x40, bRequest=0x01, wValue=0x0C4B, wIndex=0x0001
        _transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: 0x0C4B,
            index: 0x0001);
    }

    public void MatchRom(byte[] romId)
    {
        if (romId == null || romId.Length != 8)
            throw new ArgumentException("ROM ID måste vara exakt 8 byte.", nameof(romId));

        _transport.WriteBulk(romId);

        // Match Access enligt ADI-appnoten.
        _transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: 0x0065,
            index: 0x0055);
    }

    public void SkipRom()
    {
        BlockIoWrite(new byte[] { 0xCC });
    }

    public void BlockIoWrite(byte[] data)
    {
        if (data == null || data.Length == 0)
            throw new ArgumentException("Data saknas.", nameof(data));

        _transport.WriteBulk(data);

        // Block I/O enligt ADI-appnoten:
        // wValue = 0x1075, wIndex = antal byte
        _transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: 0x1075,
            index: (ushort)data.Length);
    }

    public byte[] BlockIoExchange(byte[] txData, int rxBytes)
    {
        if (txData == null || txData.Length == 0)
            throw new ArgumentException("txData saknas.", nameof(txData));
        if (rxBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(rxBytes));

        _transport.WriteBulk(txData);

        _transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: 0x1075,
            index: (ushort)txData.Length);

        return _transport.ReadBulk(rxBytes);
    }

    public byte[] ReadRomSingleDevice()
    {
        Reset();

        // Read ROM 0x33 fungerar bara när exakt en enhet sitter på bussen.
        BlockIoWrite(new byte[] { 0x33 });
        return _transport.ReadBulk(8);
    }

    public IReadOnlyList<byte[]> SearchRom(int maxDevicesToReturn = 16)
    {
        if (maxDevicesToReturn <= 0 || maxDevicesToReturn > 255)
            throw new ArgumentOutOfRangeException(nameof(maxDevicesToReturn));

        // DS2490 Search Access kräver 8 byte i EP2:
        // "ROM ID with which to start the search" när SM=1.
        // För första sökningen börjar vi med 00..00.
        byte[] startRom = new byte[8];
        _transport.WriteBulk(startRom);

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
        ushort wValue = 0x42F5;
        ushort wIndex = (ushort)((maxDevicesToReturn << 8) | 0x00F0);

        Reset();

        _transport.ControlTransfer(
            requestType: 0x40,
            request: 0x01,
            value: wValue,
            index: wIndex);

        // EP3 returnerar ROM-ID:n i block om 8 byte.
        // Om fler än maxDevicesToReturn finns och RTS=1 kan ytterligare 8 byte
        // discrepancy-info komma sist.
        byte[] raw = _transport.ReadBulk(maxDevicesToReturn * 8 + 8);

        if (raw.Length == 0)
            return Array.Empty<byte[]>();

        int romBytes = raw.Length;

        // Om vi fått max*8 + 8 eller annat icke-multipelupplägg där sista blocket
        // sannolikt är discrepancy-info, kasta sista 8 byte.
        if (romBytes >= 8 && (romBytes % 8) == 0)
        {
            // Heuristik:
            // om vi exakt fyllde max*8 + 8 så antar vi att sista blocket är discrepancy.
            if (romBytes == (maxDevicesToReturn * 8 + 8))
                romBytes -= 8;
        }
        else
        {
            // trimma ned till hela ROM-block
            romBytes -= romBytes % 8;
        }

        var result = new List<byte[]>();
        for (int i = 0; i < romBytes; i += 8)
        {
            byte[] rom = new byte[8];
            Buffer.BlockCopy(raw, i, rom, 0, 8);
            result.Add(rom);
        }

        return result;
    }
}
