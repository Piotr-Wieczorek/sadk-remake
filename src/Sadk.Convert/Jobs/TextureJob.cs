using Sadk.Formats.Images;
using Sadk.Formats.Install;
using Sadk.Formats.Settings;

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
/// <item><description><b>Normal maps</b>: the textures the settings bind as normal maps (<c>GameSettings</c>: the terrain patterns'
/// <c>normal</c>, the streets' and crossings' <c>normal0/1</c>, the water presets' <c>normalMap0/1</c>), each with how
/// its readers sample it (<c>NormalMapUse</c>); those whose source is uncompressed become BC5 when the rules of
/// <c>DdsConversion</c> allow it. The use is part of the job's name, so a settings change that changes it converts the
/// texture again and one that does not leaves it alone.</description></item>
/// <item><description><c>game/animals/pig.dds</c> holds a BMP (formats-inventory.md §3.13): written as <c>game/animals/pig.png</c>.</description></item>
/// </list>
/// </summary>
sealed class TextureJob : ConversionJob
{
    public static readonly IJobFactory Factory = new TextureFactory();

    sealed class TextureFactory : IJobFactory
    {
        public IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed)
        {
            var normalMaps = NormalMaps(install);
            foreach (var path in unclaimed.Where(p => PerFileFactory.HasExtension(p, ".dds")).ToList())
                yield return new TextureJob(path, normalMaps.GetValueOrDefault(path)) { Weight = install.Get(path)!.Size };
        }
    }

    /// <summary>
    /// The settings files that name normal maps; the others read as absent.
    /// </summary>
    static readonly string[] NormalMapSettings = { "graphics.xml", "terrain_static_data.xml" };

    /// <summary>
    /// The textures the settings bind as normal maps, by logical path, and how the shaders read them: the terrain hands
    /// a pattern's map to Godot's <c>NORMAL_MAP</c> (z rebuilt), the street shader reads the stored z unless the map is
    /// BC5, the water shader reads its maps raw. A texture bound in several places takes the strictest use.
    /// </summary>
    static Dictionary<string, NormalMapUse> NormalMaps(Installation install)
    {
        var settings = GameSettings.Load(name =>
            NormalMapSettings.Contains(name) && install.Get("game/settings/" + name) is { } f ? GameSettings.ParseXml(install.Read(f.Path)) : null);
        var uses = new Dictionary<string, NormalMapUse>(StringComparer.OrdinalIgnoreCase);
        void Add(string? reference, NormalMapUse use)
        {
            if (reference is null) return;
            var file = OriginalReference.Readings(reference)
                .Select(p => install.Get(OriginalReference.DataFolder + "/" + p)).FirstOrDefault(f => f is not null);
            if (file is null) return;
            uses[file.Path] = uses.TryGetValue(file.Path, out var known) && known < use ? known : use;
        }
        foreach (var pattern in settings.Patterns) Add(pattern.Normal, NormalMapUse.RebuiltZ);
        if (settings.Street is { } street)
            foreach (var map in new[] { street.Normal0, street.Normal1, street.CrossingNormal0, street.CrossingNormal1 })
                Add(map, NormalMapUse.StoredZ);
        foreach (var water in settings.WaterPresets)
        {
            Add(water.NormalMap0, NormalMapUse.None);
            Add(water.NormalMap1, NormalMapUse.None);
        }
        return uses;
    }

    public const string TopicBc7 = "texture: BC1 with alpha → BC7";
    public const string TopicNormalBc5 = "texture: normal map → BC5";
    public const string TopicNormalKept = "texture: normal map kept as A8R8G8B8";
    public const string TopicChain = "texture: mip chain completed";
    public const string TopicExpanded = "texture: expanded to A8R8G8B8";
    public const string TopicCube = "texture: cube map kept";
    public const string TopicBmp = "texture: BMP inside a .dds → .png";

    readonly NormalMapUse normalMap;

    TextureJob(string path, NormalMapUse normalMap)
        : base(normalMap == NormalMapUse.None ? "texture:" + path : $"normalmap({normalMap}):{path}", new[] { path }) => this.normalMap = normalMap;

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
        var r = DdsConversion.Convert(bytes, completeChain: !TextureJobRules.IsUiTexture(path), colourIndexMap: TextureJobRules.IsColourIndexMap(path), normalMap: normalMap);
        ctx.Write(this, path, r.Bytes);
        if (r.CubeMap) ctx.Report.Add(TopicCube, path);
        if (r.TranscodeMaxColourError is { } e)
            ctx.Report.Add(TopicBc7, $"{path}: largest colour error {e} on opaque texels, transparent texels up to {r.TranscodeMaxTransparentError} from black");
        if (r.NormalMap is { } nm)
            ctx.Report.Add(nm.Bc5 ? TopicNormalBc5 : TopicNormalKept,
                $"{path}: {nm.Reason}; stored z vs rebuilt z: mean {nm.MeanZDeviation:F1}, max {nm.MaxZDeviation:F1} steps");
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
