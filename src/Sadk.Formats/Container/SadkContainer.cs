using System.Buffers.Binary;
using System.Text;

namespace Sadk.Formats.Container;

/// <summary>
/// The game's encrypted data files ("sadk" containers), decrypted byte-exact to the client's reader
/// (NBase::gDecryptData S 006e6660 and its callees; sadk-resurrected/docs/asset-formats.md §1).
/// The key depends on the file's own name, so a file only decrypts under its name.
/// </summary>
public static partial class SadkContainer
{
    const uint Version = 0x06091812;
    static readonly byte[] BaseKey = Le(0xBDC28CBD, 0xF84B6730, 0xF91B9BB4, 0xF42E82F6);

    public static bool IsEncrypted(ReadOnlySpan<byte> head) =>
        head.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(head) == Version
        && head[4] == (byte)'s' && head[5] == (byte)'a' && head[6] == (byte)'d' && head[7] == (byte)'k';

    /// <summary>
    /// Plain files are returned unchanged; containers are decrypted and verified like the client does.
    /// </summary>
    public static byte[] ReadFile(string path)
    {
        var blob = File.ReadAllBytes(path);
        return IsEncrypted(blob) ? Decrypt(blob, Path.GetFileName(path)) : blob;
    }

    public static byte[] Decrypt(ReadOnlySpan<byte> blob, string fileName)
    {
        if (!IsEncrypted(blob) || blob.Length < 20) throw new InvalidDataException("not a sadk container");
        uint dataCrc = BinaryPrimitives.ReadUInt32LittleEndian(blob[8..]);
        uint keyCrc = BinaryPrimitives.ReadUInt32LittleEndian(blob[12..]);
        uint plainSize = BinaryPrimitives.ReadUInt32LittleEndian(blob[16..]);
        var key = FileKey(fileName);
        if (Crc32.Compute(key) != keyCrc) throw new InvalidDataException($"{fileName}: key crc mismatch");
        var payload = blob[20..].ToArray();
        XorScramble(payload, key);
        var plain = LzssDecode(payload);
        if (plain.Length != plainSize) throw new InvalidDataException($"{fileName}: size {plain.Length} != {plainSize}");
        if (Crc32.Compute(plain) != dataCrc) throw new InvalidDataException($"{fileName}: data crc mismatch");
        return plain;
    }

    // FileCrypt_DeriveFileKey S 006eeac0: base key XOR 16 generator bytes seeded with CRC-32 of the lower-case
    // file name without folders; .s2m and .aav keep the base key.
    static byte[] FileKey(string name)
    {
        string b = name.Replace('/', '\\');
        b = b[(b.LastIndexOf('\\') + 1)..].ToLowerInvariant();
        var key = (byte[])BaseKey.Clone();
        if (b.Length > 0 && !b.EndsWith(".s2m") && !b.EndsWith(".aav"))
        {
            var rng = new ParkMiller(Crc32.Compute(Encoding.Latin1.GetBytes(b)));
            for (int i = 0; i < 16; i++) key[i] ^= (byte)rng.Next();
        }
        return key;
    }

    // FileCrypt_XorScramble S 006ee6b0: two XOR passes, symmetric.
    static void XorScramble(byte[] data, byte[] key)
    {
        int size = data.Length;
        var rng = new ParkMiller(Crc32.Compute(key));
        int streamLen = (int)(rng.Next() & 0x7F) + 0x80;
        var stream = new byte[streamLen];
        for (int i = 0; i < streamLen; i++) stream[i] = (byte)rng.Next();
        for (int i = 0; i < size; i++) data[i] ^= stream[i % streamLen];
        int tableLen = (int)(rng.Next() & 0xF) + 0x11;
        var table = new byte[tableLen];
        for (int i = 0; i < tableLen; i++) table[i] = (byte)rng.Next();
        long pos = size > 0 ? rng.Next() % (uint)size : 0;
        long step = (rng.Next() & 0x1FFF) + 0x2000;
        for (; pos < size; pos += step)
            data[pos] ^= table[(key[pos % 16] ^ pos) % tableLen];
    }

    // Lzss_Decode S 007630a0 (Okumura): 1024-byte ring of spaces, write position 0x3f0, matches of 3-18 bytes.
    static byte[] LzssDecode(byte[] src)
    {
        var ring = new byte[1024];
        Array.Fill(ring, (byte)' ');
        int r = 0x3F0, i = 0, n = src.Length;
        uint flags = 0;
        var output = new List<byte>(src.Length * 2);
        while (true)
        {
            flags >>= 1;
            if ((flags & 0x100) == 0)
            {
                if (i >= n) break;
                flags = src[i++] | 0xFF00u;
            }
            if ((flags & 1) != 0)
            {
                if (i >= n) break;
                byte c = src[i++];
                output.Add(c); ring[r] = c; r = (r + 1) & 0x3FF;
            }
            else
            {
                if (i + 1 >= n) break;
                int p = src[i] | ((src[i + 1] & 0xF0) << 4);
                int len = (src[i + 1] & 0x0F) + 3;
                i += 2;
                for (int k = 0; k < len; k++)
                {
                    byte c = ring[(p + k) & 0x3FF];
                    output.Add(c); ring[r] = c; r = (r + 1) & 0x3FF;
                }
            }
        }
        return output.ToArray();
    }

    static byte[] Le(params uint[] words)
    {
        var b = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i * 4), words[i]);
        return b;
    }
}

/// <summary>
/// ai::math::RandomGenerator (SetSeed S 006ec2a0 with its seed bit-balancing, Rng_ParkMillerNext S 006ec350).
/// </summary>
public sealed class ParkMiller
{
    static readonly int[] SeedBitOrder =
        { 12, 23, 10, 25, 8, 27, 6, 29, 4, 30, 1, 22, 9, 13, 21, 0, 17, 26, 5, 15, 18, 28, 11, 2, 14, 3, 24, 7, 19, 16, 20, 31 };
    uint state;

    public ParkMiller(uint seed)
    {
        uint s = seed & 0x7FFFFFFF;
        int bits = 0;
        for (int i = 0; i < 31; i++) if (((s >> i) & 1) != 0) bits++;
        if (bits < 8) for (int i = 0; i < 8 - bits; i++) s |= 1u << SeedBitOrder[i];
        if (bits > 24) for (int i = 0; i < 32 - bits; i++) s &= ~(1u << SeedBitOrder[i]);
        state = (s & 0x7FFFFFFF) != 0 ? s & 0x7FFFFFFF : 1;
    }

    public uint Next()
    {
        uint st = state;
        uint hi = (st >> 16) * 16807;
        uint n = (st & 0xFFFF) * 16807 + ((hi & 0x7FFF) << 16);
        if (n > 0x7FFFFFFF) n = (n & 0x7FFFFFFF) + 1;
        n += hi >> 15;
        if (n > 0x7FFFFFFF) n = (n & 0x7FFFFFFF) + 1;
        state = n;
        return n;
    }
}

/// <summary>
/// zlib CRC-32 (crc32 S 007627c0).
/// </summary>
public static class Crc32
{
    static readonly uint[] Table = Build();

    static uint[] Build()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    public static uint Compute(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }
}
