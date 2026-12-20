using Core.Game;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <see cref="PlaceOptions"/>: a placement chooses the original's branches of <c>NVillage::System::PlaceBuilding</c> S 0055a090
/// and <c>Building::ctor_Place</c> S 0055d980 by its options, not by a state of the village (MP_2P_steinfjord, no god mode).
/// </summary>
public sealed class PlaceOptionsTests
{
    static (World World, VillageSystem Village, MapSystem Map, Player Owner)? Open()
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        world.TakeEvents();
        return (world, world.System<VillageSystem>(), world.System<MapSystem>(), world.System<PlayerTable>()[0]);
    }

    // a cell near the player's castle where the type may stand and whose ground is not level, so that a placement levels it
    static MapPos UnevenCell(World world, BuildingDef def, int player)
    {
        var map = world.System<MapSystem>();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == player);
        int Height(MapPos c) => map.HeightAt(HexGrid.SampleVertex(c));
        return HexGrid.Spiral(castle.Cell, 14).First(c => HexGrid.Distance(c, castle.Cell) >= 4
            && map.Query.CanPlaceBuildingTypeAt(def, c, player)
            && HexGrid.Spiral(c, 1).Any(n => Height(n) != Height(c)));
    }

    /// <summary>
    /// The default places a construction site as a match does; batch editing places the building complete with its worker and
    /// its land; keeping the ground leaves every vertex of the plot as it lay, where the default levels it.
    /// </summary>
    [Fact]
    public void TheOptionsChooseTheSiteOrTheFinishedBuildingAndWhetherTheGroundIsLevelled()
    {
        if (Open() is not { } r) return;
        var type = r.World.Registry!.Get(BaseKinds.Building, "woodCutterBav");
        var def = (BuildingDef)type.Definition;
        Assert.True(def.Construction.ConstructionTime > 0 && def.Production.WorkerLimit > 0);

        var cell = UnevenCell(r.World, def, 0);
        var vertices = HexGrid.Spiral(cell, 2).Select(HexGrid.SampleVertex).Where(r.Map.InVertexGrid).ToArray();
        var before = vertices.Select(v => r.Map.HeightAt(v)).ToArray();
        var kept = r.Village.PlaceBuilding(r.Owner, type, cell, new PlaceOptions { BatchEditing = true, KeepGround = true });
        Assert.False(kept.UnderConstruction);
        Assert.True(kept.TerritoryActive);
        Assert.True(kept.WorkerCount > 0);
        Assert.Equal(before, vertices.Select(v => r.Map.HeightAt(v)).ToArray());

        var other = UnevenCell(r.World, def, 0);
        var otherVertices = HexGrid.Spiral(other, 2).Select(HexGrid.SampleVertex).Where(r.Map.InVertexGrid).ToArray();
        var otherBefore = otherVertices.Select(v => r.Map.HeightAt(v)).ToArray();
        var site = r.Village.PlaceBuilding(r.Owner, type, other);
        Assert.True(site.UnderConstruction);
        Assert.Equal(0, site.WorkerCount);
        Assert.NotEqual(otherBefore, otherVertices.Select(v => r.Map.HeightAt(v)).ToArray());
        Assert.True(site.Requests.Count > 0);
    }
}
