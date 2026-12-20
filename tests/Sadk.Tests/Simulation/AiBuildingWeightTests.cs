using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Expansion;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// How often the original counts a building that covers several cells (disassembly read 2026-10-18): the building lookup
/// <c>FindBuildingAtOrNearest(cell, 0)</c> S 00558890 reads object layer 1, which <c>MapModifier::SetBuildingAtCell</c> S 006737d0
/// fills only on the anchor, so <c>MilitaryMap::UpdateCell</c> S 00586790 and <c>SumOwnBuildingWeightAround</c> S 005327f0 count a
/// large building once, at its anchor. And the x87 rounding of the attack counts (S 00575fd0, S 00576320, S 00576400).
/// </summary>
public sealed class AiBuildingWeightTests(ITestOutputHelper output)
{
    static void Run(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    // the first large type (four footprint cells) with an aiScore that is neither a territory building nor a catapult
    static RegistryEntry LargeType(World world) => world.Registry!.Entries(BaseKinds.Building).First(e => e.Definition is BuildingDef d
        && GameQuery.IsLarge(d.Size) && PlacementClassSet.Base.Footprint(new MapPos(10, 10), d.Size).Count() == 4 && d.Ai.Score > 0
        && !d.Military.TerritoryBuilding && !d.Military.Catapult);

    // every footprint cell (and the entrance flag cell) inside the map, free of buildings, blocking, water, flags and streets
    static bool Free(MapSystem map, MapPos anchor, int size) =>
        PlacementClassSet.Base.Footprint(anchor, size).Append(HexGrid.Step(anchor, 1)).All(c => map.InMap(c)
            && !map.HasBits(c, GridBits.Blocked | GridBits.Building | GridBits.Water)
            && !map.ObjectAt(c, CellLayer.Building).IsValid && !map.ObjectAt(c, CellLayer.Flag).IsValid
            && !map.ObjectAt(c, CellLayer.Street).IsValid);

    /// <summary>
    /// A large building whose footprint reaches over a block border adds its <c>aiScore</c> to the military map block of its
    /// anchor once, and nothing to the other block its footprint covers; the lookup finds it on the anchor only.
    /// </summary>
    [Fact]
    public void TheMilitaryMapCountsALargeBuildingOnceAtItsAnchor()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var ai = world.System<ComputerPlayerSystem>();
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var mm = ai.MilitaryMaps[0];
        int cells = mm.Width * mm.Height;
        var type = LargeType(world);
        var def = (BuildingDef)type.Definition;
        var castle = village.Buildings.First(b => b.Owner == 0);
        var anchor = HexGrid.Spiral(castle.Cell, 20).First(c => HexGrid.Distance(c, castle.Cell) >= 5 && Free(map, c, def.Size)
            && PlacementClassSet.Base.Footprint(c, def.Size).Select(GridPos.LowResOf).Distinct().Count() >= 2);
        var blocks = PlacementClassSet.Base.Footprint(anchor, def.Size).Select(GridPos.LowResOf).Distinct().ToList();
        var anchorBlock = GridPos.LowResOf(anchor);
        output.WriteLine($"type {type.Key} (size {def.Size}, aiScore {def.Ai.Score}) at {anchor}: footprint "
            + string.Join(" ", PlacementClassSet.Base.Footprint(anchor, def.Size)) + $", blocks {string.Join(" ", blocks)}");

        Run(world, cells);
        var before = blocks.ToDictionary(p => p, p => mm.At(p).Score);
        var placed = village.PlaceBuilding(world.System<PlayerTable>()[0], type, anchor);
        world.TakeEvents();
        Assert.Equal(anchor, placed.Cell);
        Assert.Same(placed, village.BuildingAt(anchor));
        foreach (var c in PlacementClassSet.Base.Footprint(anchor, def.Size).Skip(1)) Assert.Null(village.BuildingAt(c));
        Run(world, cells);
        foreach (var p in blocks)
        {
            output.WriteLine($"block {p}: score {before[p]} -> {mm.At(p).Score}");
            Assert.Equal(before[p] + (p == anchorBlock ? def.Ai.Score : 0), mm.At(p).Score);
        }
    }

    /// <summary>
    /// <c>SumOwnBuildingWeightAround</c> S 005327f0 around the castle: the castle at ring 0 (<c>aiScore / 1</c>); a large building
    /// whose anchor is 6 steps away adds <c>aiScore / 3</c> once, although its other footprint cells lie at other distances (a
    /// count per covered cell would add one term per cell).
    /// </summary>
    [Fact]
    public void TheDefensiveWeightCountsALargeBuildingOnceAtItsAnchorsRing()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var type = LargeType(world);
        var def = (BuildingDef)type.Definition;
        var castle = village.Buildings.First(b => b.Owner == 0);
        Assert.DoesNotContain(village.Buildings, b => b != castle && b.Owner == 0 && HexGrid.Distance(b.Cell, castle.Cell) <= 12);
        float w0 = map.Query.SumOwnBuildingWeightAround(castle);
        Assert.Equal((float)castle.Definition.Ai.Score, w0);

        var anchor = HexGrid.Ring(castle.Cell, 6).First(c => Free(map, c, def.Size)
            && PlacementClassSet.Base.Footprint(c, def.Size).Any(f => HexGrid.Distance(f, castle.Cell) != 6));
        var rings = PlacementClassSet.Base.Footprint(anchor, def.Size).Select(f => HexGrid.Distance(f, castle.Cell)).ToList();
        output.WriteLine($"type {type.Key} (aiScore {def.Ai.Score}) at {anchor}, footprint rings {string.Join(" ", rings)}");
        village.PlaceBuilding(world.System<PlayerTable>()[0], type, anchor);
        world.TakeEvents();
        float w1 = map.Query.SumOwnBuildingWeightAround(castle);
        float expected = def.Ai.Score / 3f + w0;
        output.WriteLine($"weight {w0} -> {w1} (expected {expected})");
        Assert.Equal(expected, w1);
        float perCell = w0;
        foreach (int r in rings) perCell = def.Ai.Score / (r - 3 > 1 ? (float)(r - 3) : 1f) + perCell;
        Assert.NotEqual(perCell, w1);
    }

    /// <summary>
    /// The attack counts: <c>FILD available; FMUL float fraction; FADD double 0.5; __ftol2_sse</c> at 24-bit precision rounds the
    /// product and the sum to floats before truncating. 6 soldiers at the fraction 0x3f6aaaaa: the product 5.49999976 rounds to
    /// 5.5 and 6 are sent (in double, 5); 1 soldier at 0x3effffff: 0.49999997 + 0.5 rounds to 1.0 and 1 is sent (in double, 0).
    /// </summary>
    [Fact]
    public void TheAttackCountsRoundLikeTheX87()
    {
        float elevenTwelfths = BitConverter.Int32BitsToSingle(0x3f6aaaaa);
        float belowHalf = BitConverter.Int32BitsToSingle(0x3effffff);
        Assert.Equal(6, AttackDispatch.ScaledAttackerCount(6, elevenTwelfths));
        Assert.Equal(5, (int)(6 * (double)elevenTwelfths + 0.5));
        Assert.Equal(1, AttackDispatch.ScaledAttackerCount(1, belowHalf));
        Assert.Equal(0, (int)(1 * (double)belowHalf + 0.5));
        Assert.Equal(3, AttackDispatch.ScaledAttackerCount(5, 0.5f));
        Assert.Equal(2, AttackDispatch.ScaledAttackerCount(3, 0.5f));
        Assert.Equal(7, AttackDispatch.ScaledAttackerCount(7, 1f));
        Assert.Equal(0, AttackDispatch.ScaledAttackerCount(0, 1f));
        Assert.Equal(0, AttackDispatch.ScaledAttackerCount(1, 0.25f));
    }
}
