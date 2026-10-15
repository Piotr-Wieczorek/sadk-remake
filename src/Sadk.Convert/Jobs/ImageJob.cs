using Sadk.Formats.Images;

namespace Sadk.Convert.Jobs;

/// <summary>
/// Converts <c>.tga</c> and <c>.bmp</c> pictures to <c>.png</c> (docs/remake/assets.md §6.1): top-left origin, the texels exact
/// (colour ramps and the building colour map are point-sampled tables), RGB for 24-bit, RGBA for 32-bit TGA, grey
/// for 8-bit greyscale TGA, RGB for BMP (BI_RGB's fourth byte is unused). The encrypted <c>.png</c>
/// (<c>game/gfx/timedgoodbutton.png</c>) is written decrypted. The output keeps the folders and spelling; only the
/// extension becomes <c>.png</c>.
/// <para>
/// Not claimed here: font pages (files under a <c>fonts/</c> folder; the font job takes them with their <c>.fnt</c>) and map
/// previews (a <c>.bmp</c> beside an <c>.s2m</c> of the same name; the map job puts them into the map package).
/// </para>
/// </summary>
sealed class ImageJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".tga", ".bmp", ".png") && !IsFontPage(p),
        (install, p) => IsMapPreview(install, p) ? null : new ImageJob(p) { Weight = install.Get(p)!.Size });

    ImageJob(string path) : base("image:" + path, new[] { path }) { }

    public override string Kind => "image";

    public override void Run(ConversionContext ctx)
    {
        var path = Sources[0];
        var bytes = ctx.Read(path);
        if (PerFileFactory.HasExtension(path, ".png"))
        {
            if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != (byte)'P' || bytes[2] != (byte)'N' || bytes[3] != (byte)'G')
                throw new InvalidDataException($"{path}: no PNG inside");
            ctx.Write(this, path, bytes);
            return;
        }
        var png = PerFileFactory.HasExtension(path, ".tga") ? PictureToPng.FromTga(bytes) : PictureToPng.FromBmp(bytes);
        ctx.Write(this, Path.ChangeExtension(path, ".png"), png);
    }

    static bool IsFontPage(string path) =>
        path.Split('/')[..^1].Any(f => f.Equals("fonts", StringComparison.OrdinalIgnoreCase));

    static bool IsMapPreview(Installation install, string path) =>
        PerFileFactory.HasExtension(path, ".bmp") && install.Get(Path.ChangeExtension(path, ".s2m")) is not null;
}
