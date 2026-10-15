using System.Buffers.Binary;
using Sadk.Engine.Assets;
using Sadk.Formats.Audio;
using Sadk.Formats.Fonts;
using Sadk.Formats.Map;

namespace Sadk.Headless;

/// Godot-free checks for the kinds whose real loaders live in the presentation (textures, sounds, fonts, models):
/// each reads the file through the virtual file system and checks its structure, so `verify` covers every asset
/// without the engine. The game's own asset check loads them with the real loaders.
static class HeadlessProbes
{
    public sealed record Probe(string What);

    public static void Register(AssetLoaders loaders)
    {
        loaders.Register(new AssetLoader<Probe>(AssetKinds.Texture, ".dds", s => Dds(s.ReadAllBytes())));
        loaders.Register(new AssetLoader<Probe>(AssetKinds.Texture, ".png", s => Png(s.ReadAllBytes())));
        loaders.Register(new AssetLoader<Probe>(AssetKinds.Sound, ".ogg", s =>
            s.ReadAllBytes().AsSpan(0, 4).SequenceEqual("OggS"u8) ? new Probe("ogg") : throw new InvalidDataException("not an Ogg file")));
        loaders.Register(new AssetLoader<Probe>(AssetKinds.Sound, ".wav", s =>
        {
            var w = WavFile.Parse(s.ReadAllBytes());
            return w.FormatTag == WavFile.Pcm && w.BitsPerSample == 16 ? new Probe($"pcm16 {w.Channels}x{w.SampleRate}")
                : throw new InvalidDataException($"WAVE format {w.FormatTag}/{w.BitsPerSample} left unconverted");
        }));
        loaders.Register(new AssetLoader<Probe>(AssetKinds.Font, ".fnt", s =>
        {
            var f = BmFont.Parse(System.Text.Encoding.UTF8.GetString(s.ReadAllBytes()));
            if (f.PageFile is null || s.Sibling(f.PageFile) is null) throw new InvalidDataException($"page {f.PageFile} missing");
            return new Probe($"{f.Glyphs.Count} glyphs");
        }));
        loaders.Register(new AssetLoader<Probe>(AssetKinds.Model, ".glb", s =>
        {
            var b = s.ReadAllBytes();
            if (b.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(b) != 0x46546C67 || BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)) != 2
                || BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8)) != b.Length)
                throw new InvalidDataException("not a glTF 2.0 binary");
            return new Probe("glb");
        }));
    }

    static Probe Dds(byte[] b)
    {
        if (b.Length < 128 || BinaryPrimitives.ReadUInt32LittleEndian(b) != 0x20534444) throw new InvalidDataException("not a DDS file");
        int h = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(12)), w = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(16));
        if (w <= 0 || h <= 0) throw new InvalidDataException($"DDS size {w}x{h}");
        return new Probe($"dds {w}x{h}");
    }

    static Probe Png(byte[] b)
    {
        if (b.Length < 33 || !b.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) throw new InvalidDataException("not a PNG file");
        return new Probe($"png {BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16))}x{BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20))}");
    }

    /// Every map package opens as a layer, has its manifest and a map whose MapInfo reads.
    public static int VerifyMaps(string mapsFolder)
    {
        if (!Directory.Exists(mapsFolder)) return 0;
        int ok = 0, bad = 0;
        foreach (var path in Directory.EnumerateFiles(mapsFolder, "*.sadkmap").Order(StringComparer.Ordinal))
        {
            try
            {
                using var layer = new ZipLayer("map", path);
                if (!layer.TryGet("map.xml", out var manifest)) throw new InvalidDataException("no map.xml");
                var doc = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(layer.ReadAllBytes(manifest)));
                var name = (string?)doc.Root?.Attribute("name") ?? throw new InvalidDataException("map.xml without a name");
                if (!layer.TryGet($"world/{name}.s2m".ToLowerInvariant(), out var s2m)) throw new InvalidDataException($"no world/{name}.s2m");
                S2mReader.ReadInfo(layer.ReadAllBytes(s2m));
                ok++;
            }
            catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException or IOException)
            {
                bad++;
                Console.WriteLine($"  BAD {Path.GetFileName(path)}: {e.Message}");
            }
        }
        Console.WriteLine($"{"map package",-14} {ok,5} loaded, {bad} failed");
        return bad;
    }
}
