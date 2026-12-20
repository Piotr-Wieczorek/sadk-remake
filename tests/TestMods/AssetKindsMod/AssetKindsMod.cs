using System.Text;
using Core.Game.Rendering;
using Sadk.Convert;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Formats.Settings;
using Sadk.Presentation.Assets;

namespace AssetKindsMod;

/// <summary>
/// A client mod that opens the asset side through its context alone and keeps no handle: a kind of asset of its own
/// (<c>assetkindsmod.track</c>, <c>.trk</c>) with a loader, an importer of its raw format (<c>.rawtrk</c>, read as the <c>.trk</c> it
/// makes), an extension to the engine's texture kind (<c>.basis</c>), a kind of conversion job (<c>.lep</c> presets of the
/// installation, which the base game ignores) with an ignore rule, a reader of a section of <c>graphics.xml</c> and a
/// <c>vfs://</c> resource factory for its kind. Everything goes with the mod when it is unloaded.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public const string Kind = "assetkindsmod.track";

    public void OnLoad(ModContext ctx)
    {
        var kind = new AssetKind(Kind, ".trk", ".rawtrk");
        ctx.Register(AssetKinds.Registry, Kind, kind);
        ctx.AddAssetLoader(new AssetLoader<string>(kind, ".trk", s => Encoding.UTF8.GetString(s.ReadAllBytes())));
        ctx.AddAssetImporter(new RawTrackImporter());
        AssetKinds.AddExtension(ctx.Registrar, AssetKinds.Texture, ".basis");
        ctx.Register(ConversionKinds.Registry, "assetkindsmod.presets", new ConversionKind("assetkindsmod.presets", 1,
            new PerFileFactory(p => PerFileFactory.HasExtension(p, ".lep"), (_, p) => new PresetJob(p))));
        ctx.Register(ConversionKinds.Ignored, "assetkindsmod.backups", new IgnoreRule("*.bak", "backups of the preset tool"));
        ctx.Register(GameSettingsSections.Registry, "assetkindsmod.mist", new GameSettingsSection("assetkindsmod.mist", "graphics.xml",
            doc => doc.Root?.Element("AssetKindsModMist")?.Attribute("density")?.Value));
        ctx.Register(VfsResourceFactories.Registry, Kind, new VfsResourceFactory("Resource", _ => null));
    }
}

/// <summary>
/// The raw track format: upper-case text, imported as the <c>.trk</c> beside it in lower case.
/// </summary>
sealed class RawTrackImporter : IAssetImporter
{
    public string Name => "assetkindsmod.tracks";
    public int Version => 1;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".rawtrk" };

    public ImportResult Import(ImportSource source) =>
        new(source.Path[..^".rawtrk".Length] + ".trk", Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(source.Bytes).ToLowerInvariant()),
            new[] { new ImportNote("assetkindsmod: tracks", source.Path) });
}

/// <summary>
/// A preset of the development tools (<c>*.lep</c>) as a text file in the mod's folder of the conversion.
/// </summary>
sealed class PresetJob(string path) : ConversionJob("assetkindsmod.presets:" + path, new[] { path })
{
    public override string Kind => "assetkindsmod.presets";

    public override void Run(ConversionContext ctx) =>
        ctx.Write(this, "mods/assetkindsmod/presets/" + Path.GetFileNameWithoutExtension(path) + ".txt", ctx.Read(path));
}
