using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Rendering.Terrain;
using Core.MapEditor;
using Core.MapEditor.Content;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Images;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map's own content the whole way (docs/remake/map-editor.md §4.4, §4.2): the content mod the editor writes travels in the package,
/// loads without a question (data only), gives the registry its texture and sound; the editor paints the texture (its ground flags give the
/// cells' bits) and places the sound; a match on the saved map has both, the terrain has the texture's record with its stored pictures, the
/// sound's file is where the game looks for it; a changed texture's flags reach the cells; the Original format replaces both, undone to the
/// byte; without the content mod Check map names what is missing.
/// </summary>
[Collection("harmony")]
public sealed class ContentMatchTests : IDisposable
{
    const string Map = "MP_2P_steinfjord", MapPath = "maps/owncontent.sadkmap";
    static readonly Guid MapId = new("00112233445566778899aabbccddeeff");

    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    static OwnContent Content()
    {
        var maps = TextureMaking.Maps(ContentTextureTests.Stones(32), ReliefSource.Generated, null, ReliefSource.Generated, null, 8);
        var ore = TextureMaking.Make(new OwnTexture
        {
            Key = "ore", Names = new SortedDictionary<string, string> { ["en"] = "Ore ground" }, ForMining = true, TexScale = 0.1f,
            NrmScale = 0.1f, Depth = 0.3f, Picture = [],
        }, maps);
        var wind = new OwnSound { Key = "wind", Names = new SortedDictionary<string, string> { ["en"] = "Wind" }, Audio = ContentTextureTests.WavTone(), Extension = "wav", Range = 30 };
        return new OwnContent(OwnContent.IdOf(MapId), [ore], [wind]);
    }

    [Fact]
    public void AMapsOwnTextureAndSoundAreDrawnKeptAndHeardInItsMatch()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var content = Content();
        // the package as the editor's first save of the content writes it (the map still without it)
        var plain = MatchKit.Map(Map);
        Write(EditorWorlds.ExportMap(EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, plain).World, plain.Map), content.ApplyTo(MapMods.None));
        Assert.True(Same(content.ApplyTo(MapMods.None).Files, Content().ApplyTo(MapMods.None).Files));

        var set = Edit(conversion, content);
        Unloads(set);
        Collect();
        Unloads(Play(conversion, content));
    }

    // ── The editor: opened again with the content loaded, painted, placed, a texture's flags changed, the Original format ──

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Edit(string conversion, OwnContent content)
    {
        var (set, vfs) = Load(conversion);
        var ore = set.Registry.Get(BaseKinds.Pattern, content.KeyOf("ore"));
        var wind = set.Registry.Get(BaseKinds.Sound, content.KeyOf("wind"));
        Assert.Equal((true, false, "!" + content.ModId + ".ore"), (ore.As<PatternDef>().ForMining, ore.As<PatternDef>().ForBuilding, ore.As<PatternDef>().Name));
        Assert.Equal((SoundType.Ambient, 30f, true), (wind.As<SoundDef>().Type, wind.As<SoundDef>().Distance2D, wind.As<SoundDef>().Looping));

        var loaded = MatchMaps.Load(vfs, set.Registry, MapPath);
        var s = EditorSession.Open(set.Simulation!, set.Registry, loaded);
        s.SetMods(MapMods.Read(vfs.ReadAllBytes(vfs.Find(MapPath)!)));
        Assert.Equal(content.Files().Keys, s.OwnContent!.Files().Keys);
        var c = EditorKit.Context(s);
        var grid = s.World.System<MapSystem>();
        var cells = Cells(grid);
        c.BeginEdit("paint");
        foreach (var cell in cells) c.Edit.SetPattern(cell, ore.Id);
        c.Edit.AddAmbient(wind.Id, cells[0]);
        c.EndEdit();
        // mining ground: the mining bit, no building ground (S 00673050)
        Assert.All(cells, cell => Assert.Equal((true, false), (grid.HasBits(cell, GridBits.Mining), grid.HasBits(cell, GridBits.Buildable))));
        Assert.Empty(ContentChecks.Run(Input(s, set.Registry)));

        // the texture changed to building ground: the cells get the new flags' bits at once, one undo step before the content
        var applied = new List<OwnContent>();
        typeof(EditorContext).GetProperty("ContentApplier", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(c,
            (Func<OwnContent, string, bool, string>)((own, done, _) => { applied.Add(own); s.SetMods(own.ApplyTo(s.Mods)); return done; }));
        var changed = s.OwnContent!.Texture("ore")! with { ForMining = false, ForBuilding = true };
        OwnContentEdits.Keep(c, changed);
        Assert.True(Assert.Single(applied).Texture("ore")!.ForBuilding);
        Assert.All(cells.Where(x => !grid.HasBits(x, GridBits.Blocked)), cell => Assert.False(grid.HasBits(cell, GridBits.Mining)));
        s.History.Undo();
        s.History.Undo();
        Assert.All(cells, cell => Assert.True(grid.HasBits(cell, GridBits.Mining)));
        Assert.False(s.OwnContent!.Texture("ore")!.ForBuilding);
        var map = EditorWorlds.ExportMap(s.World, s.Opened);
        Write(map, s.Mods);

        // the Original format: the texture by a base one of its flags, the sound away, the content mod dropped; one undo step, to the byte
        var before = S2mWriter.Write(map);
        var survey = FormatDialog.Survey(c);
        Assert.Contains(survey.Notes, n => n.Key == "!core.mapeditor.format.note.owncontent");
        Assert.Equal(new[] { ore.Key, wind.Key }, survey.Uses.Select(u => u.Entry.Key));
        var instead = FormatDialog.DefaultReplacement(c, survey.Uses[0])!;
        Assert.True(instead.As<PatternDef>() is { ForMining: true, Blocked: false, ForBuilding: false });
        Assert.DoesNotContain(RemakeOnly.Replacements(set.Registry, survey.Uses[1], set.Simulation), e => e.As<SoundDef>().Type != SoundType.Ambient);
        FormatDialog.Set(c, MapFormat.Original);
        Assert.All(cells, cell => Assert.Equal(instead.Id, grid.PatternAt(cell)));
        Assert.DoesNotContain(s.Edit.Ambients, a => a.Sound == wind.Id);
        Assert.Null(s.OwnContent);
        s.History.Undo();
        Assert.Equal(before, S2mWriter.Write(EditorWorlds.ExportMap(s.World, s.Opened)));
        Assert.NotNull(s.OwnContent);

        // without the content mod the map's cells name what is missing
        var bare = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchMaps.Load(vfs, MatchKit.Registry, MapPath));
        var problems = ContentChecks.Run(Input(bare, MatchKit.Registry)).ToList();
        Assert.Equal(2, problems.Count);
        Assert.All(problems, p => Assert.Equal(ProblemLevel.Error, p.Level));
        Assert.Contains(problems[0].Cell, cells.Cast<MapPos?>());
        Assert.Equal(cells[0], problems[1].Cell);
        return set;
    }

    // ── The match ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Play(string conversion, OwnContent content)
    {
        var (set, vfs) = Load(conversion);
        var ore = set.Registry.Get(BaseKinds.Pattern, content.KeyOf("ore"));
        var wind = set.Registry.Get(BaseKinds.Sound, content.KeyOf("wind"));
        var map = MatchMaps.Load(vfs, set.Registry, MapPath);
        var world = new World(set.Simulation!, MatchKit.Setup(map), new WorldInputs(set.Registry, map.Map));
        var grid = world.System<MapSystem>();
        var cells = Cells(grid);
        Assert.All(cells, cell => Assert.Equal((ore.Id, true), (grid.PatternAt(cell), grid.HasBits(cell, GridBits.Mining))));
        Assert.Contains(world.System<AmbientSystem>().Ambients, a => a.Sound == wind.Id && a.Cell == cells[0]);

        // the terrain draws it: a record of its own, its pictures where the game looks for them, in the stored formats
        var settings = GameSettings.Load(name => set.Documents!.Get($"game/settings/{name}"));
        var records = TerrainMesher.BuildRecords(set.Registry.EntriesById(BaseKinds.Pattern).Select(e => (e.Id, (e.Definition as PatternDef)?.GfxName)), settings.Patterns);
        var record = records.Single(r => r.MapPatternId == ore.Id);
        Assert.Equal((content.TexturePath("ore"), 0.1f, 0.3f), (record.Pattern!.Texture, record.Pattern.TexScale[0], record.Pattern.ParallaxHeight));
        Assert.Equal(DdsFormat.Bc7, DdsFile.Parse(vfs.ReadAllBytes(vfs.Resolve(record.Pattern.Texture!, AssetKinds.Texture)!)).Format);
        Assert.Equal(DdsFormat.Bc5, DdsFile.Parse(vfs.ReadAllBytes(vfs.Resolve(record.Pattern.Normal!, AssetKinds.Texture)!)).Format);
        Assert.Equal(DdsFormat.Bc4, DdsFile.Parse(vfs.ReadAllBytes(vfs.Resolve(record.Pattern.Depth!, AssetKinds.Texture)!)).Format);
        // the sound's file, as the audio service finds a record's file names
        var file = Assert.Single(wind.As<SoundDef>().FileNames);
        Assert.Equal(ContentTextureTests.WavTone(), vfs.ReadAllBytes(vfs.Resolve(file, AssetKinds.Sound)!));
        // its name in the mod's text table, as the game's texts read it
        var text = new Sadk.Engine.Text.TextService(vfs, "en", "en");
        Assert.Equal("Ore ground", text.Fetch(ore.As<PatternDef>().Name));
        return set;
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    static List<MapPos> Cells(MapSystem grid) =>
        HexGrid.Spiral(new MapPos(grid.Width / 2, grid.Height / 2), 60)
            .Where(x => grid.InMap(x) && !grid.HasBits(x, GridBits.Water | GridBits.Blocked | GridBits.Cliff)).Take(12).ToList();

    static MapCheckInput Input(EditorSession s, Sadk.Engine.Registry.Registry registry) =>
        new(s.World, EditorWorlds.ExportMap(s.World, s.Opened), registry) { Mods = s.Mods, Catalog = s.World.Catalog };

    void Write(S2mMap map, MapMods mods)
    {
        Directory.CreateDirectory(Path.Combine(kit.Root, "user", "maps"));
        File.WriteAllBytes(Path.Combine(kit.Root, "user", MapPath), MapPackages.Build("owncontent", map, null, null, mods.Files, null, MapFormat.Remake, mods.RequiredXml()));
    }

    (ModSet Set, VirtualFileSystem Vfs) Load(string conversion)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        vfs.Mount(new DirectoryLayer("maps", Path.Combine(kit.Root, "user")));
        var gate = new MapGate(vfs, MapConsents.None()) { Installed = () => new InstalledMods(kit.Catalog(ModTestKit.CoreGame()), [], "") };
        var decided = gate.Decide(new MapUse(MapPath, RunsScript: true));
        // data only: nobody is asked
        Assert.Equal(MapStep.Switch, decided.Step);
        var (order, errors) = LoadOrder.Resolve(decided.Set.Catalog, decided.Set.Enabled);
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return (set, vfs);
    }

    static bool Same(IReadOnlyDictionary<string, byte[]> a, IReadOnlyDictionary<string, byte[]> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v.AsSpan().SequenceEqual(kv.Value));

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    static void Unloads(ModSet set)
    {
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }
}
