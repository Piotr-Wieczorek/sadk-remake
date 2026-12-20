using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Game;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Objects;
using Core.MapEditor.Resize;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// A layer of a mod's own in a map, whole (src/Sdk/README.md; <c>tests/TestMods/BeaconMod</c>): the mod loaded behind core.game as a
/// player's, its section of the editor's object list registered by its client part. Beacons are placed, undone and done again,
/// saved, opened without the mod (kept to the byte) and with it, moved by a resize, taken off for the Original format, and in a
/// match they do their work and come back from its save.
/// </summary>
[Collection("harmony")]
public sealed class ModSectionTests : IDisposable
{
    const string Map = "MP_2P_steinfjord", SectionId = "beacons.map";

    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Heavy]
    [Fact]
    public void AModsLayerGoesTheWholeWay()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var set = Load(conversion);
        Play(set);
        Assert.Null(ObjectParts.Sections.Get("beacons.section"));
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(string conversion)
    {
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "BeaconMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "beacons", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(ModTestKit.CoreGame()), ["beacons"]);
        Assert.Empty(errors);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    // the client part into the mod's load context, its section registered as its entry does (core.game's client entry needs a
    // running Godot, so the test loads no client code through the mod set)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static IDisposable RegisterClient(ModSet set)
    {
        var sim = set.Mods.Single(m => m.Id == "beacons").Code.Single(a => a.GetName().Name == "BeaconMod");
        var client = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(sim)!
            .LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "testmods", "BeaconMod.Client", "bin", "BeaconMod.Client.dll"));
        var registration = new OwnerRegistration("test.beacons");
        client.GetType("Beacons.Client.ClientEntry")!.GetMethod("Register", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [registration.To]);
        return registration;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void Play(ModSet set)
    {
        using var registration = RegisterClient(set);
        var section = ObjectParts.Sections.Get("beacons.section")!;
        var mod = set.Mods.Single(m => m.Id == "beacons").Context;
        EditorContext Open(LoadedMap map) => EditorKit.Context(EditorSession.Open(set.Simulation!, set.Registry, map), mod);
        static string? Layer(S2mMap map) => map.Sections.Find(SectionId) is { } s ? System.Text.Encoding.UTF8.GetString(s.Bytes) : null;
        static string? LayerOf(EditorContext c) => Layer(EditorWorlds.ExportMap(c.Session.World, c.Session.Opened));

        // ── placed and undone ──
        var plain = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        var c = Open(plain);
        var great = section.Find(c, "great")!;
        var small = section.Find(c, "small")!;
        // two cells on land that no player sees at the start
        var unseen = new World(set.Simulation!, MatchKit.Setup(plain), new WorldInputs(set.Registry, plain.Map));
        var grid = unseen.System<MapSystem>();
        var players = unseen.System<PlayerTable>().ActivePlayers.Select(p => p.Index).ToList();
        Assert.Equal(2, players.Count);
        var land = HexGrid.Spiral(new MapPos(grid.Width / 2, grid.Height / 2), 50).Where(x => grid.InMap(x) && !grid.HasBits(x, GridBits.Water)
            && players.All(p => !grid.IsExplored(x, p))).ToList();
        MapPos a = land[0], b = land.First(x => HexGrid.Distance(x, a) > 20);
        var water = HexGrid.Spiral(a, 60).First(x => grid.InMap(x) && grid.HasBits(x, GridBits.Water));
        c.BeginEdit("!core.mapeditor.mode.add");
        Assert.True(section.Place(c, great, ObjectPlace.OfCell(a), false));
        Assert.False(section.Place(c, small, ObjectPlace.OfCell(a), false));
        Assert.True(section.Place(c, small, ObjectPlace.OfCell(b), false));
        Assert.False(section.Place(c, great, ObjectPlace.OfCell(water), false));
        c.EndEdit();
        var layer = LayerOf(c);
        Assert.Contains($"x=\"{a.X}\" y=\"{a.Y}\" range=\"12\"", layer);
        Assert.Equal("great", section.At(c, ObjectPlace.OfCell(a))!.Id);
        Assert.True(c.Undo());
        Assert.Null(LayerOf(c));
        Assert.Null(section.At(c, ObjectPlace.OfCell(a)));
        Assert.True(c.Redo());
        Assert.Equal(layer, LayerOf(c));

        // taken away as Remove and Select do, and back
        c.BeginEdit("!core.mapeditor.mode.remove");
        Assert.Equal(1, section.Take(c, new ObjectArea([a, b]), id => id == "small"));
        Assert.Equal(1, ObjectTools.TakeObjects(c, new ObjectArea([a, b])));
        c.EndEdit();
        Assert.Null(LayerOf(c));
        c.Undo();
        Assert.Equal(layer, LayerOf(c));

        // ── saved, opened without the mod and with it ──
        var saved = Save(c.Session, set.Registry, "beacons");
        Assert.Equal(layer, Layer(saved.Map));
        Assert.Equal(("beacons", 1), (saved.Map.Sections.Find(SectionId)!.Owner, saved.Map.Sections.Find(SectionId)!.Version));
        var without = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, saved);
        Assert.Equal(SectionId, Assert.Single(without.World.KeptSections).Id);
        without.Edit.Begin("raise");
        without.Edit.SetHeight(new FinePos(8, 8), 500);
        without.History.Add(without.Edit.End());
        var again = Open(Save(without, MatchKit.Registry, "edited"));
        Assert.Empty(again.Session.World.KeptSections);
        Assert.Equal(layer, LayerOf(again));
        Assert.Equal("small", section.At(again, ObjectPlace.OfCell(b))!.Id);

        // ── resized, and set to the Original format ──
        int w = again.Map.Width, h = again.Map.Height;
        var resized = MapResize.Run(again.Session, new ResizePlan(w, h, w, h) { OffsetX = -4, OffsetY = -2 }, set.Simulation!, set.Registry).Session;
        Assert.Equal("great", section.At(EditorKit.Context(resized, mod), ObjectPlace.OfCell(new MapPos(a.X - 4, a.Y - 2)))!.Id);
        Assert.Contains(MapSectionParts.Survey(again), u => u is { Text: MapSectionParts.ObjectsText, Count: 2, Name: "!beacons.section" });
        FormatDialog.Set(again, MapFormat.Original);
        Assert.Null(LayerOf(again));
        Assert.Equal("!core.mapeditor.remakeonly", ObjectTools.WhyNot(again, section, great));
        Assert.True(again.Undo());
        Assert.Equal(layer, LayerOf(again));

        // ── in a match: each beacon shows its land to every player, and a save brings the beacons back ──
        Assert.All(players, p => Assert.False(grid.IsExplored(a, p)));
        var world = new World(set.Simulation!, MatchKit.Setup(saved), new WorldInputs(set.Registry, saved.Map));
        var map = world.System<MapSystem>();
        Assert.All(players, p => Assert.True(map.IsExplored(a, p) && map.IsExplored(b, p)));
        var host = new Sadk.Session.SimHost(world, new Sadk.Session.OfflineTransport(set.Simulation!.Commands), Sadk.Session.SimHostOptions.For(set));
        host.Step(20);
        var save = SaveGame.Parse(host.Save(), set.Registry);
        var loaded = World.Load(set.Simulation!, set.Registry, save);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        var out_ = new S2mMap();
        loaded.ExportSections(out_);
        Assert.Equal(layer, Layer(out_));
    }

    // the map saved as the editor's package and read back as the game reads it
    LoadedMap Save(EditorSession s, Sadk.Engine.Registry.Registry registry, string name)
    {
        var folder = Path.Combine(kit.Root, "maps");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".sadkmap"),
            MapPackages.Build(name, EditorWorlds.ExportMap(s.World, s.Opened), null, null, new Dictionary<string, byte[]>(), null));
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, folder));
        return MatchMaps.Load(vfs, registry, EditorMaps.LogicalPath(name));
    }
}
