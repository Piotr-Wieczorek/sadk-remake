using Godot;
using Sadk.Formats.Container;

namespace Sadk.Viewer;

/// <summary>
/// Loads a .dds or .tga of the installation (decrypting it when it is a container) into a Godot texture.
/// A texture with any alpha below 1 gets the meta "alpha".
/// </summary>
public static class TextureLoader
{
    /// <summary>
    /// A DDS cubemap (caps2 0xfe00: six faces +X, -X, +Y, -Y, +Z, -Z, each with its own mipmap chain), which Godot's
    /// DDS loader reads only the first face of. DXT1, DXT3, DXT5 and 32-bit BGRA.
    /// </summary>
    public static Cubemap? LoadCubemap(string path, List<string> log)
    {
        try
        {
            var b = Sadk.Formats.Container.SadkContainer.ReadFile(path);
            if (b.Length < 128 || BitConverter.ToUInt32(b, 0) != 0x20534444) { log.Add($"{Path.GetFileName(path)}: no DDS"); return null; }
            int h = BitConverter.ToInt32(b, 12), w = BitConverter.ToInt32(b, 16), mips = Math.Max(1, BitConverter.ToInt32(b, 28));
            string fourcc = System.Text.Encoding.ASCII.GetString(b, 84, 4);
            uint caps2 = BitConverter.ToUInt32(b, 112);
            if ((caps2 & 0xfe00) != 0xfe00) { log.Add($"{Path.GetFileName(path)}: not a cubemap"); return null; }
            (Image.Format fmt, int block, int bpp) = fourcc switch
            {
                "DXT1" => (Image.Format.Dxt1, 8, 0), "DXT3" => (Image.Format.Dxt3, 16, 0), "DXT5" => (Image.Format.Dxt5, 16, 0),
                _ => (Image.Format.Rgba8, 0, 4),
            };
            int MipBytes(int mw, int mh) => block > 0 ? Math.Max(1, (mw + 3) / 4) * Math.Max(1, (mh + 3) / 4) * block : mw * mh * bpp;
            // Godot's chain goes down to 1 x 1; the file may stop earlier, the missing levels are filled by
            // decompressing and regenerating
            int faceBytes = 0;
            for (int i = 0, mw = w, mh = h; i < mips; i++, mw = Math.Max(1, mw / 2), mh = Math.Max(1, mh / 2)) faceBytes += MipBytes(mw, mh);
            var faces = new Godot.Collections.Array<Image>();
            for (int f = 0; f < 6; f++)
            {
                var data = new byte[MipBytes(w, h)];
                Array.Copy(b, 128 + f * faceBytes, data, 0, data.Length);
                if (bpp == 4) for (int k = 0; k < data.Length; k += 4) (data[k], data[k + 2]) = (data[k + 2], data[k]);
                var img = Image.CreateFromData(w, h, false, fmt, data);
                if (img.IsCompressed()) img.Decompress();
                img.GenerateMipmaps();
                faces.Add(img);
            }
            var cube = new Cubemap();
            cube.CreateFromImages(faces);
            return cube;
        }
        catch (Exception e) { log.Add($"{Path.GetFileName(path)}: {e.Message}"); return null; }
    }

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
