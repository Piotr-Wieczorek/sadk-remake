using System.Xml.Linq;
using Core.Game;
using Core.Game.Rendering.Hud;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The statistics panel's model without a scene tree (sadk-resurrected docs/sim/hud-panels.md §2.2, §3.1.3 to §3.1.6): the
/// curve mesh of <c>nUi::Graph</c> and <c>ui_graphshader.fx</c>, the inventory curves' points, the goods' colours, and the rows
/// of the inventory and buildings tabs over a world (the world cases need the converted installation; MP_2P_steinfjord, the
/// local Scots castle at (46, 56)).
/// </summary>
public sealed class StatisticsPanelTests
{
    static readonly float[] MapX = { 806, 825, 847, 866 }, MapY = { 633, 657 };
    static readonly Vector2 Tex = new(1024, 1024);

    [Fact]
    public void TheMeshHasTwoVerticesAPointAndTwoTrianglesASegment()
    {
        var points = new[] { new Vector2(0, 0), new Vector2(0.5f, 0.5f), new Vector2(1, 0) };
        var (pos, uv, idx) = GraphMesh.Build(points, new Rect2(0, 0, 100, 100), new Vector2(1000, 1000), 0.01f, MapX, MapY, Tex);
        Assert.Equal(6, pos.Length);
        Assert.Equal(new[] { 0, 1, 2, 2, 1, 3, 2, 3, 4, 4, 3, 5 }, idx);
        // u: mappingX[0] at the first point, [3] at the last, [1] + ([2] − [1]) · (i − 1) / (n − 2) between; v: mappingY[side]
        Assert.Equal(new Vector2(806 / 1024f, 633 / 1024f), uv[0]);
        Assert.Equal(new Vector2(806 / 1024f, 657 / 1024f), uv[1]);
        Assert.Equal(825 / 1024f, uv[2].X, 6);
        Assert.Equal(866 / 1024f, uv[5].X, 6);
        // the middle point (50, 50) is a peak: both normals point up-left and up-right, their sum straight up (y down in pixels),
        // so side −1 lies 10 pixels below it and side +1 10 above
        Assert.Equal(50f, pos[2].X, 3);
        Assert.Equal(60f, pos[2].Y, 3);
        Assert.Equal(40f, pos[3].Y, 3);
    }

    [Fact]
    public void TheHalfWidthIsAFractionOfEachScreenAxis()
    {
        // a level line: its normal is vertical, so the half width is thickness × the screen's height, and an upright one's the width
        var level = new[] { new Vector2(0, 0.5f), new Vector2(1, 0.5f) };
        var (pos, _, _) = GraphMesh.Build(level, new Rect2(0, 0, 722, 240), new Vector2(1024, 768), 0.009f, MapX, MapY, Tex);
        Assert.Equal(120f + 0.009f * 768, pos[0].Y, 3);
        Assert.Equal(120f - 0.009f * 768, pos[1].Y, 3);
        // the first point's previous one is extrapolated: the end stays square
        Assert.Equal(0f, pos[0].X, 3);
        // the rectangle is the widget moved by offset and sized by scale: (x, 1 − y) inside it
        var (moved, _, _) = GraphMesh.Build(level, new Rect2(600, 0, 122, 240), new Vector2(1024, 768), 0f, MapX, MapY, Tex);
        Assert.Equal(new Vector2(600, 120), moved[0]);
        Assert.Equal(new Vector2(722, 120), moved[3]);
    }

    [Fact]
    public void FewerThanTwoPointsMakeNoMesh()
    {
        var (pos, _, idx) = GraphMesh.Build(new[] { new Vector2(0.5f, 0.5f) }, new Rect2(0, 0, 10, 10), Vector2.One, 0.01f, MapX, MapY, Tex);
        Assert.Empty(pos);
        Assert.Empty(idx);
        Assert.Equal(1024f, GraphMesh.CreatedSide(1000));
        Assert.Equal(512f, GraphMesh.CreatedSide(512));
    }

    [Fact]
    public void InventoryCurvesShareOneMaximumWithoutTheSeed()
    {
        // element 0 (the seed) is not looked at; a history of one element adds nothing
        Assert.Equal(7, StatisticsRules.InventoryMax(new IReadOnlyList<int>[] { new[] { 100, 3, 7 }, new[] { 50 }, new[] { 0, 5 } }));
        Assert.Equal(int.MinValue, StatisticsRules.InventoryMax(new IReadOnlyList<int>[] { new[] { 9 } }));
        // the points include element 0
        Span<Vector2> p = stackalloc Vector2[3];
        StatisticsCurves.FillPoints(new[] { 0, 3, 7 }, 7, p);
        Assert.Equal(new Vector2(0, 0), p[0]);
        Assert.Equal(new Vector2(1, 1), p[2]);
        Assert.Equal(new Vector2(0.5f, 3 * (1f / 7)), p[1]);
        // the labels: half and the maximum, never below 0
        Assert.Equal(("3", "7"), StatisticsCurves.ValueLabels(7));
        Assert.Equal(("0", "0"), StatisticsCurves.ValueLabels(int.MinValue));
    }

    [Fact]
    public void FillingAShorterCurveLeavesUnusedPointsAlone()
    {
        var points = new Vector2[3];
        // A short destination still uses the spacing of the full series.
        StatisticsCurves.FillPoints(new[] { 0, 2, 4, 6, 8 }, 8, points);
        Assert.Equal(new[] { Vector2.Zero, new Vector2(0.25f, 0.25f), new Vector2(0.5f, 0.5f) }, points);

        // Reuse the same buffer with a shorter series and a zero maximum.
        StatisticsCurves.FillPoints(new[] { 3, 5 }, 0, points);
        Assert.Equal(new[] { new Vector2(0, 3), new Vector2(1, 5), new Vector2(0.5f, 0.5f) }, points);
    }

    [Fact]
    public void GoodColoursAreTheIconConfigsBytesAndWhiteOtherwise()
    {
        var doc = XDocument.Parse("<IconConfig><GoodColors><Fleshham color=\"170 063 063\"/><Food_Salt color=\"1 0.5 0 1\"/></GoodColors></IconConfig>");
        var colours = GoodColours.Read(doc);
        Assert.Equal(new Color(170 / 255f, 63 / 255f, 63 / 255f, 1f), colours.Of("Fleshham"));
        Assert.Equal(new Color(1f, 0.5f, 0f, 1f), colours.Of("Food Salt"));      // a space is looked up as _
        Assert.Equal(Colors.White, colours.Of("Wood"));
        // a row's numbers: the count red at 0, the trend with + and red below 0
        Assert.Equal(("0", new Color(1, 0, 0)), new StatsGoodRow(null!, 0, 0).CountText);
        Assert.Equal(("+3", Colors.White), new StatsGoodRow(null!, 4, 3).DeltaText);
        Assert.Equal(("-2", new Color(1, 0, 0)), new StatsGoodRow(null!, 4, -2).DeltaText);
        Assert.Equal(("0", Colors.White), new StatsGoodRow(null!, 4, 0).DeltaText);
    }

    [Fact]
    public void BuildingRowsAreLaidOutInLinesOfSeven()
    {
        var offset = new Vector2(26, 22);
        var spread = new Vector2(128, 128);
        Assert.Equal(new Vector2(26, 22), StatisticsRules.BuildingRowPlace(0, offset, spread, 7));
        Assert.Equal(new Vector2(26 + 6 * 128, 22), StatisticsRules.BuildingRowPlace(6, offset, spread, 7));
        Assert.Equal(new Vector2(26, 150), StatisticsRules.BuildingRowPlace(7, offset, spread, 7));
    }

    [Fact]
    public void TheShippedLayoutAndIconConfigGiveTheRowsTheirParts()
    {
        if (MatchKit.Conversion is not { } c) return;
        var stats = XDocument.Load(Path.Combine(c, "data", StatisticsPanel.LayoutFile));
        var root = stats.Root!;
        Assert.Equal("26 22", (string?)root.Attribute("bldOffset"));
        Assert.Equal("7", (string?)root.Attribute("numBldPerLine"));
        Assert.Equal("22", (string?)root.Element("goods")!.Attribute("count"));
        Assert.Equal("6", (string?)root.Element("soldiers")!.Attribute("count"));
        var icon = XDocument.Load(Path.Combine(c, "data", BuildModeFile));
        var colours = GoodColours.Read(icon);
        Assert.True(colours.Count >= 30);
        Assert.Equal(new Color(1f, 113 / 255f, 66 / 255f, 1f), colours.Of("Wood"));
    }

    const string BuildModeFile = UiLayout.IconConfigFile;

    static World? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        return world;
    }

    [Fact]
    public void TheInventoryListsFollowTheTribesLists()
    {
        if (Open() is not { } world) return;
        var p = world.System<PlayerTable>()[0];
        var tribe = p.TribeDef!;
        var goods = StatisticsRules.GoodRowGoods(tribe, 22);
        Assert.InRange(goods.Count, 1, 22);
        // the wares in the tribe's order first, then jobs that are no soldiers
        var wares = tribe.Goods.Select(r => r.Entry!).Where(e => e.Definition is GoodDef { Type: GoodType.Ware }).ToList();
        Assert.Equal(wares.Take(22), goods.Take(Math.Min(22, wares.Count)));
        Assert.All(goods.Skip(wares.Count), g => Assert.NotEqual(SettlerType.Soldier, ((GoodDef)g.Definition!).SettlerType));
        // the soldiers: a line per kind, ascending levels
        var lines = StatisticsRules.SoldierRowGoods(world.System<VillageSystem>().MilitaryConfig, p.Tribe!);
        Assert.Equal(2, lines.Count);
        Assert.All(lines.SelectMany(l => l), g => Assert.Equal(SettlerType.Soldier, ((GoodDef)g!.Definition!).SettlerType));
        Assert.True(lines.Sum(l => l.Count) <= 6);
        // a row's count is the stock and the mobile stock
        var row = StatisticsRules.GoodRow(world.View<IPlayerStockView>()!, 0, goods[0]);
        int id = goods[0].OriginalId!.Value;
        Assert.Equal(p.Stock.CountOf(id) + p.MobileStock.CountOf(id), row.Count);
    }

    [Fact]
    public void BuildingRowsCountTheTypesAndFindTheNearestBuilding()
    {
        if (Open() is not { } world) return;
        var p = world.System<PlayerTable>()[0];
        var types = StatisticsRules.BuildingTypes(p.TribeDef!);
        Assert.NotEmpty(types);
        Assert.All(types, t => Assert.True(t.Definition is BuildingDef { Construction.ConstructionTime: > 0, Size: not 0 }));
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var castleType = types.FirstOrDefault(t => ReferenceEquals(t.Definition, castle.Definition));
        if (castleType is not null)
        {
            var v = StatisticsRules.BuildingRow(world.View<IPlayerBuildingsView>()!, 0, castleType);
            Assert.Equal(1f, v.Opacity);
            Assert.Equal(1, v.Finished + v.Unfinished);
        }
        // a type the player has none of: 0.4 opaque
        var none = types.First(t => !world.System<VillageSystem>().Buildings.Any(b => b.Owner == 0 && ReferenceEquals(b.Definition, t.Definition)));
        var empty = StatisticsRules.BuildingRow(world.View<IPlayerBuildingsView>()!, 0, none);
        Assert.Equal(0.4f, empty.Opacity);
        var buildings = world.View<IPlayerBuildingsView>()!;
        Assert.Equal(EntityId.None, buildings.NearestOfType(0, new MapPos(0, 0), none, 9999999, false));
        var nearest = buildings.NearestOfType(0, new MapPos(0, 0), p.TribeDef!.Buildings.Select(r => r.Entry!).First(e => ReferenceEquals(e.Definition, castle.Definition)), 9999999, false);
        Assert.Equal(castle.Id, nearest);
        // a building with hit points shows the red bar with the mean ratio; a productive one without the green bar at 0
        foreach (var t in types)
        {
            var row = StatisticsRules.BuildingRow(world.View<IPlayerBuildingsView>()!, 0, t);
            var def = (BuildingDef)t.Definition!;
            if (def.Health > 0) Assert.Equal(1, row.Bar);
            else if (def.Production.Productivity && (def.Production.PlantingDeposit is not null || def.Production.Product.Good is not null))
                Assert.Equal((0, "0%"), (row.Bar, row.Text));
            else Assert.Equal(-1, row.Bar);
        }
    }

    [Fact]
    public void BuildingCountsComeFromThePlayersCache()
    {
        if (Open() is not { } world) return;
        for (int i = 0; i < 30; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
        }
        var p = world.System<PlayerTable>()[0];
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var castleType = p.TribeDef!.Buildings.Select(r => r.Entry!).First(e => ReferenceEquals(e.Definition, castle.Definition));
        Assert.Equal((1, 0), p.BuildingCounts[castleType.OriginalId!.Value]);
        var row = StatisticsRules.BuildingRow(world.View<IPlayerBuildingsView>()!, 0, castleType);
        Assert.Equal((1, 0, 1f), (row.Finished, row.Unfinished, row.Opacity));
    }
}
