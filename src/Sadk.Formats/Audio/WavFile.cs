using System.Buffers.Binary;

namespace Sadk.Formats.Audio;

/// <summary>
/// A RIFF WAVE file as the install has them (audio.md §6): PCM16 (tag 1), Microsoft IMA ADPCM (tag 0x11, 4 bits,
/// a <c>fact</c> chunk with the sample count) and IEEE float (tag 3, 32 bits). The converter turns the last two into
/// PCM16, which every loader reads (assets.md §6.1).
/// </summary>
public sealed class WavFile
{
    public int FormatTag, Channels, SampleRate, BlockAlign, BitsPerSample, SamplesPerBlock;
    public int? FactSamples;
    public byte[] Data = Array.Empty<byte>();

    public const int Pcm = 1, Float = 3, ImaAdpcm = 0x11;

    public static WavFile Parse(ReadOnlySpan<byte> b)
    {
        if (b.Length < 12 || !b[..4].SequenceEqual("RIFF"u8) || !b[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException("not a RIFF WAVE file");
        var w = new WavFile();
        bool fmt = false, data = false;
        int at = 12;
        while (at + 8 <= b.Length)
        {
            var id = b.Slice(at, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(b[(at + 4)..]);
            if (size < 0 || at + 8 + size > b.Length) size = b.Length - at - 8;   // a last chunk cut short
            var body = b.Slice(at + 8, size);
            if (id.SequenceEqual("fmt "u8))
            {
                w.FormatTag = BinaryPrimitives.ReadUInt16LittleEndian(body);
                w.Channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                w.SampleRate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                w.BlockAlign = BinaryPrimitives.ReadUInt16LittleEndian(body[12..]);
                w.BitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (w.FormatTag == ImaAdpcm && body.Length >= 20) w.SamplesPerBlock = BinaryPrimitives.ReadUInt16LittleEndian(body[18..]);
                fmt = true;
            }
            else if (id.SequenceEqual("fact"u8) && size >= 4) w.FactSamples = BinaryPrimitives.ReadInt32LittleEndian(body);
            else if (id.SequenceEqual("data"u8)) { w.Data = body.ToArray(); data = true; }
            at += 8 + size + (size & 1);
        }
        if (!fmt || !data) throw new InvalidDataException("WAVE file without fmt or data chunk");
        return w;
    }

    /// <summary>
    /// The samples as interleaved 16-bit PCM.
    /// </summary>
    public short[] ToPcm16() => FormatTag switch
    {
        Pcm when BitsPerSample == 16 => System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(Data).ToArray(),
        Float when BitsPerSample == 32 => FloatToPcm16(),
        ImaAdpcm when BitsPerSample == 4 => DecodeImaAdpcm(),
        _ => throw new NotSupportedException($"WAVE format {FormatTag} with {BitsPerSample} bits"),
    };

    short[] FloatToPcm16()
    {
        var f = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(Data.AsSpan(0, Data.Length & ~3));
        var s = new short[f.Length];
        for (int i = 0; i < f.Length; i++) s[i] = (short)Math.Clamp(MathF.Round(f[i] * 32767f), -32768f, 32767f);
        return s;
    }

    static readonly int[] StepTable =
    {
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
        107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
        876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871,
        5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623,
        27086, 29794, 32767,
    };

    static readonly int[] IndexTable = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };

    /// <summary>
    /// Microsoft IMA ADPCM: per block and channel a 4-byte header (first sample, step index), then the channels'
    /// nibbles interleaved in groups of four bytes (eight samples), low nibble first.
    /// </summary>
    short[] DecodeImaAdpcm()
    {
        int ch = Channels;
        int perBlock = SamplesPerBlock > 0 ? SamplesPerBlock : (BlockAlign - 4 * ch) * 8 / (4 * ch) + 1;
        int blocks = (Data.Length + BlockAlign - 1) / BlockAlign;
        var output = new List<short>(blocks * perBlock * ch);
        var pred = new int[ch];
        var index = new int[ch];
        var frame = new short[ch * perBlock];
        for (int bl = 0; bl < blocks; bl++)
        {
            var blk = Data.AsSpan(bl * BlockAlign, Math.Min(BlockAlign, Data.Length - bl * BlockAlign));
            if (blk.Length < 4 * ch) break;
            for (int c = 0; c < ch; c++)
            {
                pred[c] = BinaryPrimitives.ReadInt16LittleEndian(blk[(4 * c)..]);
                index[c] = Math.Clamp((int)blk[4 * c + 2], 0, 88);
                frame[c] = (short)pred[c];
            }
            int groups = (blk.Length - 4 * ch) / (4 * ch);
            int samples = Math.Min(1 + groups * 8, perBlock);
            int at = 4 * ch;
            for (int group = 0; group < groups; group++)
                for (int c = 0; c < ch; c++)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        byte v = blk[at++];
                        for (int half = 0; half < 2; half++)
                        {
                            int n = 1 + group * 8 + k * 2 + half;
                            int nibble = half == 0 ? v & 0xF : v >> 4;
                            int step = StepTable[index[c]];
                            int diff = step >> 3;
                            if ((nibble & 4) != 0) diff += step;
                            if ((nibble & 2) != 0) diff += step >> 1;
                            if ((nibble & 1) != 0) diff += step >> 2;
                            pred[c] = Math.Clamp((nibble & 8) != 0 ? pred[c] - diff : pred[c] + diff, -32768, 32767);
                            index[c] = Math.Clamp(index[c] + IndexTable[nibble], 0, 88);
                            if (n < samples) frame[n * ch + c] = (short)pred[c];
                        }
                    }
                }
            for (int i = 0; i < samples * ch; i++) output.Add(frame[i]);
        }
        if (FactSamples is { } total && total * ch < output.Count) output.RemoveRange(total * ch, output.Count - total * ch);
        return output.ToArray();
    }

    /// <summary>
    /// A PCM16 WAVE file with only the fmt and data chunks.
    /// </summary>
    public static byte[] WritePcm16(short[] samples, int channels, int sampleRate)
    {
        int dataBytes = samples.Length * 2;
        var b = new byte[44 + dataBytes];
        "RIFF"u8.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 36 + dataBytes);
        "WAVEfmt "u8.CopyTo(b.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(20), Pcm);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(22), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(28), sampleRate * channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(32), (short)(channels * 2));
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(34), 16);
        "data"u8.CopyTo(b.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40), dataBytes);
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()).CopyTo(b.AsSpan(44));
        return b;
    }
}
