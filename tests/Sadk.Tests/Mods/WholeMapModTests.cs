using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Game;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Objects;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Session;
using Sadk.Tests.MapEditor;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// A map with mods of its own, the whole way (docs/remake/map-editor.md §6.1, §6.3): its author has a mod with a layer of its own
/// (<c>tests/TestMods/BeaconMod</c>) and one with a tribe, uses both on the map and packs them into it; a player without either opens the
/// package, is asked, and plays it: two worlds of it run alike, a save goes on as the match did, and without the mods the match says what is
/// missing.
/// </summary>
[Collection("harmony")]
public sealed class WholeMapModTests : IDisposable
{
    const string Map = "MP_2P_steinfjord", MapPath = "maps/highlands.sadkmap";

    readonly ModTestKit author = new(), player = new();

    public void Dispose()
    {
        author.Dispose();
        player.Dispose();
    }

    [Heavy]
    [Fact]
    public void AMapWithItsOwnTribeAndItsOwnLayerIsMadePackedAndPlayedByAPlayerWithoutTheMods()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        Author(conversion);
        Collect();
        var gate = new MapGate(Files(conversion), MapConsents.Load(player.Root)) { Installed = () => new InstalledMods(player.Catalog(ModTestKit.CoreGame()), [], "") };
        var play = new MapUse(MapPath, RunsScript: true);
        var asked = gate.Decide(play);
        Assert.Equal((MapStep.Ask, "beacons"), (asked.Step, Assert.Single(asked.Set.Code).Id));

        // with the code: the match, twice, and its save
        Assert.True(gate.Answer(asked, MapAnswer.Allow));
        var all = gate.Decide(play);
        Assert.Equal(MapStep.Switch, all.Step);
        Unloads(Play(conversion, all.Set));

        // without it: the tribe, which is data, is there, and the beacons are left out and named
        var other = new MapGate(Files(conversion), MapConsents.None()) { Installed = gate.Installed };
        other.Answer(other.Decide(play), MapAnswer.Without);
        Unloads(PlayWithoutTheBeacons(conversion, other.Decide(play).Set));

        // without either mod: no match, since a player is of the missing tribe; the editor still opens the map
        var map = MatchMaps.Load(Files(conversion), MatchKit.Registry, MapPath);
        var missing = Assert.Throws<MissingTribeException>(() => MatchKit.Build(map, SetupOf(map)));
        var (slot, tribe) = Assert.Single(missing.Players);
        Assert.Equal((1, "Highlander"), (slot, map.Content.Find(BaseKinds.Tribe, tribe)?.Name));
        Assert.Equal("beacons.map", Assert.Single(map.Content.LeftOut(MatchKit.Registry, _ => false)).Key);
        Assert.NotNull(EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, map));
    }

    // a computer plays the second player, whose tribe the map fixes
    static MatchSetup SetupOf(LoadedMap map) => MatchKit.Setup(map);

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

    VirtualFileSystem Files(string conversion)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        if (Directory.Exists(Path.Combine(player.Root, "user"))) vfs.Mount(new DirectoryLayer("maps", Path.Combine(player.Root, "user")));
        return vfs;
    }

    static ModSet Load(ModTestKit kit, VirtualFileSystem vfs, ModCatalog catalog, IReadOnlyList<string> enabled)
    {
        var (order, errors) = LoadOrder.Resolve(catalog, enabled);
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    // ── The author ───────────────────────────────────────────────────────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.NoInlining)]
    void Author(string conversion)
    {
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "BeaconMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(author.ModsFolder, "beacons", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var tribe = author.Mod("highlanders", "1.2.0", "<Dependencies><Requires id=\"core.game\"/></Dependencies>");
        author.File(tribe, "defs/tribe.xml", "<Defs><Tribe key=\"highlanders\" parent=\"scots\" Name=\"Highlander\"/></Defs>");
        var catalog = author.Catalog(ModTestKit.CoreGame());
        Unloads(Make(Load(author, Files(conversion), catalog, ["beacons", "highlanders"]), catalog));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Make(ModSet set, ModCatalog catalog)
    {
        var sim = set.Mods.Single(m => m.Id == "beacons").Code.Single(a => a.GetName().Name == "BeaconMod");
        var client = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(sim)!
            .LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "testmods", "BeaconMod.Client", "bin", "BeaconMod.Client.dll"));
        using var registration = new OwnerRegistration("test.beacons");
        client.GetType("Beacons.Client.ClientEntry")!.GetMethod("Register", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [registration.To]);

        var plain = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        var c = EditorKit.Context(EditorSession.Open(set.Simulation!, set.Registry, plain), set.Mods.Single(m => m.Id == "beacons").Context);
        var section = ObjectParts.Sections.Get("beacons.section")!;
        var grid = c.Session.World.System<MapSystem>();
        var land = HexGrid.Spiral(new MapPos(grid.Width / 2, grid.Height / 2), 50).First(x => grid.InMap(x) && !grid.HasBits(x, GridBits.Water));
        int highlanders = set.Registry.Entries(BaseKinds.Tribe).Single(e => e.Key == "highlanders").Id;
        c.BeginEdit("!core.mapeditor.mode.add");
        Assert.True(section.Place(c, section.Find(c, "great")!, ObjectPlace.OfCell(land), false));
        Assert.True(c.Edit.SetPlayerTribe(1, highlanders));
        c.Edit.SetTribeFixed(1, true);
        c.EndEdit();

        var map = EditorWorlds.ExportMap(c.Session.World, c.Session.Opened);
        var note = ModUses.ToNote(c.Edit, set.Simulation, map, MapContent.None);
        Assert.Equal(new[] { ("beacons.map", "beacons"), ("highlanders", "highlanders") }, note.Rows.Select(r => (r.Key, r.Mod)).Order());
        // both chosen as carried in Mods of this map
        var plan = new ModsPlan(MapMods.None, new InstalledMods(catalog, ["beacons", "highlanders"], ""), note.Rows);
        plan.Choose("beacons", MapModUse.Carried);
        plan.Choose("highlanders", MapModUse.Carried);
        Directory.CreateDirectory(Path.Combine(player.Root, "user", "maps"));
        File.WriteAllBytes(Path.Combine(player.Root, "user", MapPath),
            MapPackages.Build("highlands", map, null, null, plan.Result.Files, null, MapFormat.Remake, plan.Result.RequiredXml(), note));
        return set;
    }

    // ── The player ───────────────────────────────────────────────────────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Play(string conversion, MapModSet mods)
    {
        var vfs = Files(conversion);
        var set = Load(player, vfs, mods.Catalog, mods.Enabled);
        Assert.Equal(new[] { "beacons 1.0.0", "highlanders 1.2.0" }, set.MatchSet.Where(m => m.Id != "core.game").Select(m => $"{m.Id} {m.Version}"));
        var map = MatchMaps.Load(vfs, set.Registry, MapPath);
        World Build() => new(set.Simulation!, SetupOf(map), new WorldInputs(set.Registry, map.Map));
        SimHost Host(World world) => new(world, new OfflineTransport(set.Simulation!.Commands), SimHostOptions.For(set));

        var (a, b) = (Host(Build()), Host(Build()));
        Assert.Empty(map.Content.LeftOut(a.World));
        Assert.Equal("highlanders", set.Registry.Entries(BaseKinds.Tribe).Single(e => e == a.World.System<PlayerTable>()[1].Tribe).Key);
        SaveGame? save = null;
        for (int t = 0; t < 400; t += 50)
        {
            a.Step(50);
            b.Step(50);
            Assert.Equal(a.World.ComputeStateHash(), b.World.ComputeStateHash());
            Assert.Equal(a.World.ComputeStateHashes(), b.World.ComputeStateHashes());
            if (t == 150) save = SaveGame.Parse(a.Save(), set.Registry);
        }

        // the save names the mods and the map as they are, and goes on as the match did
        var of = MatchMaps.ForSave(vfs, save!);
        Assert.Equal(SavedMapState.Same, of.SinceSave);
        var loaded = World.Load(set.Simulation!, set.Registry, save!);
        Assert.Empty(loaded.ChangedMods);
        var resumed = Host(loaded);
        resumed.Step(200);
        Assert.Equal(a.World.ComputeStateHashes(), resumed.World.ComputeStateHashes());
        return set;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet PlayWithoutTheBeacons(string conversion, MapModSet mods)
    {
        var vfs = Files(conversion);
        var set = Load(player, vfs, mods.Catalog, mods.Enabled);
        var map = MatchMaps.Load(vfs, set.Registry, MapPath);
        var host = new SimHost(new World(set.Simulation!, SetupOf(map), new WorldInputs(set.Registry, map.Map)),
            new OfflineTransport(set.Simulation!.Commands), SimHostOptions.For(set));
        Assert.Equal("beacons.map", Assert.Single(map.Content.LeftOut(host.World)).Key);
        host.Step(100);
        return set;
    }
}
