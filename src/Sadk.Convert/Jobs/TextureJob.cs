using Sadk.Formats.Images;

namespace Sadk.Convert.Jobs;

/// <summary>
/// Converts a <c>.dds</c> (docs/remake/assets.md §6.1, §6.2) by the rules of <c>DdsConversion</c>; the output keeps the
/// logical path, extension included. This job decides what a file is by where it lives:
/// <list type="bullet">
/// <item><description><b>UI textures keep their chain</b> (their pixels are addressed by layouts and <c>iconconfig.xml</c>): every <c>.dds</c> under
/// <c>game/gfx/</c> except the decals <c>decals.dds</c>, <c>buildingselect.dds</c> and <c>catapultTarget.dds</c>, plus
/// <c>lobby/gfx/Village_Minimap.dds</c>, <c>lobby/objects/minigame/PokerCards.dds</c> and <c>game/language/*/ui_s2logo*.dds</c>.
/// Every other texture is a 3D texture and gets its chain completed. Godot's DDS loader takes a single level or a
/// full chain only (a partial chain fails its size check; seen with Redot 26.2, a Godot 4.5 build); every UI texture of the installation has
/// one of the two.</description></item>
/// <item><description><b>Colour-index maps</b> (<c>*_colorindices_*</c>, animation-models.md §3.15) are kept exact.</description></item>
/// <item><description><c>game/animals/pig.dds</c> holds a BMP (formats-inventory.md §3.13): written as <c>game/animals/pig.png</c>.</description></item>
/// </list>
/// </summary>
sealed class TextureJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".dds"),
        (install, p) => new TextureJob(p) { Weight = install.Get(p)!.Size });

    public const string TopicBc3 = "texture: BC1 with alpha → BC3";
    public const string TopicChain = "texture: mip chain completed";
    public const string TopicExpanded = "texture: expanded to A8R8G8B8";
    public const string TopicCube = "texture: cube map kept";
    public const string TopicBmp = "texture: BMP inside a .dds → .png";

    TextureJob(string path) : base("texture:" + path, new[] { path }) { }

    public override string Kind => "texture";

    public override void Run(ConversionContext ctx)
    {
        var path = Sources[0];
        var bytes = ctx.Read(path);
        if (BmpImage.IsBmp(bytes))
        {
            ctx.Write(this, Path.ChangeExtension(path, ".png"), PictureToPng.FromBmp(bytes));
            ctx.Report.Add(TopicBmp, path);
            return;
        }
        var r = DdsConversion.Convert(bytes, completeChain: !TextureJobRules.IsUiTexture(path), colourIndexMap: TextureJobRules.IsColourIndexMap(path));
        ctx.Write(this, path, r.Bytes);
        if (r.CubeMap) ctx.Report.Add(TopicCube, path);
        if (r.Bc3MaxColourError is { } e)
            ctx.Report.Add(TopicBc3, $"{path}: largest colour error {e} on opaque texels, transparent texels up to {r.Bc3MaxTransparentError} from black");
        if (r.OutputLevels > r.SourceLevels) ctx.Report.Add(TopicChain, $"{path}: {r.OutputFormat}, {r.SourceLevels} → {r.OutputLevels} levels");
        if (r.OutputFormat == DdsFormat.A8R8G8B8 && r.SourceFormat != DdsFormat.A8R8G8B8) ctx.Report.Add(TopicExpanded, $"{path}: from {r.SourceFormat}");
    }
}

/// <summary>
/// Which textures the job treats as UI textures and colour-index maps (public for the tests).
/// </summary>
public static class TextureJobRules
{
    static readonly string[] Decals = { "game/gfx/decals.dds", "game/gfx/buildingselect.dds", "game/gfx/catapultTarget.dds" };
    static readonly string[] OtherUi = { "lobby/gfx/Village_Minimap.dds", "lobby/objects/minigame/PokerCards.dds" };

    /// <summary>
    /// UI textures keep their chain. Logical paths compare case-insensitively (assets.md §5.2).
    /// </summary>
    public static bool IsUiTexture(string path)
    {
        if (path.StartsWith("game/gfx/", StringComparison.OrdinalIgnoreCase))
            return !Decals.Any(d => d.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (OtherUi.Any(u => u.Equals(path, StringComparison.OrdinalIgnoreCase))) return true;
        var parts = path.Split('/');
        return parts.Length == 4 && parts[0].Equals("game", StringComparison.OrdinalIgnoreCase)
               && parts[1].Equals("language", StringComparison.OrdinalIgnoreCase)
               && parts[3].StartsWith("ui_s2logo", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Settler and avatar colour-index maps (animation-models.md §3.15).
    /// </summary>
    public static bool IsColourIndexMap(string path) =>
        Path.GetFileName(path).Contains("_colorindices_", StringComparison.OrdinalIgnoreCase);
}
