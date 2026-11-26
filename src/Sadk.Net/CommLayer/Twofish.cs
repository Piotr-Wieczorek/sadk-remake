using System.Buffers.Binary;
using System.Numerics;

namespace Sadk.Net.CommLayer;

/// <summary>
/// Pure-C# implementation of the Twofish 128-bit block cipher (128, 192, and 256-bit keys; Schneier et al., 1998)
/// and its little-endian counter CTR mode used by the SAdK lobby authentication and token encryption
/// (<c>lobby/sadk_lobby/crypto.py</c>, <c>tincat3.dll</c> <c>GenerateToken</c> T 1002c090 / <c>DecryptToken</c> T 1002c430)
/// [known][PROVEN].
/// </summary>
public sealed class TwofishCipher
{
    /// <summary>Block size in bytes (16 bytes / 128 bits).</summary>
    public const int BlockSize = 16;

    // Fixed q0 and q1 4-bit S-box tables from the Twofish specification
    static readonly byte[] Q0T0 = { 0x8, 0x1, 0x7, 0xD, 0x6, 0xF, 0x3, 0x2, 0x0, 0xB, 0x5, 0x9, 0xE, 0xC, 0xA, 0x4 };
    static readonly byte[] Q0T1 = { 0xE, 0xC, 0xB, 0x8, 0x1, 0x2, 0x3, 0x5, 0xF, 0x4, 0xA, 0x6, 0x7, 0x0, 0x9, 0xD };
    static readonly byte[] Q0T2 = { 0xB, 0xA, 0x5, 0xE, 0x6, 0xD, 0x9, 0x0, 0xC, 0x8, 0xF, 0x3, 0x2, 0x4, 0x7, 0x1 };
    static readonly byte[] Q0T3 = { 0xD, 0x7, 0xF, 0x4, 0x1, 0x2, 0x6, 0xE, 0x9, 0xB, 0x3, 0x0, 0x8, 0x5, 0xC, 0xA };

    static readonly byte[] Q1T0 = { 0x2, 0x8, 0xB, 0xD, 0xF, 0x7, 0x6, 0xE, 0x3, 0x1, 0x9, 0x4, 0x0, 0xA, 0xC, 0x5 };
    static readonly byte[] Q1T1 = { 0x1, 0xE, 0x2, 0xB, 0x4, 0xC, 0x3, 0x7, 0x6, 0xD, 0xA, 0x5, 0xF, 0x9, 0x0, 0x8 };
    static readonly byte[] Q1T2 = { 0x4, 0xC, 0x7, 0x5, 0x1, 0x6, 0x9, 0xA, 0x0, 0xE, 0xD, 0x8, 0x2, 0xB, 0x3, 0xF };
    static readonly byte[] Q1T3 = { 0xB, 0x9, 0x5, 0x1, 0xC, 0x3, 0xD, 0xE, 0x6, 0x4, 0x7, 0xF, 0x2, 0x0, 0x8, 0xA };

    static readonly byte[] Q0 = BuildQ(Q0T0, Q0T1, Q0T2, Q0T3);
    static readonly byte[] Q1 = BuildQ(Q1T0, Q1T1, Q1T2, Q1T3);

    static readonly byte[,] Mds =
    {
        { 0x01, 0xEF, 0x5B, 0x5B },
        { 0x5B, 0xEF, 0xEF, 0x01 },
        { 0xEF, 0x5B, 0x01, 0xEF },
        { 0xEF, 0x01, 0xEF, 0x5B },
    };

    static readonly byte[,] Rs =
    {
        { 0x01, 0xA4, 0x55, 0x87, 0x5A, 0x58, 0xDB, 0x9E },
        { 0xA4, 0x56, 0x82, 0xF3, 0x1E, 0xC6, 0x68, 0xE5 },
        { 0x02, 0xA1, 0xFC, 0xC1, 0x47, 0xAE, 0x3D, 0x19 },
        { 0xA4, 0x55, 0x87, 0x5A, 0x58, 0xDB, 0x9E, 0x03 },
    };

    readonly uint[] subkeys = new uint[40];
    readonly uint[] sBox0 = new uint[256];
    readonly uint[] sBox1 = new uint[256];
    readonly uint[] sBox2 = new uint[256];
    readonly uint[] sBox3 = new uint[256];

    /// <summary>Initialises a Twofish cipher with a 16-, 24-, or 32-byte key (shorter keys up to 32 bytes are zero-padded as per the Twofish spec).</summary>
    public TwofishCipher(ReadOnlySpan<byte> key)
    {
        if (key.Length == 0 || key.Length > 32)
            throw new ArgumentException("Twofish key length must be 1..32 bytes.", nameof(key));

        int paddedLen = key.Length <= 16 ? 16 : key.Length <= 24 ? 24 : 32;
        Span<byte> kBytes = stackalloc byte[paddedLen];
        kBytes.Clear();
        key.CopyTo(kBytes);

        int k = paddedLen / 8; // 2, 3, or 4
        var me = new uint[k];
        var mo = new uint[k];
        var sVec = new uint[k];

        for (int i = 0; i < k; i++)
        {
            me[i] = BinaryPrimitives.ReadUInt32LittleEndian(kBytes.Slice(8 * i, 4));
            mo[i] = BinaryPrimitives.ReadUInt32LittleEndian(kBytes.Slice(8 * i + 4, 4));
            sVec[k - 1 - i] = ComputeRs(kBytes.Slice(8 * i, 8));
        }

        const uint rho = 0x01010101u;
        for (uint i = 0; i < 20; i++)
        {
            uint a = H(2 * i * rho, me, k);
            uint b = BitOperations.RotateLeft(H((2 * i + 1) * rho, mo, k), 8);
            subkeys[2 * i] = unchecked(a + b);
            subkeys[2 * i + 1] = BitOperations.RotateLeft(unchecked(a + 2 * b), 9);
        }

        // Precompute key-dependent S-box MDS tables
        for (int x = 0; x < 256; x++)
        {
            byte y0 = (byte)x, y1 = (byte)x, y2 = (byte)x, y3 = (byte)x;
            if (k == 4)
            {
                y0 = (byte)(Q1[y0] ^ (byte)sVec[3]);
                y1 = (byte)(Q0[y1] ^ (byte)(sVec[3] >> 8));
                y2 = (byte)(Q0[y2] ^ (byte)(sVec[3] >> 16));
                y3 = (byte)(Q1[y3] ^ (byte)(sVec[3] >> 24));
            }
            if (k >= 3)
            {
                y0 = (byte)(Q1[y0] ^ (byte)sVec[2]);
                y1 = (byte)(Q1[y1] ^ (byte)(sVec[2] >> 8));
                y2 = (byte)(Q0[y2] ^ (byte)(sVec[2] >> 16));
                y3 = (byte)(Q0[y3] ^ (byte)(sVec[2] >> 24));
            }
            y0 = Q1[Q0[Q0[y0] ^ (byte)sVec[1]] ^ (byte)sVec[0]];
            y1 = Q0[Q0[Q1[y1] ^ (byte)(sVec[1] >> 8)] ^ (byte)(sVec[0] >> 8)];
            y2 = Q1[Q1[Q0[y2] ^ (byte)(sVec[1] >> 16)] ^ (byte)(sVec[0] >> 16)];
            y3 = Q0[Q1[Q1[y3] ^ (byte)(sVec[1] >> 24)] ^ (byte)(sVec[0] >> 24)];

            sBox0[x] = MdsColumn(0, y0);
            sBox1[x] = MdsColumn(1, y1);
            sBox2[x] = MdsColumn(2, y2);
            sBox3[x] = MdsColumn(3, y3);
        }
    }

    /// <summary>Encrypts one 16-byte block.</summary>
    public void EncryptBlock(ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (input.Length < BlockSize || output.Length < BlockSize)
            throw new ArgumentException("Twofish block must be 16 bytes.");

        uint r0 = BinaryPrimitives.ReadUInt32LittleEndian(input[0..4]) ^ subkeys[0];
        uint r1 = BinaryPrimitives.ReadUInt32LittleEndian(input[4..8]) ^ subkeys[1];
        uint r2 = BinaryPrimitives.ReadUInt32LittleEndian(input[8..12]) ^ subkeys[2];
        uint r3 = BinaryPrimitives.ReadUInt32LittleEndian(input[12..16]) ^ subkeys[3];

        for (int round = 0; round < 16; round++)
        {
            uint t0 = G(r0);
            uint t1 = G(BitOperations.RotateLeft(r1, 8));
            uint f0 = unchecked(t0 + t1 + subkeys[2 * round + 8]);
            uint f1 = unchecked(t0 + 2 * t1 + subkeys[2 * round + 9]);

            uint nr2 = BitOperations.RotateRight(r2 ^ f0, 1);
            uint nr3 = BitOperations.RotateLeft(r3, 1) ^ f1;

            r2 = r0;
            r3 = r1;
            r0 = nr2;
            r1 = nr3;
        }

        // Undo last swap + output whitening
        BinaryPrimitives.WriteUInt32LittleEndian(output[0..4], r2 ^ subkeys[4]);
        BinaryPrimitives.WriteUInt32LittleEndian(output[4..8], r3 ^ subkeys[5]);
        BinaryPrimitives.WriteUInt32LittleEndian(output[8..12], r0 ^ subkeys[6]);
        BinaryPrimitives.WriteUInt32LittleEndian(output[12..16], r1 ^ subkeys[7]);
    }

    /// <summary>Decrypts one 16-byte block.</summary>
    public void DecryptBlock(ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (input.Length < BlockSize || output.Length < BlockSize)
            throw new ArgumentException("Twofish block must be 16 bytes.");

        uint r2 = BinaryPrimitives.ReadUInt32LittleEndian(input[0..4]) ^ subkeys[4];
        uint r3 = BinaryPrimitives.ReadUInt32LittleEndian(input[4..8]) ^ subkeys[5];
        uint r0 = BinaryPrimitives.ReadUInt32LittleEndian(input[8..12]) ^ subkeys[6];
        uint r1 = BinaryPrimitives.ReadUInt32LittleEndian(input[12..16]) ^ subkeys[7];

        for (int round = 15; round >= 0; round--)
        {
            uint nr0 = r2;
            uint nr1 = r3;
            uint t0 = G(nr0);
            uint t1 = G(BitOperations.RotateLeft(nr1, 8));
            uint f0 = unchecked(t0 + t1 + subkeys[2 * round + 8]);
            uint f1 = unchecked(t0 + 2 * t1 + subkeys[2 * round + 9]);

            uint nr2 = BitOperations.RotateLeft(r0, 1) ^ f0;
            uint nr3 = BitOperations.RotateRight(r1 ^ f1, 1);

            r0 = nr0;
            r1 = nr1;
            r2 = nr2;
            r3 = nr3;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(output[0..4], r0 ^ subkeys[0]);
        BinaryPrimitives.WriteUInt32LittleEndian(output[4..8], r1 ^ subkeys[1]);
        BinaryPrimitives.WriteUInt32LittleEndian(output[8..12], r2 ^ subkeys[2]);
        BinaryPrimitives.WriteUInt32LittleEndian(output[12..16], r3 ^ subkeys[3]);
    }

    /// <summary>
    /// Encrypts or decrypts <paramref name="data"/> using Twofish in little-endian counter CTR mode
    /// (<c>lobby/sadk_lobby/crypto.py</c> <c>_twofish_ctr</c>) [known][PROVEN].
    /// </summary>
    public byte[] TransformCtr(ReadOnlySpan<byte> iv, ReadOnlySpan<byte> data)
    {
        if (iv.Length != BlockSize)
            throw new ArgumentException($"Twofish CTR IV must be {BlockSize} bytes.", nameof(iv));

        Span<byte> counter = stackalloc byte[BlockSize];
        iv.CopyTo(counter);
        Span<byte> keystream = stackalloc byte[BlockSize];

        var output = new byte[data.Length];
        int pos = 0;
        while (pos < data.Length)
        {
            EncryptBlock(counter, keystream);
            int chunk = Math.Min(BlockSize, data.Length - pos);
            for (int i = 0; i < chunk; i++)
                output[pos + i] = (byte)(keystream[i] ^ data[pos + i]);
            pos += chunk;

            // Little-endian increment of 128-bit counter (matching tincat3 / crypto.py)
            for (int j = 0; j < BlockSize; j++)
            {
                if (++counter[j] != 0) break;
            }
        }
        return output;
    }

    uint G(uint x) =>
        sBox0[x & 0xFF] ^
        sBox1[(x >> 8) & 0xFF] ^
        sBox2[(x >> 16) & 0xFF] ^
        sBox3[(x >> 24) & 0xFF];

    static uint H(uint x, uint[] l, int k)
    {
        byte y0 = (byte)(x & 0xFF);
        byte y1 = (byte)((x >> 8) & 0xFF);
        byte y2 = (byte)((x >> 16) & 0xFF);
        byte y3 = (byte)((x >> 24) & 0xFF);

        if (k == 4)
        {
            y0 = (byte)(Q1[y0] ^ (byte)l[3]);
            y1 = (byte)(Q0[y1] ^ (byte)(l[3] >> 8));
            y2 = (byte)(Q0[y2] ^ (byte)(l[3] >> 16));
            y3 = (byte)(Q1[y3] ^ (byte)(l[3] >> 24));
        }
        if (k >= 3)
        {
            y0 = (byte)(Q1[y0] ^ (byte)l[2]);
            y1 = (byte)(Q1[y1] ^ (byte)(l[2] >> 8));
            y2 = (byte)(Q0[y2] ^ (byte)(l[2] >> 16));
            y3 = (byte)(Q0[y3] ^ (byte)(l[2] >> 24));
        }
        y0 = Q1[Q0[Q0[y0] ^ (byte)l[1]] ^ (byte)l[0]];
        y1 = Q0[Q0[Q1[y1] ^ (byte)(l[1] >> 8)] ^ (byte)(l[0] >> 8)];
        y2 = Q1[Q1[Q0[y2] ^ (byte)(l[1] >> 16)] ^ (byte)(l[0] >> 16)];
        y3 = Q0[Q1[Q1[y3] ^ (byte)(l[1] >> 24)] ^ (byte)(l[0] >> 24)];

        return MdsColumn(0, y0) ^ MdsColumn(1, y1) ^ MdsColumn(2, y2) ^ MdsColumn(3, y3);
    }

    static uint MdsColumn(int col, byte y)
    {
        byte z0 = GfMul(Mds[0, col], y, 0x169);
        byte z1 = GfMul(Mds[1, col], y, 0x169);
        byte z2 = GfMul(Mds[2, col], y, 0x169);
        byte z3 = GfMul(Mds[3, col], y, 0x169);
        return z0 | ((uint)z1 << 8) | ((uint)z2 << 16) | ((uint)z3 << 24);
    }

    static uint ComputeRs(ReadOnlySpan<byte> m)
    {
        uint result = 0;
        for (int row = 0; row < 4; row++)
        {
            byte acc = 0;
            for (int col = 0; col < 8; col++)
                acc ^= GfMul(Rs[row, col], m[col], 0x14D);
            result |= (uint)acc << (8 * row);
        }
        return result;
    }

    static byte GfMul(byte a, byte b, int poly)
    {
        int r = 0;
        int aa = a, bb = b;
        for (int i = 0; i < 8; i++)
        {
            if ((bb & 1) != 0) r ^= aa;
            bool hi = (aa & 0x80) != 0;
            aa <<= 1;
            if (hi) aa ^= poly;
            bb >>= 1;
        }
        return (byte)r;
    }

    static byte[] BuildQ(byte[] t0, byte[] t1, byte[] t2, byte[] t3)
    {
        var table = new byte[256];
        for (int x = 0; x < 256; x++)
        {
            int a0 = x >> 4;
            int b0 = x & 0xF;
            int a1 = a0 ^ b0;
            int b1 = a0 ^ Ror4(b0) ^ ((8 * a0) & 0xF);
            int a2 = t0[a1];
            int b2 = t1[b1];
            int a3 = a2 ^ b2;
            int b3 = a2 ^ Ror4(b2) ^ ((8 * a2) & 0xF);
            int a4 = t2[a3];
            int b4 = t3[b3];
            table[x] = (byte)((b4 << 4) | a4);
        }
        return table;
    }

    static int Ror4(int v) => ((v >> 1) | ((v & 1) << 3)) & 0xF;
}
