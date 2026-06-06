namespace DS9490R;

using System;

public sealed class Ds18x20Device
{
    private readonly Ds2490OneWireMaster _bus;
    private readonly byte[] _romId;

    public Ds18x20Device(Ds2490OneWireMaster bus, byte[] romId)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));

        if (romId is not { Length: 8 })
            throw new ArgumentException("ROM ID måste vara exakt 8 byte.", nameof(romId));

        _romId = (byte[])romId.Clone();
    }

    public byte[] RomId => (byte[])_romId.Clone();

    public double ReadTemperatureC()
    {
        StartConversion();
        Thread.Sleep(800);
        var scratchpad = ReadScratchpad();

        ValidateScratchpadCrc(scratchpad);

        var familyCode = _romId[0];

        return familyCode switch
        {
            0x10 => DecodeDs18s20Temperature(scratchpad), // DS18S20 / äldre DS1820-familj
            0x28 => DecodeDs18b20Temperature(scratchpad), // DS18B20
            0x22 => DecodeDs18b20Temperature(scratchpad), // DS1822
            _ => DecodeDs18b20Temperature(scratchpad)
        };
    }

    public void StartConversion()
    {
        _bus.Reset();
        _bus.MatchRom(_romId);

        // 0x44 = Convert T
        _bus.WriteByte(0x44);
    }

    public byte[] ReadScratchpad()
    {
        _bus.Reset();
        _bus.MatchRom(_romId);

        // 0xBE = Read Scratchpad
        _bus.WriteByte(0xBE);
        return _bus.ReadBlock(9);
    }

    private static double DecodeDs18b20Temperature(byte[] scratchpad)
    {
        var raw = (short)((scratchpad[1] << 8) | scratchpad[0]);
        return raw / 16.0;
    }

    private static double DecodeDs18s20Temperature(byte[] scratchpad)
    {
        // Grundformeln för DS18S20:
        // temp_read / 2, med möjlighet till finare upplösning via COUNT_REMAIN och COUNT_PER_C.
        var raw = (short)((scratchpad[1] << 8) | scratchpad[0]);

        var temp = raw / 2.0;

        var countRemain = scratchpad[6];
        var countPerC = scratchpad[7];

        if (countPerC != 0)
        {
            temp = Math.Truncate(temp) - 0.25 + ((double)(countPerC - countRemain) / countPerC);
        }

        return temp;
    }

    private static void ValidateScratchpadCrc(byte[] scratchpad)
    {
        if (scratchpad.Length != 9)
            throw new ArgumentException("Scratchpad måste vara exakt 9 byte.", nameof(scratchpad));

        var crc = ComputeDallasCrc8(scratchpad, 0, 8);
        if (crc != scratchpad[8])
            throw new InvalidOperationException(
                $"CRC-fel i scratchpad. Beräknad=0x{crc:X2}, mottagen=0x{scratchpad[8]:X2}.");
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
