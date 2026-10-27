using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Core.Game.Rendering.Objects;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Lua;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The parts of core.game's map objects without Godot types (docs/remake/renderer.md §4.2, §7.5, §12): dense slots,
/// the shader map and the visuals document, and the placement against the testbed viewer's results.
/// </summary>
public sealed class MapObjectsTests
{
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
    static string CoreGameAssets => Path.Combine(Repo(), "src", "Base", "core.game", "assets");

    // ── Dense slots (renderer.md §4.2) ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void RemovingMovesTheLastKeyIntoTheFreedSlot()
    {
        var s = new DenseSlots<string>();
        Assert.Equal(0, s.Add("a"));
        Assert.Equal(1, s.Add("b"));
        Assert.Equal(2, s.Add("c"));
        var r = s.Remove("a");
        Assert.Equal(new SlotRemoval(0, 2), r);
        Assert.Equal(2, s.Count);
        Assert.Equal("c", s[0]);
        Assert.True(s.TryGetSlot("c", out int slot) && slot == 0);
        Assert.Equal("b", s[1]);
    }

    [Fact]
    public void RemovingTheLastKeyMovesNothing()
    {
        var s = new DenseSlots<int>();
        s.Add(1);
        s.Add(2);
        Assert.Equal(new SlotRemoval(1, -1), s.Remove(2));
        Assert.Equal(1, s.Count);
        Assert.Throws<KeyNotFoundException>(() => s.Remove(2));
        Assert.Throws<ArgumentException>(() => s.Add(1));
    }

    [Fact]
    public void SlotsStayDenseUnderManyChanges()
    {
        var s = new DenseSlots<int>();
        var live = new HashSet<int>();
        var rng = new Random(5);
        for (int i = 0; i < 2000; i++)
        {
            if (live.Count > 0 && rng.Next(3) == 0)
            {
                int k = live.ElementAt(rng.Next(live.Count));
                s.Remove(k);
                live.Remove(k);
            }
            else if (live.Add(i)) s.Add(i);
            Assert.Equal(live.Count, s.Count);
        }
        for (int slot = 0; slot < s.Count; slot++)
            Assert.True(s.TryGetSlot(s[slot], out int back) && back == slot);
        Assert.Equal(live.OrderBy(x => x), Enumerable.Range(0, s.Count).Select(i => s[i]).OrderBy(x => x));
    }

    // ── Shader map and visuals (renderer.md §5, §7.5) ───────────────────────────────────────────────────────

    static ShaderMap ShippedShaderMap() => ShaderMap.Parse(XDocument.Load(Path.Combine(CoreGameAssets, "shaders", "fx-map.xml")));

    [Fact]
    public void EveryShaderTheMapNamesExists()
    {
        foreach (var e in ShippedShaderMap().Entries)
            foreach (var path in e.Shaders.Values)
                Assert.True(File.Exists(Path.Combine(CoreGameAssets, path)), $"{e.Id}: {path}");
    }

    [Fact]
    public void ATypedEntryWinsAndStatesFallBack()
    {
        var map = ShippedShaderMap();
        Assert.Equal("doodads_shader.fx:routeBuoy", map.Find("DOODADS_SHADER.FX", "routeBuoy")!.Id);
        Assert.Equal("doodads_shader.fx", map.Find("doodads_shader.fx", "tree")!.Id);
        Assert.Null(map.Find("no_such_shader.fx", null));
        var stone = map.Find("stone_shader.fx", "stone")!;
        Assert.Equal("shaders/objects/stone.gdshader", stone.ShaderFor(ObjectPass.Cutout));       // cutout → opaque
        var tree2 = map.Find("tree_shader2.fx", "tree")!;
        Assert.True(tree2.PassBlend);
        Assert.Equal("shaders/objects/tree2_cutout.gdshader", tree2.ShaderFor(ObjectPass.Opaque));  // opaque → cutout
        Assert.Equal("shaders/objects/tree2_blend.gdshader", tree2.ShaderFor(ObjectPass.Add));      // add → blend
        Assert.Equal("shaders/objects/stone.gdshader", stone.ShaderFor(ObjectPass.Add));            // add → … → opaque
    }

    [Fact]
    public void TheVisualsDocumentOverridesTheOriginalsConstants()
    {
        var shipped = MapObjectVisuals.Parse(XDocument.Load(Path.Combine(CoreGameAssets, "visuals", "map-objects.xml")));
        Assert.Equal("RouteBuoy", shipped.Fixed("seaRouteEnd")!.Element);
        Assert.True(shipped.Fixed("harbor")!.StreetShift);
        Assert.Equal("mapobject.tree", shipped.KindOfType("tree"));
        Assert.Null(shipped.KindOfType("extended"));
        var patched = MapObjectVisuals.Parse(XDocument.Parse("<MapObjectVisuals><Fixed id=\"harbor\" element=\"my_harbor\"/></MapObjectVisuals>"));
        Assert.Equal(new FixedElement("harbor", "my_harbor", false), patched.Fixed("harbor"));
        Assert.Equal("RouteBuoy", patched.Fixed("seaRouteEnd")!.Element);
    }

    [Fact]
    public void TheHarbourPlaceHasTheOriginalsGroundDecal()
    {
        // Harborplace::ctor S 006db7a0 adds "[data]/buildings/Harbour_decal.KEX" (S 007fc234) for object kind 9, type "harbor"
        var shipped = MapObjectVisuals.Parse(XDocument.Load(Path.Combine(CoreGameAssets, "visuals", "map-objects.xml")));
        Assert.Equal("[data]/buildings/Harbour_decal.KEX", shipped.GroundDecalOf("harbor"));
        foreach (var type in new[] { "flag", "tree", "stone", "wheatField", "gate", "routeBuoy" })
            Assert.Null(shipped.GroundDecalOf(type));
        Assert.Null(shipped.GroundDecalOf(null));
        // a mod's document gives any type one
        var modded = MapObjectVisuals.Parse(XDocument.Parse("<MapObjectVisuals><Type id=\"gate\" kind=\"mapobject.gate\" groundDecal=\"mods/x/plot.glb\"/></MapObjectVisuals>"));
        Assert.Equal("mods/x/plot.glb", modded.GroundDecalOf("gate"));
        Assert.Null(modded.GroundDecalOf("harbor"));
    }

    // ── Placement (renderer.md §12) ─────────────────────────────────────────────────────────────────────────

    static LandscapeElement Element(string name, bool meshNone = false) => new()
    {
        Name = name, Mesh = name + ".kex", Shader = "doodads_shader.fx", MeshNone = meshNone,
        Rot = new float[] { 0, 360 }, ScaleX = new float[] { 1, 2 }, ScaleY = new float[] { 1, 2 }, ScaleZ = new float[] { 1, 2 },
        Offset = new float[] { 0, 0 },
    };

    static PlacementGrid FlatGrid(S2mMap m) => new(m.VertexWidth, m.VertexHeight, 1.5f, 1.2990375f, 0, 0, -0.1f, (_, _) => 1f);

    static S2mMap SmallMap()
    {
        var m = new S2mMap { Width = 8, Height = 8, VertexWidth = 32, VertexHeight = 32 };
        m.Heights = new int[32 * 32];
        var route = new ShipRoute { Id = 50, HarborA = 1, HarborB = 2 };
        route.Path.Add(new Cell(1, 1));
        route.Path.Add(new Cell(2, 2));
        m.Routes.Add(route);
        m.Harbors.Add(new Harbor { Id = 60, Cell = new Cell(3, 3) });
        m.Deposits.Add(new Deposit { PropertyId = 7, Id = 70, Growth = -1, FinePos = new Cell(4, 4) });  // not sown (growth < 0): not placed
        m.Deposits.Add(new Deposit { PropertyId = 7, Id = 71, Growth = 1, FinePos = new Cell(5, 5) });
        m.Doodads[0].Add(new Doodad { PropertyId = 8, Id = 81, FinePos = new Cell(6, 6) });
        m.Doodads[0].Add(new Doodad { PropertyId = 8, Id = 80, FinePos = new Cell(7, 7) });
        m.Doodads[2].Add(new Doodad { PropertyId = 9, Id = 10, FinePos = new Cell(8, 8) });                // unknown: no draws
        m.Spawns.Add(new Spawn(11, 90, new Cell(4, 4)));
        return m;
    }

    [Fact]
    public void ObjectsArePlacedInTheOriginalsOrderAndOnlyFoundElementsTakeDraws()
    {
        var elements = new[] { Element("buoy"), Element("harbor_place"), Element("pile"), Element("bush"), Element("spawn", meshNone: true) }
            .ToDictionary(e => e.Name);
        var names = new PlacementNames(id => id == 7 ? "pile" : null, id => id == 8 ? "bush" : id == 9 ? "nothing" : null,
            id => id == 11 ? "spawn" : null, new FixedElement("seaRouteEnd", "buoy", false), new FixedElement("harbor", "harbor_place", true));
        var m = SmallMap();
        var r = MapObjectPlacement.Place(m, elements, names, FlatGrid(m), 1f);

        Assert.Equal(new[] { "buoy", "buoy", "harbor_place", "pile", "bush", "bush", "spawn" }, r.Objects.Select(o => o.Element));
        Assert.Equal(new[] { new ObjectId(50), new ObjectId(50, 1), new ObjectId(60), new ObjectId(71), new ObjectId(80), new ObjectId(81), new ObjectId(90) },
            r.Objects.Select(o => o.Id));
        Assert.True(r.Objects[^1].MeshNone);
        Assert.Equal(1, r.Missing["nothing"]);

        // four draws per placed object, from one Park-Miller stream seeded 0x5432ACE0 (S 007cab10)
        var rng = new ParkMiller(MapObjectPlacement.Seed);
        float Unit() => (float)((rng.Next() % 1000001) / 1000000.0);
        foreach (var o in r.Objects)
        {
            float yaw = Unit() * (360 * 0.017453292f), sx = Unit() + 1, sy = Unit() + 1, sz = Unit() + 1;
            Assert.Equal(yaw, o.Yaw, 5);
            Assert.Equal((sx, sy, sz), (o.ScaleX, o.ScaleY, o.ScaleZ));
        }
    }

    [Fact]
    public void TheHarbourIsShiftedOffTheStreetAndNotWithoutAStreetWidth()
    {
        var elements = new[] { Element("harbor_place") }.ToDictionary(e => e.Name);
        var names = new PlacementNames(_ => null, _ => null, _ => null, null, new FixedElement("harbor", "harbor_place", true));
        var m = new S2mMap { Width = 8, Height = 8, VertexWidth = 32, VertexHeight = 32, Heights = new int[32 * 32] };
        m.Harbors.Add(new Harbor { Id = 1, Cell = new Cell(3, 3) });
        var grid = FlatGrid(m);
        var (vx, vy) = HexGrid.SampleVertex(new MapPos(3, 3));
        float plainZ = -grid.D3DZ(vy);
        var shifted = MapObjectPlacement.Place(m, elements, names, grid, 2f).Objects.Single();
        Assert.Equal(2f * 1.3f, MathF.Abs(shifted.Z - plainZ), 4);
        var none = MapObjectPlacement.Place(m, elements, names, grid, null);
        Assert.Equal(plainZ, none.Objects.Single().Z, 4);
        Assert.Contains(none.Missing.Keys, k => k.Contains("Street width"));
    }

    /// <summary>
    /// An entrance flag (any building's, the headquarters' included: the original has no headquarters case) is the ordinary
    /// <c>z_flag_00</c> map object (<c>Scene::OnFlagCreated</c> S 00682ca0) on the vertex (4·cx + 2·(cy&amp;1), 4·cy) of the cell
    /// one step in direction 1 from the anchor (<c>Building_AttachEntranceFlag</c> S 00557660), shifted on the original's z by
    /// 1.3 street widths: toward smaller z when the vertex hash of <c>AddInstance</c> S 0068dd40 is at most 0.5, else toward
    /// larger [known: the branch read at instruction level]. The expected signs are the hash's, worked out independently from
    /// the decompile on the 4·W+1 vertex grid; the yaw is the element's fixed 90° and the scale 1 whatever the draws are
    /// (<c>rot="90 90"</c>, no scale attributes: S 0068f200).
    /// <para>
    /// The door path ends exactly at the unshifted cell vertex (<c>BuildStraight</c> S 006e0e30: end planes through the cell
    /// positions), so whether the flag touches the path's end (a shift toward the building, as on both start headquarters of
    /// <c>sp05_icebound</c>) or stands 1.3 units past it depends on the vertex, in both games.
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(27, 43, 1, 100)]    // the start headquarters' flag of sp05_icebound, slot 0 (anchor (27,44)): hash 1.4290, onto the path
    [InlineData(64, 53, 1, 100)]    // slot 1 (anchor (64,54)): hash 1.2577
    [InlineData(100, 100, -1, 256)] // hash 0.2027
    [InlineData(101, 100, -1, 256)] // hash 0.0455
    [InlineData(100, 101, 1, 256)]  // hash 1.2723
    [InlineData(50, 60, 1, 256)]    // hash 1.4521
    public void AnEntranceFlagStandsOnItsCellVertexShiftedByTheVertexHash(int cx, int cy, int sign, int mapSize)
    {
        var flag = new LandscapeElement
        {
            Name = "z_flag_00", Mesh = "flag.kex", Shader = "flag_shader.fx", Type = "flag",
            Rot = new float[] { 90, 90 }, ScaleX = new float[] { 1, 1 }, ScaleY = new float[] { 1, 1 }, ScaleZ = new float[] { 1, 1 },
            Offset = new float[] { 0, 0 },
        };
        var names = new PlacementNames(_ => null, _ => null, _ => null, null, null, Flag: new FixedElement("flag", "z_flag_00", true));
        int vw = 4 * mapSize + 1;
        var m = new S2mMap { Width = mapSize, Height = mapSize, VertexWidth = vw, VertexHeight = vw, Heights = new int[vw * vw] };
        var grid = FlatGrid(m);
        var placer = new MapObjectPlacer(new Dictionary<string, LandscapeElement> { ["z_flag_00"] = flag }, names, grid, 1f);
        var (vx, vy) = HexGrid.SampleVertex(new MapPos(cx, cy));
        var o = placer.Place(new PlacementRequest(new ObjectId(1), MapObjectList.Flag, 0, 0, vx, vy, "flag", 0))!;
        Assert.Equal(grid.D3DX(vx, vy), o.X, 4);
        Assert.Equal(-(grid.D3DZ(vy) + sign * 1.3f), o.Z, 4);   // Godot's z is the original's z negated
        Assert.Equal(MathF.PI / 2, o.Yaw, 4);
        Assert.Equal((1f, 1f, 1f), (o.ScaleX, o.ScaleY, o.ScaleZ));
    }

    /// <summary>
    /// The shipped map MP_2P_steinfjord: the testbed viewer's report for it is "4838 objects drawn" with no missing
    /// element, with the gfx names of the registry the original's property scripts build.
    /// </summary>
    [InstallationFact]
    public void SteinfjordPlacesWhatTheViewerDraws()
    {
        var data = Path.Combine(InstallationFactAttribute.Root, "data");
        var registry = Base.ShippedPropertyScriptsTests.FrozenRegistry();
        var settings = GameSettings.Load(data);
        var map = MatchMaps.Parse(SadkContainer.ReadFile(Path.Combine(data, "game", "maps", "Freegamemaps", "MP_2P_steinfjord.s2m")), registry);
        var visuals = MapObjectVisuals.Parse(XDocument.Load(Path.Combine(CoreGameAssets, "visuals", "map-objects.xml")));
        string? Gfx<T>(string kind, int id, Func<T, string> gfx) where T : class =>
            registry.TryGetById(kind, id, out var e) && e.Definition is T d ? gfx(d) : null;
        var names = new PlacementNames(
            id => Gfx<DepositDef>(BaseKinds.Deposit, id, d => d.GfxName),
            id => Gfx<DoodadDef>(BaseKinds.Doodad, id, d => d.GfxName),
            id => Gfx<SpawnPointTypeDef>(BaseKinds.SpawnPointType, id, d => d.GfxName),
            visuals.Fixed("seaRouteEnd"), visuals.Fixed("harbor"));
        var r = MapObjectPlacement.Place(map, settings.Elements, names, FlatGrid(map), settings.StreetWidth);
        Assert.Equal(4838, r.Objects.Count(o => !o.MeshNone));
        Assert.Empty(r.Missing);
        Assert.Equal(r.Objects.Count, r.Objects.Select(o => o.Id).Distinct().Count());
    }

    /// <summary>
    /// Every object shader the shipped <c>map_objects.xml</c> names has an entry in core.game's shader map.
    /// </summary>
    [InstallationFact]
    public void EveryShippedObjectShaderIsMapped()
    {
        var settings = GameSettings.Load(Path.Combine(InstallationFactAttribute.Root, "data"));
        var map = ShippedShaderMap();
        foreach (var e in settings.Elements.Values)
            Assert.True(map.Find(e.Shader, e.Type) is not null, $"{e.Name}: {e.Shader}");
    }
}
