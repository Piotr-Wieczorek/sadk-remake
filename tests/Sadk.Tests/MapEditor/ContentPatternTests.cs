using System.Runtime.CompilerServices;
using Core.Game.Rendering.Terrain;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Formats.Images;
using Sadk.Formats.Settings;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// A mod's own ground texture is drawable through the open path (docs/remake/renderer.md §10.4; map-editor.md §4.4): the data-only test
/// mod <c>tests/TestMods/GroundMod</c> defines a pattern (its flags and minimap colour, <c>defs/patterns.xml</c>) and the
/// <c>&lt;Pattern&gt;</c> that draws it (its pictures and terrain type data, merged into <c>terrain_static_data.xml</c>); the terrain's
/// records give it a drawable record after every base pattern's, whose records keep their order and textures.
/// </summary>
[Collection("harmony")]
public sealed class ContentPatternTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Fact]
    public void AModsTextureHasARecordAndTheBaseGamesKeepTheirs()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        using var vfs = new VirtualFileSystem();
        var set = Load(conversion, vfs);
        Check(set, vfs);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(string conversion, VirtualFileSystem vfs)
    {
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "GroundMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "groundmod", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var catalog = kit.Catalog(ModTestKit.CoreGame());
        Assert.False(catalog.Find("groundmod")!.HasCode);
        var (order, errors) = LoadOrder.Resolve(catalog, ["groundmod"]);
        Assert.Empty(errors);
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Check(ModSet set, VirtualFileSystem vfs)
    {
        var r = set.Registry;
        var slate = r.Get(BaseKinds.Pattern, "groundmod.slate");
        Assert.Equal("groundmod", slate.Owner);
        var def = slate.As<PatternDef>();
        Assert.Equal((true, true, false, false, new Rgba(104, 112, 128, 255), "groundmod.slate"),
            (def.ForBuilding, def.ForPlanting, def.Blocked, def.ForMining, def.MiniMapColor, def.GfxName));

        // the presentation documents merge the mod's <Pattern> after the base game's
        var settings = GameSettings.Load(name => set.Documents!.Get($"game/settings/{name}"));
        var own = Assert.Single(settings.Patterns, p => p.Name == "groundmod.slate");
        Assert.Equal(settings.Patterns.Count - 1, own.Rank);
        Assert.Equal(("game/map/textures/groundmod/slate.dds", 0.12f, 0), (own.Texture, own.TexScale[0], own.Type));

        var records = Records(r, settings);
        var record = records.Single(x => x.MapPatternId == slate.Id);
        Assert.Same(own, record.Pattern);
        Assert.Same(own, record.TextureSource);

        // the base game's records: the same patterns with the same textures, drawn in the same order as without the mod; the mod's
        // pattern, not an alias, comes after the base game's patterns by its rank and before their aliases (S 006bb3a0)
        var baseSettings = GameSettings.Load(name => MatchKit.Vfs.Find($"game/settings/{name}") is { } e
            ? System.Xml.Linq.XDocument.Load(MatchKit.Vfs.Open(e)) : null);
        var before = Records(MatchKit.Registry, baseSettings);
        var after = records.Where(x => x.MapPatternId != slate.Id).OrderBy(x => x.Order).ToList();
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(before.OrderBy(x => x.Order).Select(x => (x.MapPatternId, x.Pattern?.Name, x.TextureSource?.Texture)),
            after.Select(x => (x.MapPatternId, x.Pattern?.Name, x.TextureSource?.Texture)));
        Assert.Equal(before.Count(x => x.Pattern is { Alias: null }), record.Order);

        // its pictures are found where the terrain looks for them, in the converter's forms
        var picture = vfs.Resolve(own.Texture!, AssetKinds.Texture);
        Assert.NotNull(picture);
        Assert.Equal(DdsFormat.Bc7, DdsFile.Parse(vfs.ReadAllBytes(picture!)).Format);
        Assert.Equal(DdsFormat.Bc5, DdsFile.Parse(vfs.ReadAllBytes(vfs.Resolve(own.Normal!, AssetKinds.Texture)!)).Format);
    }

    static List<TerrainRecord> Records(Sadk.Engine.Registry.Registry registry, GameSettings settings) =>
        TerrainMesher.BuildRecords(registry.EntriesById(BaseKinds.Pattern).Select(e => (e.Id, (e.Definition as PatternDef)?.GfxName)), settings.Patterns);
}
