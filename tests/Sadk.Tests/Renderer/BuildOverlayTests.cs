using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Rendering.BuildMode;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The build overlay's icons after changes (sadk-resurrected docs/sim/rendering.md §3.14): the original draws, in every
/// frame, the icon of every visible cell whose construction flags are not 0 except the cursor's cell
/// (<c>RenderBuildPlacementOverlay</c> S 00688c40, <c>AddCellsInRect</c> S 006b36d0). The remake keeps each terrain block's
/// icons until a change marks it (<see cref="BuildOverlayBlocks"/>); after any sequence of changes, fades and cursor moves the
/// drawn icons must be exactly the original's.
/// </summary>
public sealed class BuildOverlayTests
{
    // the frame: every marked block read again (BuildOverlayLayer.Frame)
    static void Frame(BuildOverlayBlocks blocks)
    {
        for (int i = 0; i < blocks.Count; i++)
            if (blocks.IsDirty(i)) blocks.Read(i);
    }

    // what the original draws in this frame: every cell with flags, but the cursor's, while the overlay's alpha is above 0
    static void AssertDrawnAsTheOriginal(BuildOverlayBlocks blocks, Func<MapPos, uint> flags, string step)
    {
        var expected = new Dictionary<MapPos, int>();
        if (blocks.Alpha > 0)
            for (int y = 0; y < blocks.Height; y++)
                for (int x = 0; x < blocks.Width; x++)
                {
                    var c = new MapPos(x, y);
                    uint f = flags(c);
                    if (f != 0 && c != blocks.Excluded) expected[c] = ConstructionIcons.IconIndex(f);
                }
        var drawn = new Dictionary<MapPos, int>();
        foreach (var icon in blocks.Drawn())
            Assert.True(drawn.TryAdd(icon.Cell, icon.Index), $"{step}: {icon.Cell} drawn twice");
        var missing = expected.Keys.Except(drawn.Keys).Take(5).ToList();
        var extra = drawn.Keys.Except(expected.Keys).Take(5).ToList();
        Assert.True(missing.Count == 0 && extra.Count == 0,
            $"{step}: {expected.Count} placeable cells, {drawn.Count} icons; missing {string.Join(" ", missing)}; not placeable {string.Join(" ", extra)}");
        foreach (var (c, index) in expected) Assert.True(drawn[c] == index, $"{step}: {c} icon {drawn[c]}, flags give {index}");
    }

    [Fact]
    public void EveryPlaceableCellHasItsIconAfterChangesFadesAndCursorMoves()
    {
        // 13 × 10 cells: 4 × 3 blocks, the last column and row of blocks partial
        const int W = 13, H = 10;
        var grid = new uint[W * H];
        uint Flags(MapPos c) => grid[c.Y * W + c.X];
        var blocks = new BuildOverlayBlocks(W, H) { Flags = Flags };
        // the simulation's recompute of a rectangle, announced for player 0 (MapSystem.RecomputeConstruction)
        void Set(GridRect r, Func<MapPos, uint> value, int player = 0)
        {
            for (int y = Math.Max(0, r.Y0); y <= Math.Min(H - 1, r.Y1); y++)
                for (int x = Math.Max(0, r.X0); x <= Math.Min(W - 1, r.X1); x++)
                    grid[y * W + x] = value(new MapPos(x, y));
            blocks.Note(new MapChanged(MapLayer.ConstructionFlags, r, player), 0);
        }
        Set(new GridRect(0, 0, W - 1, H - 1), c => (uint)((c.X * 7 + c.Y * 3) % 0x80));
        Frame(blocks);
        AssertDrawnAsTheOriginal(blocks, Flags, "overlay off");
        blocks.Alpha = 1;
        AssertDrawnAsTheOriginal(blocks, Flags, "overlay on");
        // a building takes every place of a block while the overlay is on
        Set(new GridRect(0, 0, 3, 3), _ => 0);
        Frame(blocks);
        AssertDrawnAsTheOriginal(blocks, Flags, "block emptied");
        // the info map off and on again: the emptied block stays empty
        blocks.Alpha = 0;
        AssertDrawnAsTheOriginal(blocks, Flags, "faded out");
        blocks.Alpha = 0.5f;
        AssertDrawnAsTheOriginal(blocks, Flags, "fading in");
        // a block emptied while the overlay is off, then the overlay on
        blocks.Alpha = 0;
        Set(new GridRect(4, 4, 7, 7), _ => 0);
        Frame(blocks);
        blocks.Alpha = 1;
        AssertDrawnAsTheOriginal(blocks, Flags, "emptied while off");
        // a rectangle across block borders and beyond the map
        Set(new GridRect(-2, 2, W + 3, 5), c => 0x21);
        Frame(blocks);
        AssertDrawnAsTheOriginal(blocks, Flags, "across blocks");
        // the cursor on a cell with an icon, on the one cell of a block, away again
        Set(new GridRect(8, 8, 11, 9), c => c == new MapPos(9, 8) ? 0x07u : 0);
        Frame(blocks);
        blocks.Excluded = new MapPos(9, 8);
        Frame(blocks);
        AssertDrawnAsTheOriginal(blocks, Flags, "cursor on the block's one icon");
        blocks.Alpha = 0;
        blocks.Alpha = 1;
        AssertDrawnAsTheOriginal(blocks, Flags, "cursor on it, faded out and in");
        blocks.Excluded = new MapPos(3, 3);
        Frame(blocks);
        AssertDrawnAsTheOriginal(blocks, Flags, "cursor moved");
        blocks.Excluded = MapPos.None;
        Frame(blocks);
        AssertDrawnAsTheOriginal(blocks, Flags, "cursor gone");
        // another player's flags mark nothing; every player's (−1) mark
        grid[1 * W + 1] = 0x01;
        blocks.Note(new MapChanged(MapLayer.ConstructionFlags, new GridRect(1, 1, 1, 1), 1), 0);
        Assert.False(blocks.IsDirty(0));
        blocks.Note(new MapChanged(MapLayer.ConstructionFlags, new GridRect(1, 1, 1, 1), -1), 0);
        Frame(blocks);
        AssertDrawnAsTheOriginal(blocks, Flags, "every player's change");
        // a new map: everything read again
        for (int i = 0; i < grid.Length; i++) grid[i] = (uint)(i % 3 == 0 ? 0x40 : 0);
        blocks.Note(new MapChanged(MapLayer.Reinitialised, new GridRect(0, 0, W - 1, H - 1)), 0);
        Frame(blocks);
        AssertDrawnAsTheOriginal(blocks, Flags, "re-initialised");
        // no source: no icons
        blocks.Flags = null;
        Frame(blocks);
        Assert.Empty(blocks.Drawn());
        Assert.Equal(0, blocks.Icons);
    }

    [Fact]
    public void AHeightChangeMarksTheBlocksOfTheCellsStandingOnIt()
    {
        var blocks = new BuildOverlayBlocks(16, 16) { Flags = _ => 1 };
        Frame(blocks);
        // the sample vertex of cell (5, 6) is (4·5 + 2·0, 4·6) = (20, 24); of cell (8, 9) (34, 36)
        blocks.RefreshVertices(new GridRect(20, 24, 20, 24));
        Assert.True(blocks.IsDirty(6 / 4 * 4 + 5 / 4));
        Frame(blocks);
        blocks.RefreshVertices(new GridRect(34, 36, 34, 36));
        Assert.True(blocks.IsDirty(9 / 4 * 4 + 8 / 4));
        Assert.Equal(1, Enumerable.Range(0, blocks.Count).Count(blocks.IsDirty));
    }

    /// <summary>
    /// The maintainer's flow on a shipped map (MP_2P_steinfjord, the local player 0): the overlay on, a building placed, a
    /// street built from the castle's flag, a flag set, the info map off and on, the cursor moved over the changed blocks, the
    /// building torn down, time passing; after each step the overlay, fed by the world's published events as
    /// <see cref="BuildController.Apply"/> feeds it, draws the icon of every cell whose flags the predicate
    /// (<c>ConstructionMap_ComputeCellFlags</c> S 00675610) gives now. Needs the converted installation.
    /// </summary>
    [Fact]
    public void OnAShippedMapEveryPlaceableCellKeepsItsIconThroughTheMaintainersFlow()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded);
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();
        var village = world.System<VillageSystem>();
        const int local = 0;
        uint Fresh(MapPos c) => map.Query.ComputeCellFlags(c, local);
        var blocks = new BuildOverlayBlocks(map.Width, map.Height) { Flags = c => map.ConstructionFlagsAt(c, local) };
        void Publish()
        {
            foreach (var e in world.TakeEvents())
                if (e is MapChanged m)
                {
                    blocks.Note(m, local);
                    if (m.Layer == MapLayer.Heights) blocks.RefreshVertices(m.Rect);
                }
            Frame(blocks);
        }
        void Tick(int n)
        {
            for (int i = 0; i < n; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                Publish();
            }
        }
        void Check(string step)
        {
            // the stored grid is the predicate's answer now (every change invalidated its cells), and the overlay draws it
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var c = new MapPos(x, y);
                    Assert.True(map.ConstructionFlagsAt(c, local) == Fresh(c), $"{step}: {c} stored {map.ConstructionFlagsAt(c, local):x}, predicate {Fresh(c):x}");
                }
            AssertDrawnAsTheOriginal(blocks, Fresh, step);
        }
        Publish();
        blocks.Alpha = 1;
        Check("start");
        var castleFlag = net.FlagsOf(local)[0];
        // a small building on the placeable cell nearest to the castle's flag
        var type = world.Registry!.Get(BaseKinds.Building, "woodCutter");
        var site = HexGrid.Spiral(castleFlag.Cell, 10).Where(map.InMap)
            .First(c => (map.ConstructionFlagsAt(c, local) & 1) != 0 && HexGrid.Distance(c, castleFlag.Cell) >= 3);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, site.X, site.Y), local).Accepted);
        Publish();
        Check("building placed");
        blocks.Excluded = site;
        Publish();
        Check("cursor on the site");
        // a street from the castle's flag to a new flag
        var queries = (IStreetNetQueries)net;
        var cells = new List<MapPos>();
        var to = HexGrid.Ring(castleFlag.Cell, 5).Where(map.InMap).First(c => queries.CanPlaceFlagAt(local, c)
            && queries.PreviewStreet(local, StreetType.Land, new[] { castleFlag.Cell }, c, cells));
        Assert.True(world.Execute(new StartStreet(castleFlag.Cell.X, castleFlag.Cell.Y, false), local).Accepted);
        Assert.True(world.Execute(new ExtendStreet(to.X, to.Y), local).Accepted);
        Assert.True(world.Execute(new CreateFlag(to.X, to.Y), local).Accepted);
        Publish();
        Check("street built");
        // the info map off, a flag set, on again; the cursor over the street's end
        blocks.Alpha = 0;
        var flagCell = HexGrid.Spiral(to, 6).Where(map.InMap).First(c => (map.ConstructionFlagsAt(c, local) & 0x20) != 0 && HexGrid.Distance(c, to) >= 3);
        Assert.True(world.Execute(new CreateFlag(flagCell.X, flagCell.Y), local).Accepted);
        Publish();
        Check("flag set while the overlay is off");
        blocks.Alpha = 1;
        blocks.Excluded = to;
        Publish();
        Check("overlay on again, cursor on the street's end");
        // time passing: the builders walk, the site is levelled, the computer player builds
        Tick(400);
        Check("400 ticks");
        // the building torn down
        var building = village.BuildingAt(site) ?? throw new InvalidOperationException("the site is gone");
        Assert.True(world.Execute(new DestroyBuilding(building.Id.Value), local).Accepted);
        Publish();
        Tick(50);
        blocks.Excluded = MapPos.None;
        Publish();
        Check("building torn down");
    }
}
