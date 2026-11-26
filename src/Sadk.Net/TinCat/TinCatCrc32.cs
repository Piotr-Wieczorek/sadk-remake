namespace Sadk.Net.TinCat;

/// <summary>
/// TinCat CRC-32 (<c>CRC32_Compute</c> T 100342a0, <c>docs/sim/lan-and-transport.md</c> §3.3, §3.9):
/// table-driven CRC-32 with reflected polynomial <c>0xEDB88320</c>, <b>initial value 0 and no final XOR</b> [known][PROVEN].
/// <para>
/// This is NOT standard zlib/IEEE CRC-32 (which uses initial value <c>0xFFFFFFFF</c> and final XOR <c>0xFFFFFFFF</c>).
/// Sending a zlib CRC causes <c>tincat3.dll</c> to tear down the TCP connection or silently drop the UDP datagram.
/// </para>
/// </summary>
public static class TinCatCrc32
{
    static readonly uint[] Table = BuildTable();

    static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int bit = 0; bit < 8; bit++)
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            table[i] = c;
        }
        return table;
    }

    /// <summary>
    /// Computes the TinCat CRC-32 of <paramref name="data"/> (init 0, no final inversion).
    /// </summary>
    public static uint Compute(ReadOnlySpan<byte> data) => Update(0u, data);

    /// <summary>
    /// Continues a TinCat CRC-32 over <paramref name="data"/> starting from <paramref name="crc"/>.
    /// </summary>
    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        var table = Table;
        foreach (byte b in data)
            crc = (crc >> 8) ^ table[(crc ^ b) & 0xFF];
        return crc;
    }
}
