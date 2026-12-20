using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.MapEditor.Dialogs;
using Core.MapEditor.Logic;
using Core.MapEditor.Objects;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The logical editor's rule engine (docs/remake/map-editor.md §3.7) without a window: the rules' XML, the order of the rules and
/// End processing, what a rule sees (its place as the rules before left it, the other places as the map was), the seed, and the
/// shipped presets (the original's whole-map tools rebuilt as rules, map-editor-devtools.md §3.5) against the original's code as
/// read, each undone to the byte.
/// </summary>
[Collection(EditKindsCollection.Name)]
public sealed class LogicTests(ITestOutputHelper output) : IDisposable
{
    // caves are copied, added and removed here: their undo needs the spawn points' kind, which the editor registers when it loads
    readonly IDisposable spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());

    public void Dispose() => spawnKind.Dispose();
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    internal static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    internal static LogicCatalog Catalog()
    {
        var data = new ObjectData();
        data.Add(XDocument.Load(Path.Combine(Repo(), "src", "Base", "core.mapeditor", "assets", "mapeditor", "objects.xml")).Root);
        return LogicCatalog.Base(MatchKit.Registry, data.Resources);
    }

    /// <summary>
    /// A shipped preset of a kind by its id, read from <c>src/Base/core.mapeditor/assets/mapeditor/presets/&lt;kind&gt;/</c>.
    /// </summary>
    internal static XElement Preset(string kind, string id)
    {
        foreach (var f in Directory.GetFiles(Path.Combine(Repo(), "src", "Base", "core.mapeditor", "assets", "mapeditor", "presets", kind), "*.xml"))
            foreach (var p in XDocument.Load(f).Descendants("Preset"))
                if ((string?)p.Attribute("id") == id) return p;
        throw new InvalidOperationException($"no preset {id}");
    }

    internal static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }

    // runs a list on the whole map inside one edit; returns the result and the record
    static (LogicResult Result, EditRecord Record) Apply(MapEditing edit, LogicRuleList list, EditScope? where = null)
    {
        edit.Begin("logic");
        var run = new LogicRun(edit, Catalog(), list.Grid, where ?? EditScope.WholeMap(edit.Map.Width, edit.Map.Height), list.Seed);
        var result = LogicEngine.Run(run, list);
        return (result, edit.End());
    }

    static IEnumerable<MapPos> Cells(MapSystem map) =>
        Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width));

    static int PatternId(string key) => MatchKit.Registry.TryGet(BaseKinds.Pattern, key, out var e) ? e.Id : throw new InvalidOperationException(key);

    /// <summary>
    /// Collect's copy of the edited world is built on a worker while a dialog that collects is open (<c>LogicEditor.Follow</c>):
    /// a copy built so, from the map as Save would write it, is the copy built on the calling thread, and collects the same places.
    /// </summary>
    [Fact]
    public async Task ACopyBuiltOnAWorkerCollectsWhatOneBuiltHereDoes()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var map = new LoadedMap(loaded.Ref, EditorWorlds.ExportMap(Open("MP_2P_steinfjord"), loaded.Map), false);
        var here = new MapEditing(EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, map));
        var there = await Task.Run(() => new MapEditing(EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, map)));
        Assert.Equal(Export(here.World), Export(there.World));
        var list = LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.forest"));
        var (a, _) = Apply(here, list);
        var (b, _) = Apply(there, list);
        Assert.NotEmpty(a.Changed[0]);
        Assert.Equal(a.Changed[0], b.Changed[0]);
        Assert.Equal(Export(here.World), Export(there.World));
    }

    [Fact]
    public void ARuleListRoundTripsThroughXml()
    {
        var list = new LogicRuleList { Grid = LogicGrid.Vertices, Seed = 42 };
        var rule = new LogicRule { Name = "Coast", Colour = "#102030", EndProcessing = true, Flip = true };
        rule.Conditions.Add(new LogicStep("core.mapeditor.logic.neighbours") { Negate = true, Child = new LogicStep("core.mapeditor.logic.gridstate").Set("flag", "water") }
            .Set("radius", 2).Set("mode", "atleast"));
        rule.Operations.Add(new LogicStep("core.mapeditor.logic.settexture").Set("textures", new[] { "pattern_sand", "pattern_sand1" }));
        list.Rules.Add(rule);
        var x = list.ToXml();
        var again = LogicRuleList.FromXml(new XElement("Body", x));
        Assert.Equal(x.ToString(), again.ToXml().ToString());
        Assert.Equal(["pattern_sand", "pattern_sand1"], again.Rules[0].Operations[0].List("textures"));
        Assert.True(again.Rules[0].Conditions[0].Negate);
        Assert.Equal("water", again.Rules[0].Conditions[0].Child!.Get("flag"));
    }

    /// <summary>
    /// The rules run in their order at every place; End processing ends the place: rock on the first columns and nothing more
    /// there, meadow on every other cell.
    /// </summary>
    [Fact]
    public void EndProcessingEndsThePlace()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var list = LogicRuleList.FromXml(XElement.Parse("""
            <Logic grid="cells" seed="1">
              <Rule name="rock" end="true">
                <If type="core.mapeditor.logic.range" axis="x" min="0" max="9"/>
                <Do type="core.mapeditor.logic.settexture" textures="pattern_rock"/>
              </Rule>
              <Rule name="meadow">
                <If type="core.mapeditor.logic.none"/>
                <Do type="core.mapeditor.logic.settexture" textures="pattern_meadow"/>
              </Rule>
            </Logic>
            """));
        var (result, record) = Apply(edit, list);
        Assert.Empty(result.Problems);
        int rock = PatternId("pattern_rock"), meadow = PatternId("pattern_meadow");
        Assert.All(Cells(map), c => Assert.Equal(c.X < 10 ? rock : meadow, map.PatternAt(c)));
        Assert.DoesNotContain(result.Changed[1], p => p.Cell.X < 10);
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// What a rule sees (§3.7): the other places as the map was before the run. Raising the vertices next to water does not spread
    /// over the land it makes: exactly the land vertices that had a water vertex next to them are raised.
    /// </summary>
    [Fact]
    public void OtherPlacesAreReadAsTheMapWas()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var heights = map.Heights.ToArray();
        int level = map.WaterLevel;
        var list = LogicRuleList.FromXml(XElement.Parse("""
            <Logic grid="vertices" seed="1">
              <Rule name="coast">
                <If type="core.mapeditor.logic.abovewater" min="0" max="100000"/>
                <If type="core.mapeditor.logic.neighbours" radius="1" mode="atleast" count="1">
                  <If type="core.mapeditor.logic.abovewater" min="-100000" max="-1"/>
                </If>
                <Do type="core.mapeditor.logic.modifyheight" op="add" value="3000"/>
              </Rule>
            </Logic>
            """));
        var (result, record) = Apply(edit, list);
        int expected = 0;
        for (int y = 0; y < map.VertexHeight; y++)
            for (int x = 0; x < map.VertexWidth; x++)
            {
                int h = heights[y * map.VertexWidth + x];
                if (h < level) continue;
                bool coast = false;
                for (int dir = 0; dir < 6 && !coast; dir++)
                {
                    var n = HexGrid.Step(new FinePos(x, y), dir);
                    coast = map.InVertexGrid(n) && heights[n.Y * map.VertexWidth + n.X] < level;
                }
                if (coast) expected++;
                Assert.Equal(coast ? h + 3000 : h, map.HeightAt(new FinePos(x, y)));
            }
        Assert.True(expected > 0);
        Assert.Equal(expected, result.Changed[0].Count);
        edit.Undo(record);
        Assert.True(map.Heights.SequenceEqual(heights));
    }

    /// <summary>
    /// A rule sees its own place as the rules before it left it: the second rule finds the texture the first one set.
    /// </summary>
    [Fact]
    public void ARuleSeesItsPlaceAsTheRulesBeforeLeftIt()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var list = LogicRuleList.FromXml(XElement.Parse("""
            <Logic grid="cells" seed="1">
              <Rule name="sand"><If type="core.mapeditor.logic.range" axis="y" min="0" max="4"/><Do type="core.mapeditor.logic.settexture" textures="pattern_sand"/></Rule>
              <Rule name="sand to rock"><If type="core.mapeditor.logic.texture" textures="pattern_sand"/><Do type="core.mapeditor.logic.settexture" textures="pattern_rock"/></Rule>
            </Logic>
            """));
        var (result, _) = Apply(edit, list);
        int rock = PatternId("pattern_rock");
        Assert.All(Cells(map).Where(c => c.Y <= 4), c => Assert.Equal(rock, map.PatternAt(c)));
        Assert.Equal(5 * map.Width, result.Changed[1].Count(p => p.Cell.Y <= 4));
    }

    /// <summary>
    /// Probability draws from the seed: the same seed changes the same places in any order (Collect and Apply agree), another seed
    /// others, and the share is near the percentage.
    /// </summary>
    [Fact]
    public void TheSeedDecidesTheProbability()
    {
        if (!MatchKit.Available) return;
        HashSet<MapPos> Places(int seed)
        {
            var world = Open("MP_2P_steinfjord");
            var list = LogicRuleList.FromXml(XElement.Parse($"""
                <Logic grid="cells" seed="{seed}">
                  <Rule name="p"><If type="core.mapeditor.logic.probability" percent="20"/><Do type="core.mapeditor.logic.select"/></Rule>
                </Logic>
                """));
            var edit = new MapEditing(world);
            return Apply(edit, list).Result.Changed[0].Select(p => p.Cell).ToHashSet();
        }
        var a = Places(7);
        var b = Places(7);
        var c = Places(8);
        Assert.True(a.SetEquals(b));
        Assert.False(a.SetEquals(c));
        var map = Open("MP_2P_steinfjord").System<MapSystem>();
        double share = a.Count / (double)(map.Width * map.Height);
        output.WriteLine($"20 %: {share:P2}");
        Assert.InRange(share, 0.18, 0.22);
    }

    /// <summary>
    /// Create Seaground (<c>MapEditor_Tool_PaintPatternAroundFlaggedCells</c> S 006021d0) as the preset: <c>pattern_seaground</c> on
    /// every water cell and on the cells one step away in directions 0..7, and on no other cell; undone to the byte.
    /// </summary>
    [Fact]
    public void TheSeagroundPresetIsTheOriginalsTool()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var patterns = Cells(map).ToDictionary(c => c, map.PatternAt);
        var expected = new HashSet<MapPos>();
        foreach (var c in Cells(map))
        {
            if (!map.HasBits(c, GridBits.Water)) continue;
            expected.Add(c);
            for (int dir = 0; dir < 8; dir++)
                if (HexGrid.Step(c, dir) is var n && map.InMap(n)) expected.Add(n);
        }
        var (result, record) = Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.seaground")));
        Assert.Empty(result.Problems);
        int sea = PatternId("pattern_seaground");
        foreach (var c in Cells(map)) Assert.Equal(expected.Contains(c) ? sea : patterns[c], map.PatternAt(c));
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Create Fish (<c>MapEditor_Tool_ReseedResourceOnFlaggedCells</c> S 006020e0) as the preset: every water cell emptied, then 1..7
    /// fish where the cell may hold fish; land untouched; undone to the byte.
    /// </summary>
    [Fact]
    public void TheFishPresetIsTheOriginalsTool()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var resources = Cells(map).ToDictionary(c => c, map.ResourceAt);
        int fish = MatchKit.Registry.TryGet(BaseKinds.Good, "fish", out var f) ? f.Id : throw new InvalidOperationException();
        var (result, record) = Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.fish")));
        Assert.Empty(result.Problems);
        int water = 0;
        foreach (var c in Cells(map))
        {
            var r = map.ResourceAt(c);
            if (!map.HasBits(c, GridBits.Water))
            {
                Assert.Equal(resources[c], r);
                continue;
            }
            water++;
            if (map.CanHoldResourceAt(c, fish))
            {
                Assert.Equal(fish, r.Type);
                Assert.InRange(r.Amount, 1, 7);
            }
            else Assert.Equal(-1, r.Type);
        }
        Assert.True(water > 0);
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Fill with gras (<c>MapEditor_FillAllCellsPattern</c> S 00601120) as the preset, on a selection: <c>pattern_meadow</c> on its
    /// cells and nowhere else.
    /// </summary>
    [Fact]
    public void TheFillGrassPresetWorksOnTheSelection()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var patterns = Cells(map).ToDictionary(c => c, map.PatternAt);
        var selection = new Core.MapEditor.CellSelection(map.Width, map.Height);
        var picked = HexGrid.Spiral(new MapPos(map.Width / 2, map.Height / 2), 6).ToList();
        selection.Set(picked, true);
        Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.fillgrass")), EditScope.Of(selection));
        int meadow = PatternId("pattern_meadow");
        foreach (var c in Cells(map)) Assert.Equal(picked.Contains(c) ? meadow : patterns[c], map.PatternAt(c));
    }

    /// <summary>
    /// Forest (the original's <c>MapEditor_PlaceRandomDepositSetA</c> S 00601750 as a rule): trees of <c>tree_02</c> .. <c>tree_07</c>
    /// only where <c>tree_02</c> may stand, <c>pattern_meadow4</c> or <c>pattern_meadow5</c> under each new tree; undone to the
    /// byte.
    /// </summary>
    [Fact]
    public void TheForestPresetPlantsTreesOnMeadow()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var trees = resources.Deposits.Select(d => d.Id).ToHashSet();
        var (result, record) = Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.forest")));
        Assert.Empty(result.Problems);
        var keys = new[] { "tree_02", "tree_03", "tree_04", "tree_05", "tree_06", "tree_07" };
        int[] meadows = [PatternId("pattern_meadow4"), PatternId("pattern_meadow5")];
        var added = resources.Deposits.Where(d => !trees.Contains(d.Id)).ToList();
        output.WriteLine($"{added.Count} trees, {result.Changed[0].Count} places");
        Assert.NotEmpty(added);
        Assert.Equal(result.Changed[0].Count, added.Count);
        Assert.All(added, d =>
        {
            Assert.Contains(d.Type!.Key, keys);
            Assert.Contains(map.PatternAt(d.Cell), meadows);
        });
        Assert.True(added.Select(d => d.Type!.Key).Distinct().Count() > 1);
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Every shipped logic preset reads, names only known conditions and operations, and runs on a shipped map without a problem;
    /// undone, the map part is the one before to the byte.
    /// </summary>
    [Fact]
    public void EveryShippedPresetRunsAndUndoes()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var edit = new MapEditing(world);
        var before = Export(world);
        var catalog = Catalog();
        foreach (var f in Directory.GetFiles(Path.Combine(Repo(), "src", "Base", "core.mapeditor", "assets", "mapeditor", "presets", "logic"), "*.xml"))
            foreach (var p in XDocument.Load(f).Descendants("Preset"))
            {
                var list = LogicRuleList.FromXml(p);
                foreach (var step in list.Rules.SelectMany(r => r.Conditions.Concat(r.Operations)))
                foreach (var v in step.List("objects").Concat(step.Type.EndsWith("replaceobject") ? step.List("from").Concat(step.List("to")) : []))
                    Assert.False(catalog.Objects([v]).IsEmpty, $"{p.Attribute("id")}: {v} names no object");
                var (result, record) = Apply(edit, list);
                output.WriteLine($"{p.Attribute("id")}: {result.Count} places");
                Assert.Empty(result.Problems);
                edit.Undo(record);
                Assert.Equal(before, Export(world));
            }
    }

    /// <summary>
    /// A step whose type nobody registers (a mod's, not loaded) is a problem, and its rule changes nothing.
    /// </summary>
    [Fact]
    public void AnUnknownStepIsAProblem()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var edit = new MapEditing(world);
        var list = LogicRuleList.FromXml(XElement.Parse("""
            <Logic grid="cells"><Rule name="x"><If type="mymod.nothing"/><Do type="core.mapeditor.logic.settexture" textures="pattern_rock"/></Rule></Logic>
            """));
        var (result, record) = Apply(edit, list);
        Assert.Single(result.Problems);
        Assert.True(record.IsEmpty);
    }

    /// <summary>
    /// Remove animals (DnG's RemoveAnimals) leaves no animal; Distance to the edge marks the outermost ring of cells.
    /// </summary>
    [Fact]
    public void RemoveAnimalsAndTheEdge()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var edit = new MapEditing(world);
        Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.dng.removeanimals")));
        Assert.Empty(resources.Animals);
        Apply(edit, LogicRuleList.FromXml(XElement.Parse("""
            <Logic grid="cells" seed="1">
              <Rule name="edge">
                <If type="core.mapeditor.logic.distance" to="edge" min="0" max="0"/>
                <Do type="core.mapeditor.logic.settexture" textures="pattern_rock"/>
              </Rule>
            </Logic>
            """)));
        int rock = PatternId("pattern_rock");
        foreach (var c in Cells(map))
            if (c.X == 0 || c.Y == 0 || c.X == map.Width - 1 || c.Y == map.Height - 1) Assert.Equal(rock, map.PatternAt(c));
    }

    /// <summary>
    /// The height presets work around the water surface, half a unit below the water level W (a vertex is water where its height
    /// is below W, S 0067b390): Invert heights is <c>2W − 1 − h</c>, so land and water swap exactly and inverting twice gives the
    /// map back; Deepen water, Shallower water, Raise land and Lower land scale the distance from the surface on their side only,
    /// and a vertex stays on its side.
    /// </summary>
    [Fact]
    public void TheHeightPresetsWorkAroundTheWaterSurface()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var heights = map.Heights.ToArray();
        int w = map.WaterLevel;

        var (_, invert) = Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.dng.invertheights")));
        for (int i = 0; i < heights.Length; i++) Assert.Equal(2 * w - 1 - heights[i], map.Heights[i]);
        var (_, back) = Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.dng.invertheights")));
        Assert.True(map.Heights.SequenceEqual(heights));
        edit.Undo(back);
        edit.Undo(invert);
        Assert.Equal(before, Export(world));

        foreach (var (id, water, deeper) in new[]
                 {
                     ("deepenwater", true, true), ("shallowwater", true, false), ("raiseland", false, true), ("lowerland", false, false),
                 })
        {
            var (result, record) = Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.dng." + id)));
            Assert.Empty(result.Problems);
            int changed = 0;
            for (int i = 0; i < heights.Length; i++)
            {
                int h = heights[i], now = map.Heights[i];
                bool wasWater = h < w;
                Assert.Equal(wasWater, now < w);
                if (wasWater != water)
                {
                    Assert.Equal(h, now);
                    continue;
                }
                // the distance from the surface: times 1.13 or by 1.13, rounded to the nearest height on the same side
                double d = wasWater ? w - 0.5 - h : h - w + 0.5, d2 = wasWater ? w - 0.5 - now : now - w + 0.5;
                double want = deeper ? d * 1.13f : d / 1.13f;
                Assert.True(Math.Abs(d2 - want) <= 0.5 + 1e-9 || d2 == 0.5, $"{id}: {h} -> {now}");
                if (now != h) changed++;
            }
            Assert.True(changed > 0, id);
            edit.Undo(record);
            Assert.Equal(before, Export(world));
        }
    }

    /// <summary>
    /// Remove resources takes every ground resource but fish (the maintainer's tester, issue #8); Remove trees, Remove stones and
    /// Remove wheat take the deposits of their good (wood, stone, the fields <c>field_01</c> and <c>field_egypt</c>), Remove deposits
    /// all three, and none of them the others (the tent).
    /// </summary>
    [Fact]
    public void TheRemovePresetsTakeWhatTheyName()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        Assert.True(MatchKit.Registry.TryGet(BaseKinds.Good, "fish", out var fish));

        var held = Cells(map).ToDictionary(c => c, map.ResourceAt);
        Assert.Contains(held.Values, r => r.Type == fish.Id);
        Assert.Contains(held.Values, r => r.Type != -1 && r.Type != fish.Id);
        var (_, record) = Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.dng.removeresources")));
        foreach (var c in Cells(map))
            Assert.Equal(held[c].Type == fish.Id ? held[c] : CellResource.None, map.ResourceAt(c));
        edit.Undo(record);
        Assert.Equal(before, Export(world));

        // one deposit of every type on free land, so every group has some
        // the good's key as DepositLogicKind reads it: the registry entry's, or the reference's own before it is resolved
        string GoodOf(Core.Game.Entities.Deposit d) => d.Definition?.Good?.Entry?.Key ?? d.Definition?.Good?.Key ?? "";
        edit.Begin("place");
        foreach (var type in MatchKit.Registry.Entries(BaseKinds.Deposit))
            if (Cells(map).Where(c => edit.CanPlaceDepositOnLand(c, type.Definition as DepositDef)).Skip(1).FirstOrDefault() is var c && c != default)
                edit.AddDeposit(type, c);
        var placed = edit.End();
        var start = Export(world);
        string[] fields = ["field_01", "field_egypt"];
        bool IsField(Core.Game.Entities.Deposit d) => fields.Contains(d.Type?.Key);
        foreach (var (id, gone) in new (string, Func<Core.Game.Entities.Deposit, bool>)[]
                 {
                     ("removetrees", d => GoodOf(d) == "wood"), ("removestones", d => GoodOf(d) == "stone"), ("removewheat", IsField),
                     ("removedeposits", d => GoodOf(d) is "wood" or "stone" || IsField(d)),
                 })
        {
            var all = resources.Deposits.ToList();
            Assert.Contains(all, d => gone(d));
            Assert.Contains(all, d => !gone(d));
            var (result, r) = Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.dng." + id)));
            Assert.Empty(result.Problems);
            Assert.Equal(all.Where(d => !gone(d)).Select(d => d.Id), resources.Deposits.Select(d => d.Id));
            edit.Undo(r);
            Assert.Equal(start, Export(world));
        }
        edit.Undo(placed);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Remove resources inaccessible to geologists: a mining cell a geologist never digs (<c>IsCellDiggableByScholar</c> S 0052dfa0:
    /// grid bit 0x1, 0x80 or 0x400; or a cliff, 0x40, which the search does not reach) holds no resource afterwards; every other
    /// cell keeps its own.
    /// </summary>
    [Fact]
    public void RemoveInaccessibleResourcesLeavesTheDiggableCells()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var resources = Cells(map).ToDictionary(c => c, map.ResourceAt);
        var (result, record) = Apply(edit, LogicRuleList.FromXml(Preset("logic", "core.mapeditor.logic.preset.dng.removeinaccessibleresources")));
        Assert.Empty(result.Problems);
        foreach (var c in Cells(map))
        {
            bool inaccessible = map.HasBits(c, GridBits.Mining) && (map.HasBits(c, GridBits.Blocked) || map.HasBits(c, GridBits.Deposit)
                || map.HasBits(c, GridBits.LogicObject) || map.HasBits(c, GridBits.Cliff));
            if (inaccessible) Assert.Equal(-1, map.ResourceAt(c).Type);
            else Assert.Equal(resources[c], map.ResourceAt(c));
        }
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Contains object names ground resources too (the maintainer's tester, 2026-12-13, for DnG-AdK-Mapedit's presets): one good
    /// marks exactly its cells, every resource marks every cell with one, and a list of resources alone names no object.
    /// </summary>
    [Fact]
    public void ContainsObjectFindsGroundResources()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var held = Cells(map).Where(c => map.ResourceAt(c) is { Type: not -1, Amount: > 0 }).ToList();
        Assert.NotEmpty(held);
        int goodId = map.ResourceAt(held[0]).Type;
        Assert.True(MatchKit.Registry.TryGetById(BaseKinds.Good, goodId, out var good));
        int sand = PatternId("pattern_sand"), rock = PatternId("pattern_rock");
        var before = Cells(map).ToDictionary(c => c, map.PatternAt);

        LogicRuleList Mark(string value, string texture)
        {
            var list = new LogicRuleList { Grid = LogicGrid.Cells };
            var rule = new LogicRule { Name = "mark" };
            rule.Conditions.Add(new LogicStep("core.mapeditor.logic.object").Set("objects", new[] { value }));
            rule.Operations.Add(new LogicStep("core.mapeditor.logic.settexture").Set("textures", new[] { texture }));
            list.Rules.Add(rule);
            return list;
        }

        // a texture that changes the cell's flags may empty its resource (the original's passes): the cells are those held before
        var ofGood = Cells(map).Where(c => map.ResourceAt(c) is { Amount: > 0 } r && r.Type == goodId).ToHashSet();
        var (result, _) = Apply(edit, Mark("core.mapeditor.logic.resources:" + good.Key, "pattern_sand"));
        Assert.Empty(result.Problems);
        foreach (var c in Cells(map)) Assert.Equal(ofGood.Contains(c) ? sand : before[c], map.PatternAt(c));
        var mid = Cells(map).ToDictionary(c => c, map.PatternAt);
        var any = Cells(map).Where(c => map.ResourceAt(c) is { Type: not -1, Amount: > 0 }).ToHashSet();
        Apply(edit, Mark("core.mapeditor.logic.resources", "pattern_rock"));
        foreach (var c in Cells(map)) Assert.Equal(any.Contains(c) ? rock : mid[c], map.PatternAt(c));
    }
}
