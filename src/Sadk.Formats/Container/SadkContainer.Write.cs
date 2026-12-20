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
        // the payload is packed behind the header's room, so the container is the packer's buffer cut to its length
        var (blob, length) = LzssEncode(plain, HeaderBytes);
        XorScramble(blob.AsSpan(HeaderBytes, length - HeaderBytes), key);
        BinaryPrimitives.WriteUInt32LittleEndian(blob, Version);
        game.TagBytes.CopyTo(blob.AsSpan(4));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(8), Crc32.Compute(plain));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(12), Crc32.Compute(key));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(16), (uint)plain.Length);
        return blob.Length == length ? blob : blob.AsSpan(0, length).ToArray();
    }

    // the container's header: version, tag, the plaintext's CRC-32, the key's CRC-32, the plaintext's size
    const int HeaderBytes = 20;

    /// <summary>
    /// An LZSS stream that <c>Lzss_Decode</c> S 007630a0 reads (Okumura: a 1024-byte ring pre-filled with spaces, the write
    /// position starting at 0x3f0, matches of 3 to 18 bytes as a 10-bit ring position and a 4-bit length). The matches are
    /// found through hash chains over three bytes in the window of the last 1024 bytes written; the ring's initial spaces are
    /// not used as a match source. Any valid stream decodes to the same bytes; how well this one packs is the remake's own.
    /// </summary>
    static (byte[] Buffer, int Length) LzssEncode(ReadOnlySpan<byte> src, int offset)
    {
        const int Ring = 1024, MaxLen = 18, MinLen = 3, MaxChain = 64;
        var output = new byte[offset + src.Length / 2 + 16];
        int length = offset;
        var head = new int[1 << 15];
        Array.Fill(head, -1);
        // each position's link to the one before it with the same hash, kept for the window only: a chain is followed while its
        // position lies within the last Ring bytes, and the slot of such a position is overwritten only by the position Ring
        // bytes later, which is not yet written
        var prev = new int[Ring];
        int flagsAt = -1, bit = 8;

        static int Hash(ReadOnlySpan<byte> s, int i) => ((s[i] << 10) ^ (s[i + 1] << 5) ^ s[i + 2]) & 0x7FFF;

        void Insert(ReadOnlySpan<byte> s, int i)
        {
            if (i + MinLen > s.Length) return;
            int h = Hash(s, i);
            prev[i & (Ring - 1)] = head[h];
            head[h] = i;
        }

        void Put(byte b)
        {
            if (length == output.Length) Array.Resize(ref output, output.Length * 2);
            output[length++] = b;
        }

        int i = 0;
        while (i < src.Length)
        {
            if (bit == 8)
            {
                flagsAt = length;
                Put(0);
                bit = 0;
            }
            int bestLen = 0, bestPos = 0;
            if (i + MinLen <= src.Length)
            {
                int limit = Math.Min(MaxLen, src.Length - i);
                int chain = 0;
                for (int c = head[Hash(src, i)]; c >= 0 && i - c < Ring && chain < MaxChain; c = prev[c & (Ring - 1)], chain++)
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
                Put((byte)ringPos);
                Put((byte)(((ringPos >> 4) & 0xF0) | (bestLen - MinLen)));
                for (int k = 0; k < bestLen; k++) Insert(src, i + k);
                i += bestLen;
            }
            else
            {
                output[flagsAt] |= (byte)(1 << bit);
                Put(src[i]);
                Insert(src, i);
                i++;
            }
            bit++;
        }
        return (output, length);
    }
}
