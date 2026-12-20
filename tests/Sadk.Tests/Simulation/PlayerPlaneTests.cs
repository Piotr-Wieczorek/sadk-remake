using Core.Game;
using Core.Game.Map;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The base game's per-player grids sized to the match (the maintainer, 2026-12-20; <see cref="MapSystem"/>): a slot has a plane of
/// exploration once something explored a cell for it and a plane of construction flags once they were computed for it (an active
/// player); a slot without one reads as nothing explored and no flags. The remake's save keeps only the planes held
/// (<c>Map Exploration</c> v2, a byte a cell, any slot); a map file and the original's saves keep eight planes of four bytes a cell
/// (v1), which load with every slot's values as stored.
/// </summary>
public sealed class PlayerPlaneTests
{
    static IEnumerable<MapPos> Cells(MapSystem map)
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++) yield return new MapPos(x, y);
    }

    // every slot's explored cells and construction flags, as the map's readers give them
    static (bool[] Explored, uint[] Flags)[] Planes(MapSystem map, int slots) =>
        Enumerable.Range(0, slots).Select(p => (Cells(map).Select(c => map.IsExplored(c, p)).ToArray(),
            Cells(map).Select(c => map.ConstructionFlagsAt(c, p)).ToArray())).ToArray();

    [Fact]
    public void AMatchHoldsPlanesForItsPlayersOnly()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map);
        MatchKit.Host(world).Step(30);
        var m = world.System<MapSystem>();
        var active = world.System<PlayerTable>().ActivePlayers.Select(p => p.Index).ToArray();
        Assert.Equal(2, active.Length);
        Assert.Equal(active, m.ConstructionSlots);
        // the map stores no explored cell: the planes are the players' reveals
        Assert.All(map.Map.Exploration, plane => Assert.DoesNotContain(plane, b => b != 0));
        Assert.Equal(active, m.ExplorationSlots);
        // an empty slot reads as nothing explored and no flags, as its all-zero planes did
        var cell = new MapPos(m.Width / 2, m.Height / 2);
        for (int p = 0; p < PlayerTable.SlotCount + 2; p++)
            if (!active.Contains(p))
            {
                Assert.False(m.IsExplored(cell, p));
                Assert.Equal(0u, m.ConstructionFlagsAt(cell, p));
                Assert.True(m.Layer<byte>(MapLayer.Exploration, p).IsEmpty);
            }
        Assert.Contains(Cells(m), c => m.ConstructionFlagsAt(c, active[0]) != 0);
    }

    /// <summary>
    /// The save holds the planes held, by slot, a byte a cell; the loaded world reads every slot as the saved one did, has the same
    /// planes and state hash, and saves to the same bytes. A slot beyond the original's eight has its plane like any other (the
    /// player table has eight slots, so here a reveal for slot 9 stands for it); the map file's form keeps eight.
    /// </summary>
    [Fact]
    public void ASaveKeepsTheHeldPlanesOfAnySlot()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map);
        var host = MatchKit.Host(world);
        host.Step(20);
        var m = world.System<MapSystem>();
        var centre = new MapPos(m.Width / 2, m.Height / 2);
        m.RevealHexArea(centre, 5, 9);
        Assert.True(m.IsExplored(centre, 9));
        Assert.Contains(9, m.ExplorationSlots);
        var bytes = host.Save();
        var save = SaveGame.Parse(bytes, MatchKit.Registry);
        Assert.Equal(10, save.Map.Exploration.Length);
        for (int p = 0; p < 10; p++)
            Assert.Equal(m.ExplorationSlots.Contains(p) ? m.Width * m.Height : 0, save.Map.Exploration[p].Length);
        var loaded = World.Load(world.Catalog, MatchKit.Registry, save);
        var lm = loaded.System<MapSystem>();
        Assert.Equal(m.ExplorationSlots, lm.ExplorationSlots);
        Assert.Equal(m.ConstructionSlots, lm.ConstructionSlots);
        var before = Planes(m, 10);
        var after = Planes(lm, 10);
        for (int p = 0; p < 10; p++)
        {
            Assert.Equal(before[p].Explored, after[p].Explored);
            Assert.Equal(before[p].Flags, after[p].Flags);
        }
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.Equal(bytes, MatchKit.Host(loaded).Save());
        // the map file's form: eight planes, the empty ones as zeros, slot 9 not among them
        var file = S2mReader.Parse(S2mWriter.Write(world.ExportMapPart(default)), _ => false);
        Assert.Equal(8, file.Exploration.Length);
        Assert.All(file.Exploration, plane => Assert.Equal(m.Width * m.Height, plane.Length));
        foreach (int p in Enumerable.Range(0, 8))
            Assert.Equal(before[p].Explored, file.Exploration[p].Select(b => b != 0).ToArray());
    }

    /// <summary>
    /// A save of the original (eight planes of four bytes a cell, <c>Map Exploration</c> v1) loads with each slot's explored cells as
    /// it stored them, a plane held only for a slot with an explored cell; saved by the remake and loaded again, the same.
    /// </summary>
    [Heavy]
    [Theory]
    [MemberData(nameof(OriginalSaveTests.Saves), MemberType = typeof(OriginalSaveTests))]
    public void AnOldSaveLoadsWithEverySlotAsStored(string file)
    {
        if (!MatchKit.Available || OriginalSaveTests.Folder is not { } folder) return;
        var save = SaveGame.ReadFile(Path.Combine(folder, file), MatchKit.Registry);
        var world = World.Load(MatchKit.Catalog(), MatchKit.Registry, save);
        var m = world.System<MapSystem>();
        Assert.Equal(8, save.Map.Exploration.Length);
        for (int p = 0; p < 8; p++)
        {
            var stored = save.Map.Exploration[p];
            var read = Cells(m).Select(c => m.IsExplored(c, p) ? (byte)1 : (byte)0).ToArray();
            Assert.Equal(stored, read);
            Assert.Equal(stored.Any(b => b != 0), m.ExplorationSlots.Contains(p));
        }
        var bytes = MatchKit.Host(world).Save();
        var again = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry)).System<MapSystem>();
        Assert.Equal(m.ExplorationSlots, again.ExplorationSlots);
        for (int p = 0; p < 8; p++)
            Assert.Equal(save.Map.Exploration[p], Cells(again).Select(c => again.IsExplored(c, p) ? (byte)1 : (byte)0).ToArray());
    }
}
