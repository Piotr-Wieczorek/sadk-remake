using System.Numerics;

namespace Sadk.Formats.Images;

/// <summary>
/// The DDS mask formats (A8R8G8B8, A4R4G4B4, R8G8B8, R5G6B5, A1R5G5B5, A8, ...; formats-inventory.md §3.13) to RGBA
/// and back to A8R8G8B8, the converter's one uncompressed output format (docs/remake/assets.md §6.2).
/// </summary>
public static class UncompressedPixels
{
    /// <summary>
    /// Each channel is taken by its mask and expanded exactly: an n-bit value v becomes round(v · 255 / (2ⁿ − 1)),
    /// so 8-bit values pass unchanged and 4-bit and 1-bit ones become v · 17 and 0 / 255. A channel without a mask
    /// reads as D3D9 samples it: colour 0, alpha 255. Luminance fills R, G and B.
    /// </summary>
    public static RgbaImage Decode(DdsPixelFormat pf, ReadOnlySpan<byte> data, int width, int height)
    {
        if (!pf.IsMaskFormat) throw new NotSupportedException($"pixel format {pf}");
        int bytes = pf.BitCount / 8;
        if (data.Length < width * height * bytes) throw new InvalidDataException($"{data.Length} bytes for {width} x {height} x {bytes}");
        bool luminance = (pf.Flags & DdsPixelFormat.FlagLuminance) != 0;
        bool hasAlpha = (pf.Flags & (DdsPixelFormat.FlagAlphaPixels | DdsPixelFormat.FlagAlpha)) != 0 && pf.AMask != 0;
        bool hasColour = (pf.Flags & (DdsPixelFormat.FlagRgb | DdsPixelFormat.FlagLuminance)) != 0;
        var r = new Channel(hasColour ? pf.RMask : 0);
        var g = new Channel(hasColour && !luminance ? pf.GMask : 0);
        var b = new Channel(hasColour && !luminance ? pf.BMask : 0);
        var a = new Channel(hasAlpha ? pf.AMask : 0);
        var img = new RgbaImage(width, height);
        var o = img.Pixels;
        for (int i = 0, at = 0; i < width * height; i++, at += bytes)
        {
            uint p = data[at];
            if (bytes > 1) p |= (uint)data[at + 1] << 8;
            if (bytes > 2) p |= (uint)data[at + 2] << 16;
            if (bytes > 3) p |= (uint)data[at + 3] << 24;
            byte rv = r.Get(p, 0);
            o[i * 4] = rv;
            o[i * 4 + 1] = luminance ? rv : g.Get(p, 0);
            o[i * 4 + 2] = luminance ? rv : b.Get(p, 0);
            o[i * 4 + 3] = a.Get(p, 255);
        }
        return img;
    }

    /// <summary>
    /// A8R8G8B8 as stored: the bytes B, G, R, A per texel.
    /// </summary>
    public static byte[] EncodeA8R8G8B8(RgbaImage img)
    {
        var s = img.Pixels;
        var o = new byte[s.Length];
        for (int i = 0; i < s.Length; i += 4)
        {
            o[i] = s[i + 2];
            o[i + 1] = s[i + 1];
            o[i + 2] = s[i];
            o[i + 3] = s[i + 3];
        }
        return o;
    }

    readonly struct Channel
    {
        readonly uint mask;
        readonly int shift;
        readonly uint max;

        public Channel(uint mask)
        {
            this.mask = mask;
            shift = mask == 0 ? 0 : BitOperations.TrailingZeroCount(mask);
            max = mask >> shift;
        }

        public byte Get(uint pixel, byte missing)
        {
            if (mask == 0) return missing;
            uint v = (pixel & mask) >> shift;
            return max == 255 ? (byte)v : (byte)(((ulong)v * 255 + max / 2) / max);
        }
    }
}
