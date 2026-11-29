namespace Scp4Windows.Controllers;

/// <summary>
/// Standard CRC-32 (IEEE, reflected, poly 0xEDB88320). Sony Bluetooth reports carry a CRC computed over a
/// one-byte Bluetooth HID header (0xA1 for input, 0xA2 for output) followed by the report bytes.
/// </summary>
public static class Crc32
{
    public const byte InputSeed = 0xA1;
    public const byte OutputSeed = 0xA2;

    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    public static uint Compute(ReadOnlySpan<byte> data) => ~Update(0xFFFFFFFFu, data);

    public static uint Compute(byte seed, ReadOnlySpan<byte> data) =>
        ~Update(Update(0xFFFFFFFFu, [seed]), data);

    private static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data)
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    /// <summary>Checks a 78-byte Bluetooth input report whose last 4 bytes are a little-endian CRC.</summary>
    public static bool CheckInputReport(ReadOnlySpan<byte> report, int crcOffset)
    {
        if (report.Length < crcOffset + 4) return false;
        uint expected = BitConverter.ToUInt32(report.Slice(crcOffset, 4));
        return Compute(InputSeed, report[..crcOffset]) == expected;
    }

    /// <summary>Writes the CRC of report[0..crcOffset) into report[crcOffset..crcOffset+4).</summary>
    public static void SignOutputReport(Span<byte> report, int crcOffset)
    {
        uint crc = Compute(OutputSeed, report[..crcOffset]);
        BitConverter.TryWriteBytes(report.Slice(crcOffset, 4), crc);
    }
}
