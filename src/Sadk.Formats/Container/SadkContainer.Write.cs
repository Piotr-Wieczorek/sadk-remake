using System.Buffers.Binary;

namespace Sadk.Formats.Container;

public static partial class SadkContainer
{
    /// <summary>
    /// A container for <paramref name="plain"/> under the file name <paramref name="fileName"/>, which the client's reader
    /// (<c>NBase::gDecryptData</c> S 006e6660) and <see cref="Decrypt(ReadOnlySpan{byte}, string)"/> accept: the 20-byte header (version, <c>sadk</c>, the
    /// CRC-32 of the plaintext, the CRC-32 of the file key, the plaintext size), then the LZSS-packed, scrambled payload
    /// (<c>FileCrypt_PackAndEncrypt</c> S 006ee8e0; asset-formats.md §1). The key depends on the name: a <c>.aav</c> or
    /// <c>.s2m</c> keeps the base key and can be renamed. Unlike the original's writer the plaintext is not padded to the
    /// memory stream's capacity (the reader never reaches the padding, save-format.md §2.5).
    /// </summary>
    public static byte[] Encrypt(ReadOnlySpan<byte> plain, string fileName) => Encrypt(plain, fileName, ContainerGame.Adk);

    /// <summary>
    /// A container of <paramref name="game"/> for <paramref name="plain"/>: <see cref="Encrypt(ReadOnlySpan{byte}, string)"/> with
    /// the game's tag and base key (<see cref="ContainerGame"/>), which <see cref="Decrypt(ReadOnlySpan{byte}, string, ContainerGame)"/>
    /// reads back.
    /// </summary>
    public static byte[] Encrypt(ReadOnlySpan<byte> plain, string fileName, ContainerGame game)
    {
        var key = FileKey(fileName, game);
        var payload = LzssEncode(plain);
        XorScramble(payload, key);
        var blob = new byte[20 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(blob, Version);
        game.TagBytes.CopyTo(blob.AsSpan(4));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(8), Crc32.Compute(plain));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(12), Crc32.Compute(key));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(16), (uint)plain.Length);
        payload.CopyTo(blob, 20);
        return blob;
    }

    /// <summary>
    /// An LZSS stream that <c>Lzss_Decode</c> S 007630a0 reads (Okumura: a 1024-byte ring pre-filled with spaces, the write
    /// position starting at 0x3f0, matches of 3 to 18 bytes as a 10-bit ring position and a 4-bit length). The matches are
    /// found through hash chains over three bytes in the window of the last 1024 bytes written; the ring's initial spaces are
    /// not used as a match source. Any valid stream decodes to the same bytes; how well this one packs is the remake's own.
    /// </summary>
    static byte[] LzssEncode(ReadOnlySpan<byte> src)
    {
        const int Ring = 1024, MaxLen = 18, MinLen = 3, MaxChain = 64;
        var output = new List<byte>(src.Length / 2 + 16);
        var head = new int[1 << 15];
        Array.Fill(head, -1);
        var prev = new int[src.Length];
        int flagsAt = -1, bit = 8;

        static int Hash(ReadOnlySpan<byte> s, int i) => ((s[i] << 10) ^ (s[i + 1] << 5) ^ s[i + 2]) & 0x7FFF;

        void Insert(ReadOnlySpan<byte> s, int i)
        {
            if (i + MinLen > s.Length) return;
            int h = Hash(s, i);
            prev[i] = head[h];
            head[h] = i;
        }

        int i = 0;
        while (i < src.Length)
        {
            if (bit == 8)
            {
                flagsAt = output.Count;
                output.Add(0);
                bit = 0;
            }
            int bestLen = 0, bestPos = 0;
            if (i + MinLen <= src.Length)
            {
                int limit = Math.Min(MaxLen, src.Length - i);
                int chain = 0;
                for (int c = head[Hash(src, i)]; c >= 0 && i - c < Ring && chain < MaxChain; c = prev[c], chain++)
                {
                    int n = 0;
                    // the source may overlap the bytes being written (the decoder copies byte by byte through the ring)
                    while (n < limit && src[c + n] == src[i + n]) n++;
                    if (n > bestLen) { bestLen = n; bestPos = c; if (n == limit) break; }
                }
            }
            if (bestLen >= MinLen)
            {
                int ringPos = (0x3F0 + bestPos) & 0x3FF;
                output.Add((byte)ringPos);
                output.Add((byte)(((ringPos >> 4) & 0xF0) | (bestLen - MinLen)));
                for (int k = 0; k < bestLen; k++) Insert(src, i + k);
                i += bestLen;
            }
            else
            {
                output[flagsAt] |= (byte)(1 << bit);
                output.Add(src[i]);
                Insert(src, i);
                i++;
            }
            bit++;
        }
        return output.ToArray();
    }
}
