using Godot;
using Sadk.Formats.Container;

namespace Sadk.Viewer;

/// <summary>
/// Loads a .dds or .tga of the installation (decrypting it when it is a container) into a Godot texture.
/// A texture with any alpha below 1 gets the meta "alpha".
/// </summary>
public static class TextureLoader
{
    public static Texture2D? Load(string path, List<string> log)
    {
        if (!File.Exists(path))
        {
            // The data names .tga where the install has a .dds of the same name, and the other way round.
            var alt = Path.ChangeExtension(path, path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? ".tga" : ".dds");
            if (!File.Exists(alt)) { log.Add($"texture {path} not found"); return null; }
            path = alt;
        }
        try
        {
            var bytes = SadkContainer.ReadFile(path);
            var img = new Image();
            var err = path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? img.LoadDdsFromBuffer(bytes) : img.LoadTgaFromBuffer(bytes);
            if (err != Error.Ok) { log.Add($"texture {Path.GetFileName(path)}: {err}"); return null; }
            if (!img.IsCompressed() && !img.HasMipmaps()) img.GenerateMipmaps();
            var probe = (Image)img.Duplicate();
            if (probe.IsCompressed()) probe.Decompress();
            bool alpha = probe.DetectAlpha() != Image.AlphaMode.None;
            // Godot's Vulkan renderers upload DXT1 as RGB and force alpha to 1, which loses the one-bit alpha that the
            // original's foliage cuts its leaves out with; such textures go to the GPU decompressed.
            if (alpha && img.GetFormat() == Image.Format.Dxt1)
            {
                img = probe;
                if (!img.HasMipmaps()) img.GenerateMipmaps();
            }
            var tex = ImageTexture.CreateFromImage(img);
            if (alpha) tex.SetMeta("alpha", true);
            return tex;
        }
        catch (Exception e) { log.Add($"texture {Path.GetFileName(path)}: {e.Message}"); return null; }
    }
}
