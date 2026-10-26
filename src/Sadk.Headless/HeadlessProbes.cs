using System.Buffers.Binary;
using Sadk.Engine.Assets;
using Sadk.Formats.Audio;
using Sadk.Formats.Fonts;
using Sadk.Formats.Gltf;
using Sadk.Formats.Images;

namespace Sadk.Headless;

/// <summary>
/// Godot-free checks for the kinds whose real loaders live in the presentation (textures, sounds, fonts, models):
/// each reads the file through the virtual file system and checks its structure, so <c>verify</c> covers every asset
/// without the engine. The game's own asset check loads them with the real loaders.
/// </summary>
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
            GlbReader.Read(s.ReadAllBytes());
            return new Probe("glb");
        }));
    }

    static Probe Dds(byte[] b)
    {
        var dds = DdsFile.Parse(b);
        return new Probe($"dds {dds.Width}x{dds.Height}");
    }

    static Probe Png(byte[] b)
    {
        if (b.Length < 33 || !b.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) throw new InvalidDataException("not a PNG file");
        return new Probe($"png {BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16))}x{BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20))}");
    }
}
