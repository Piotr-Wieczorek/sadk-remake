using System.Buffers.Binary;
using System.Numerics;

namespace Sadk.Formats.Images;

/// <summary>
/// The surface formats the installation's DDS files use (formats-inventory.md §3.13: DXT1, DXT3, DXT5, A8R8G8B8,
/// A4R4G4B4, R8G8B8, R5G6B5, A1R5G5B5, A8) and a few neighbours the same mask decoder reads.
/// </summary>
public enum DdsFormat
{
    Unknown,
    Dxt1,
    Dxt3,
    Dxt5,
    A8R8G8B8,
    X8R8G8B8,
    R8G8B8,
    A4R4G4B4,
    X4R4G4B4,
    R5G6B5,
    A1R5G5B5,
    X1R5G5B5,
    A8,
    L8,

    /// <summary>
    /// BC5 (DXGI_FORMAT_BC5_UNORM, two channels), written with a DX10 header.
    /// </summary>
    Bc5,

    /// <summary>
    /// BC7 (DXGI_FORMAT_BC7_UNORM), written with a DX10 header.
    /// </summary>
    Bc7,

    /// <summary>
    /// BC4 (DXGI_FORMAT_BC4_UNORM, one channel), written with a DX10 header: a map's own depth maps (map-editor.md §4.4).
    /// </summary>
    Bc4,
}

/// <summary>
/// The header's DDS_PIXELFORMAT (32 bytes; the size field is implied). <c>Dxgi</c> is the DXGI_FORMAT of the DX10 header
/// when <c>FourCC</c> is "DX10" (it is not part of the 32 bytes), else 0.
/// </summary>
public readonly record struct DdsPixelFormat(uint Flags, uint FourCC, int BitCount, uint RMask, uint GMask, uint BMask, uint AMask, uint Dxgi = 0)
{
    public const uint DxgiBc4Unorm = 80, DxgiBc5Unorm = 83, DxgiBc7Unorm = 98;

    public const uint FlagAlphaPixels = 0x1, FlagAlpha = 0x2, FlagFourCC = 0x4, FlagRgb = 0x40, FlagLuminance = 0x20000;

    public static uint MakeFourCC(string s) => (uint)(s[0] | s[1] << 8 | s[2] << 16 | s[3] << 24);

    public bool IsCompressed => (Flags & FlagFourCC) != 0;

    /// <summary>
    /// Whether the 20-byte DX10 extension follows the header (<c>Dxgi</c> names the format).
    /// </summary>
    public bool IsDx10 => IsCompressed && FourCC == MakeFourCC("DX10");

    public string FourCCText => IsCompressed
        ? new string(new[] { (char)(FourCC & 0xff), (char)(FourCC >> 8 & 0xff), (char)(FourCC >> 16 & 0xff), (char)(FourCC >> 24) })
        : "";

    /// <summary>
    /// The named format, or Unknown (an uncompressed one is still decodable by its masks).
    /// </summary>
    public DdsFormat Format
    {
        get
        {
            if (IsDx10)
                return Dxgi switch { DxgiBc4Unorm => DdsFormat.Bc4, DxgiBc5Unorm => DdsFormat.Bc5, DxgiBc7Unorm => DdsFormat.Bc7, _ => DdsFormat.Unknown };
            if (IsCompressed)
                return FourCCText switch { "DXT1" => DdsFormat.Dxt1, "DXT3" => DdsFormat.Dxt3, "DXT5" => DdsFormat.Dxt5, _ => DdsFormat.Unknown };
            uint a = (Flags & (FlagAlphaPixels | FlagAlpha)) != 0 ? AMask : 0;
            if ((Flags & FlagLuminance) != 0) return BitCount == 8 && RMask == 0xff && a == 0 ? DdsFormat.L8 : DdsFormat.Unknown;
            if ((Flags & FlagRgb) == 0) return (Flags & FlagAlpha) != 0 && BitCount == 8 && AMask == 0xff ? DdsFormat.A8 : DdsFormat.Unknown;
            return (BitCount, RMask, GMask, BMask, a) switch
            {
                (32, 0xff0000, 0xff00, 0xff, 0xff000000) => DdsFormat.A8R8G8B8,
                (32, 0xff0000, 0xff00, 0xff, 0) => DdsFormat.X8R8G8B8,
                (24, 0xff0000, 0xff00, 0xff, 0) => DdsFormat.R8G8B8,
                (16, 0xf00, 0xf0, 0xf, 0xf000) => DdsFormat.A4R4G4B4,
                (16, 0xf00, 0xf0, 0xf, 0) => DdsFormat.X4R4G4B4,
                (16, 0xf800, 0x7e0, 0x1f, 0) => DdsFormat.R5G6B5,
                (16, 0x7c00, 0x3e0, 0x1f, 0x8000) => DdsFormat.A1R5G5B5,
                (16, 0x7c00, 0x3e0, 0x1f, 0) => DdsFormat.X1R5G5B5,
                _ => DdsFormat.Unknown,
            };
        }
    }

    /// <summary>
    /// Bytes per 4 x 4 block of a block-compressed format, 0 otherwise.
    /// </summary>
    public int BlockBytes => Format switch { DdsFormat.Dxt1 or DdsFormat.Bc4 => 8, DdsFormat.Dxt3 or DdsFormat.Dxt5 or DdsFormat.Bc5 or DdsFormat.Bc7 => 16, _ => 0 };

    /// <summary>
    /// Whether <c>UncompressedPixels</c> can decode it: a mask format of 8, 16, 24 or 32 bits.
    /// </summary>
    public bool IsMaskFormat => !IsCompressed && BitCount is 8 or 16 or 24 or 32
                                && (Flags & (FlagRgb | FlagLuminance | FlagAlpha)) != 0;

    public static DdsPixelFormat Of(DdsFormat f) => f switch
    {
        DdsFormat.Dxt1 => new(FlagFourCC, MakeFourCC("DXT1"), 0, 0, 0, 0, 0),
        DdsFormat.Dxt3 => new(FlagFourCC, MakeFourCC("DXT3"), 0, 0, 0, 0, 0),
        DdsFormat.Dxt5 => new(FlagFourCC, MakeFourCC("DXT5"), 0, 0, 0, 0, 0),
        DdsFormat.Bc4 => new(FlagFourCC, MakeFourCC("DX10"), 0, 0, 0, 0, 0, DxgiBc4Unorm),
        DdsFormat.Bc5 => new(FlagFourCC, MakeFourCC("DX10"), 0, 0, 0, 0, 0, DxgiBc5Unorm),
        DdsFormat.Bc7 => new(FlagFourCC, MakeFourCC("DX10"), 0, 0, 0, 0, 0, DxgiBc7Unorm),
        DdsFormat.A8R8G8B8 => new(FlagRgb | FlagAlphaPixels, 0, 32, 0xff0000, 0xff00, 0xff, 0xff000000),
        DdsFormat.X8R8G8B8 => new(FlagRgb, 0, 32, 0xff0000, 0xff00, 0xff, 0),
        DdsFormat.R8G8B8 => new(FlagRgb, 0, 24, 0xff0000, 0xff00, 0xff, 0),
        DdsFormat.A4R4G4B4 => new(FlagRgb | FlagAlphaPixels, 0, 16, 0xf00, 0xf0, 0xf, 0xf000),
        DdsFormat.X4R4G4B4 => new(FlagRgb, 0, 16, 0xf00, 0xf0, 0xf, 0),
        DdsFormat.R5G6B5 => new(FlagRgb, 0, 16, 0xf800, 0x7e0, 0x1f, 0),
        DdsFormat.A1R5G5B5 => new(FlagRgb | FlagAlphaPixels, 0, 16, 0x7c00, 0x3e0, 0x1f, 0x8000),
        DdsFormat.X1R5G5B5 => new(FlagRgb, 0, 16, 0x7c00, 0x3e0, 0x1f, 0),
        DdsFormat.A8 => new(FlagAlpha, 0, 8, 0, 0, 0, 0xff),
        DdsFormat.L8 => new(FlagLuminance, 0, 8, 0xff, 0, 0, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(f), f, null),
    };

    public override string ToString() => Format != DdsFormat.Unknown ? Format.ToString()
        : IsCompressed ? FourCCText : $"{BitCount}-bit {RMask:x}/{GMask:x}/{BMask:x}/{AMask:x} flags {Flags:x}";
}

/// <summary>
/// A DirectDraw Surface as the installation stores them (formats-inventory.md §3.13): the 124-byte header with
/// every field kept, so <c>ToArray</c> reproduces a parsed file byte for byte, and the surfaces per face and level.
/// Cube maps (caps2 0xfe00) hold six faces, each with its own chain, in the order +X, −X, +Y, −Y, +Z, −Z. Volume
/// textures are not read (the installation has none). A DX10 header (BC5 and BC7 as the converter writes them,
/// two-dimensional, one array element) is read and written.
/// </summary>
public sealed class DdsFile
{
    public const uint Magic = 0x20534444; // "DDS "
    public const uint FlagCaps = 0x1, FlagHeight = 0x2, FlagWidth = 0x4, FlagPitch = 0x8, FlagPixelFormat = 0x1000,
        FlagMipMapCount = 0x20000, FlagLinearSize = 0x80000, FlagDepth = 0x800000;
    public const uint CapsComplex = 0x8, CapsTexture = 0x1000, CapsMipMap = 0x400000;
    public const uint Caps2CubeMap = 0x200, Caps2CubeFaces = 0xfc00, Caps2Volume = 0x200000;

    public uint Flags;
    public int Width, Height;
    public uint PitchOrLinearSize, Depth;

    /// <summary>
    /// The header's count as stored; 0 in single-level files of the installation. The number of levels read is
    /// <c>max(1, MipMapCount)</c>.
    /// </summary>
    public uint MipMapCount;
    public uint[] Reserved1 = new uint[11];
    public DdsPixelFormat PixelFormat;
    public uint Caps, Caps2, Caps3, Caps4, Reserved2;

    /// <summary>
    /// Surfaces by face, then level; level 0 is the largest. One face unless a cube map.
    /// </summary>
    public List<byte[]>[] Faces = { new() };

    /// <summary>
    /// Where the surfaces start: 128, or 148 behind a DX10 header.
    /// </summary>
    public int DataOffset => PixelFormat.IsDx10 ? 148 : 128;

    public List<byte[]> Levels => Faces[0];
    public int LevelCount => Faces[0].Count;
    public DdsFormat Format => PixelFormat.Format;
    public bool IsCubeMap => (Caps2 & Caps2CubeMap) != 0;

    public static bool IsDds(ReadOnlySpan<byte> data) => data.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(data) == Magic;

    /// <summary>
    /// Whether the header of a DDS file says cube map (caps2), without reading its surfaces.
    /// </summary>
    public static bool PeekIsCubeMap(ReadOnlySpan<byte> data) => data.Length >= 116 && IsDds(data)
        && (BinaryPrimitives.ReadUInt32LittleEndian(data[112..]) & Caps2CubeMap) != 0;

    public static DdsFile Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length < 128 || !IsDds(d)) throw new InvalidDataException("not a DDS file");
        if (U(d, 4) != 124 || U(d, 76) != 32) throw new InvalidDataException($"DDS header size {U(d, 4)}, pixel format size {U(d, 76)}");
        var f = new DdsFile
        {
            Flags = U(d, 8), Height = (int)U(d, 12), Width = (int)U(d, 16), PitchOrLinearSize = U(d, 20), Depth = U(d, 24), MipMapCount = U(d, 28),
            PixelFormat = new DdsPixelFormat(U(d, 80), U(d, 84), (int)U(d, 88), U(d, 92), U(d, 96), U(d, 100), U(d, 104)),
            Caps = U(d, 108), Caps2 = U(d, 112), Caps3 = U(d, 116), Caps4 = U(d, 120), Reserved2 = U(d, 124),
        };
        for (int i = 0; i < 11; i++) f.Reserved1[i] = U(d, 32 + i * 4);
        if (f.Width < 1 || f.Height < 1 || f.Width > 16384 || f.Height > 16384) throw new InvalidDataException($"DDS size {f.Width} x {f.Height}");
        int at = 128;
        if (f.PixelFormat.IsDx10)
        {
            if (d.Length < 148) throw new InvalidDataException("DDS DX10 header truncated");
            if (U(d, 132) != 3 || U(d, 140) != 1) throw new NotSupportedException("DDS DX10 header: only two-dimensional single textures");
            f.PixelFormat = f.PixelFormat with { Dxgi = U(d, 128) };
            at = 148;
        }
        if ((f.Caps2 & Caps2Volume) != 0) throw new NotSupportedException("DDS volume texture");
        if (f.PixelFormat.BlockBytes == 0 && !f.PixelFormat.IsMaskFormat) throw new NotSupportedException($"DDS pixel format {f.PixelFormat}");

        int levels = (int)Math.Max(1, f.MipMapCount);
        if (levels > MipChain.FullLength(f.Width, f.Height)) throw new InvalidDataException($"DDS with {levels} levels for {f.Width} x {f.Height}");
        int faces = f.IsCubeMap ? BitOperations.PopCount(f.Caps2 & Caps2CubeFaces) : 1;
        if (faces == 0) throw new InvalidDataException("DDS cube map without faces");
        f.Faces = new List<byte[]>[faces];
        for (int face = 0; face < faces; face++)
        {
            f.Faces[face] = new List<byte[]>(levels);
            for (int level = 0; level < levels; level++)
            {
                var (w, h) = MipChain.LevelSize(f.Width, f.Height, level);
                int n = LevelByteCount(f.PixelFormat, w, h);
                // each level is checked against the data before it is copied, in 64 bits (a 16384 x 16384 level is 1 GiB)
                if ((long)at + n > d.Length) throw new InvalidDataException($"DDS truncated in face {face} level {level}");
                f.Faces[face].Add(d.Slice(at, n).ToArray());
                at += n;
            }
        }
        return f;
    }

    /// <summary>
    /// A single-face texture with a fresh header: pitch or linear size of level 0, the mip count and its flags and
    /// caps when there is more than one level (the installation writes 0 and no flag for one level).
    /// </summary>
    public static DdsFile Create(DdsFormat format, int width, int height, IEnumerable<byte[]> levels)
    {
        var pf = DdsPixelFormat.Of(format);
        var f = new DdsFile
        {
            Width = width, Height = height, PixelFormat = pf,
            Flags = FlagCaps | FlagHeight | FlagWidth | FlagPixelFormat | (pf.IsCompressed ? FlagLinearSize : FlagPitch),
            PitchOrLinearSize = pf.IsCompressed ? (uint)LevelByteCount(pf, width, height) : (uint)((width * pf.BitCount + 7) / 8),
            Caps = CapsTexture,
        };
        f.SetLevels(levels.ToList());
        return f;
    }

    /// <summary>
    /// Replaces the surfaces of a single-face texture and sets the mip count, its flag and the mip caps to match.
    /// </summary>
    public void SetLevels(IReadOnlyList<byte[]> levels)
    {
        if (IsCubeMap) throw new InvalidOperationException("SetLevels on a cube map");
        if (levels.Count < 1 || levels.Count > MipChain.FullLength(Width, Height)) throw new ArgumentException($"{levels.Count} levels for {Width} x {Height}");
        for (int i = 0; i < levels.Count; i++)
        {
            var (w, h) = MipChain.LevelSize(Width, Height, i);
            if (levels[i].Length != LevelByteCount(PixelFormat, w, h)) throw new ArgumentException($"level {i}: {levels[i].Length} bytes");
        }
        Faces = new[] { levels.ToList() };
        if (levels.Count > 1)
        {
            MipMapCount = (uint)levels.Count;
            Flags |= FlagMipMapCount;
            Caps |= CapsComplex | CapsMipMap;
        }
        else
        {
            MipMapCount = 0;
            Flags &= ~FlagMipMapCount;
            Caps &= ~(CapsComplex | CapsMipMap);
        }
    }

    public byte[] ToArray()
    {
        int size = DataOffset + Faces.Sum(face => face.Sum(l => l.Length));
        var o = new byte[size];
        var s = o.AsSpan();
        W(s, 0, Magic); W(s, 4, 124); W(s, 8, Flags); W(s, 12, (uint)Height); W(s, 16, (uint)Width); W(s, 20, PitchOrLinearSize); W(s, 24, Depth);
        W(s, 28, MipMapCount);
        for (int i = 0; i < 11; i++) W(s, 32 + i * 4, Reserved1[i]);
        W(s, 76, 32); W(s, 80, PixelFormat.Flags); W(s, 84, PixelFormat.FourCC); W(s, 88, (uint)PixelFormat.BitCount);
        W(s, 92, PixelFormat.RMask); W(s, 96, PixelFormat.GMask); W(s, 100, PixelFormat.BMask); W(s, 104, PixelFormat.AMask);
        W(s, 108, Caps); W(s, 112, Caps2); W(s, 116, Caps3); W(s, 120, Caps4); W(s, 124, Reserved2);
        if (PixelFormat.IsDx10)
        {
            W(s, 128, PixelFormat.Dxgi); W(s, 132, 3); W(s, 136, IsCubeMap ? 4u : 0u); W(s, 140, 1); W(s, 144, 0);
        }
        int at = DataOffset;
        foreach (var face in Faces)
            foreach (var level in face)
            {
                level.CopyTo(o, at);
                at += level.Length;
            }
        return o;
    }

    static uint U(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d[at..]);
    static void W(Span<byte> s, int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(s[at..], v);

    /// <summary>
    /// Bytes of one surface: 4 x 4 blocks for DXT (a level smaller than a block still takes one), rows packed
    /// without padding otherwise (the DDS layout).
    /// </summary>
    public static int LevelByteCount(DdsPixelFormat pf, int w, int h)
    {
        int block = pf.BlockBytes;
        if (block > 0) return Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * block;
        if (pf.IsCompressed) throw new NotSupportedException($"DDS pixel format {pf}");
        return (w * pf.BitCount + 7) / 8 * h;
    }

    public static int LevelByteCount(DdsFormat format, int w, int h) => LevelByteCount(DdsPixelFormat.Of(format), w, h);

    /// <summary>
    /// One surface decoded to RGBA (D3D9's reading: DXT1's transparent texels are (0, 0, 0, 0), missing colour
    /// channels 0, missing alpha 255).
    /// </summary>
    public RgbaImage DecodeLevel(int level, int face = 0)
    {
        var (w, h) = MipChain.LevelSize(Width, Height, level);
        var data = Faces[face][level];
        return Format switch
        {
            DdsFormat.Dxt1 => BlockCompression.DecodeBc1(data, w, h),
            DdsFormat.Dxt3 => BlockCompression.DecodeBc2(data, w, h),
            DdsFormat.Dxt5 => BlockCompression.DecodeBc3(data, w, h),
            DdsFormat.Bc4 => RgtcCompression.DecodeBc4(data, w, h),
            DdsFormat.Bc5 => RgtcCompression.DecodeBc5(data, w, h),
            DdsFormat.Bc7 => Bc7Compression.Decode(data, w, h),
            _ => UncompressedPixels.Decode(PixelFormat, data, w, h),
        };
    }

    /// <summary>
    /// One surface in one of the converter's output formats: DXT1 (opaque, four-colour blocks), DXT3, DXT5, BC4 (red), BC5 (red
    /// and green), BC7 (alpha weighted like colour) or A8R8G8B8.
    /// </summary>
    public static byte[] EncodeLevel(DdsFormat format, RgbaImage image) => format switch
    {
        DdsFormat.Dxt1 => BlockCompression.EncodeBc1(image),
        DdsFormat.Dxt3 => BlockCompression.EncodeBc2(image),
        DdsFormat.Dxt5 => BlockCompression.EncodeBc3(image),
        DdsFormat.Bc4 => RgtcCompression.EncodeBc4(image),
        DdsFormat.Bc5 => RgtcCompression.EncodeBc5(image),
        DdsFormat.Bc7 => Bc7Compression.Encode(image),
        DdsFormat.A8R8G8B8 => UncompressedPixels.EncodeA8R8G8B8(image),
        _ => throw new NotSupportedException($"encoding {format}"),
    };
}
