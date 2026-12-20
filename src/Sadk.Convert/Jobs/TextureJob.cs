using Sadk.Engine.Assets;
using Sadk.Formats.Images;
using Sadk.Formats.Install;
using Sadk.Formats.Settings;

namespace Sadk.Convert.Jobs;

/// <summary>
/// Converts a <c>.dds</c> (docs/remake/assets.md §6.1, §6.2) through <see cref="TextureImporter"/>, by the rules of
/// <c>DdsConversion</c>; the output keeps the logical path, extension included. What a file is goes by where it lives
/// (<see cref="TextureRules"/>) and by how the settings bind it:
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

    readonly NormalMapUse normalMap;

    TextureJob(string path, NormalMapUse normalMap)
        : base(normalMap == NormalMapUse.None ? "texture:" + path : $"normalmap({normalMap}):{path}", new[] { path }) => this.normalMap = normalMap;

    public override string Kind => "texture";

    public override void Run(ConversionContext ctx) =>
        ctx.Import(this, BaseImporters.Texture, Sources[0],
            normalMap == NormalMapUse.None ? null : new Dictionary<string, string> { ["normalMap"] = normalMap.ToString() });
}
