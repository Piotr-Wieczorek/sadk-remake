using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Selection;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The game cursor's pictures in street placement (<see cref="StreetCursorRules"/>): <c>Cursor::DrawStreetSlopeMarkers</c>
/// S 00788f90 (the anchor's cog, the circular arrow on the path's neighbours, the slope class arrows for the land rule, the flat
/// bar for the water rule, by placement kind) and <c>Cursor::UpdateCellMarker</c> S 007885e0 in placement mode (the street
/// marker on the cursor's cell), with the cursor state the street mode drives (<c>Begin</c> S 0078b850, <c>HandleClick</c>
/// S 0078bed0).
/// </summary>
public sealed class StreetCursorRulesTests
{
    static readonly MapPos Start = new(10, 10);

    sealed class Queries : IStreetNetQueries
    {
        public Func<MapPos, bool> Pass = _ => true;
        public Func<MapPos, MapPos, IReadOnlyList<MapPos>?, bool> Step = (_, _, _) => false;
        public Func<MapPos, bool> Flag = _ => false;
        public List<IReadOnlyList<MapPos>?> StepPaths { get; } = new();

        public bool CanPlaceFlagAt(int player, MapPos cell) => Flag(cell);

        // a straight route along the row from the path's end to the target
        public bool PreviewStreet(int player, StreetType type, IReadOnlyList<MapPos> path, MapPos to, List<MapPos> cells, EntityId street)
        {
            cells.Clear();
            var from = path[^1];
            if (from.Y != to.Y) return false;
            int dx = Math.Sign(to.X - from.X);
            for (int x = from.X; x != to.X; x += dx) cells.Add(new MapPos(x, from.Y));
            cells.Add(to);
            return true;
        }

        public bool CanCompleteStreet(int player, StreetType type, IReadOnlyList<MapPos> path) => false;
        public int GetRemoveBlockReason(EntityId flag) => 0;
        public int GetWaterStreetBlockReason(EntityId flag) => 0;
        public bool CanStreetPassCell(MapPos cell, int player, StreetType type, EntityId street) => Pass(cell);

        public bool CanStreetStepTo(MapPos from, MapPos to, int player, IReadOnlyList<MapPos>? pathSoFar, EntityId street)
        {
            StepPaths.Add(pathSoFar);
            return Step(from, to, pathSoFar);
        }

        public bool IsPlayerUnlinkedShoreFlagAt(int player, MapPos cell) => false;
        public EntityId ConstructionStreetOf(int player) => EntityId.None;
        public bool IsPlannerPathValid(int player) => true;
    }

    static List<StreetCursorMarker> Markers(StreetBuildMode mode, MapPos cursor, Queries q, Func<MapPos, int>? height = null)
    {
        var list = new List<StreetCursorMarker>();
        StreetCursorRules.Markers(mode, cursor, c => c.X >= 0 && c.Y >= 0 && c.X < 64 && c.Y < 64, height ?? (_ => 0), q, list);
        return list;
    }

    static MapPos N(MapPos c, int dir) => HexGrid.Step(c, dir);

    [Fact]
    public void BeforeTheFirstClickTheAnchorIsTheStartAndBothRulesAreTested()
    {
        // kind 2: every neighbour a land street may pass gets its slope arrow, then the one a water street may step to gets
        // the flat bar over it; the cursor's cell takes no street (the forbidden picture)
        var q = new Queries { Pass = c => c != new MapPos(30, 30), Step = (_, to, _) => to == N(Start, 3) };
        var mode = new StreetBuildMode(null!, q, 0, Start);
        Assert.True(mode.Placing);
        Assert.Equal(2, mode.PlacementKind);
        Assert.Equal(Start, mode.Anchor);
        var m = Markers(mode, new MapPos(30, 30), q);
        Assert.Equal(new StreetCursorMarker(Start, StreetCursorRules.AnchorRegion, true), m[0]);
        var flat = StreetCursorRules.SlopeRegion(0)!.Value;
        var expected = new List<StreetCursorMarker> { m[0] };
        for (int dir = 0; dir < 6; dir++)
        {
            expected.Add(new StreetCursorMarker(N(Start, dir), flat, true));
            if (dir == 3) expected.Add(new StreetCursorMarker(N(Start, dir), flat, true));
        }
        expected.Add(new StreetCursorMarker(new MapPos(30, 30), StreetCursorRules.CursorRegion(false, false), false));
        Assert.Equal(expected, m);
        // the water test gets the cursor's street path: the waypoints, the start alone
        Assert.All(q.StepPaths, p => Assert.Equal(new[] { Start }, p));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(200, 2)]
    [InlineData(201, 108)]
    [InlineData(-201, 214)]
    [InlineData(601, 311)]
    [InlineData(-601, 417)]
    [InlineData(1201, 524)]
    [InlineData(-1201, 629)]
    [InlineData(2400, 524)]
    [InlineData(-2400, 629)]
    public void TheArrowFollowsTheSlopeClassFromTheAnchor(int rise, int x)
    {
        var q = new Queries();
        var mode = new StreetBuildMode(null!, q, 0, Start);
        var target = N(Start, 0);
        var m = Markers(mode, Start, q, c => c == target ? 500 + rise : 500);
        var at = m.Single(k => k.Cell == target);
        Assert.Equal(new Godot.Rect2(x, 707, 94, 73), at.Region);
    }

    [Theory]
    [InlineData(2401)]
    [InlineData(-2401)]
    public void ACliffStepShowsNoArrow(int rise)
    {
        // +4 is the atlas's empty pixel; −4 has no case in the original's switch (it repeats the previous picture, a UI bug the
        // remake does not keep)
        var q = new Queries();
        var mode = new StreetBuildMode(null!, q, 0, Start);
        var target = N(Start, 0);
        var m = Markers(mode, Start, q, c => c == target ? rise : 0);
        Assert.DoesNotContain(m, k => k.Cell == target);
    }

    [Fact]
    public void AfterALandClickTheAnchorMovesAndThePathsNeighboursGetTheCircularArrow()
    {
        var q = new Queries();
        var mode = new StreetBuildMode(null!, q, 0, Start);
        var click = new MapPos(14, 10);
        Assert.Equal(StreetClick.Accepted, mode.HandleClick(click, new List<IGameCommand>()));
        Assert.Equal(1, mode.PlacementKind);
        Assert.Equal(click, mode.Anchor);
        Assert.Equal(new[] { new MapPos(10, 10), new MapPos(11, 10), new MapPos(12, 10), new MapPos(13, 10), click }, mode.CursorPath);
        q.Step = (_, _, _) => true;
        var m = Markers(mode, new MapPos(20, 10), q);
        Assert.Equal(new StreetCursorMarker(click, StreetCursorRules.AnchorRegion, true), m[0]);
        // (13, 10) lies on the plan: the circular arrow; the water rule is not asked for a land street (kind 1)
        Assert.Contains(new StreetCursorMarker(new MapPos(13, 10), StreetCursorRules.OnPathRegion, true), m);
        Assert.Equal(1 + 6 + 1, m.Count);
        Assert.Empty(q.StepPaths);
    }

    [Fact]
    public void TheCursorsMarkerShowsAFlagWhereOneFits()
    {
        var q = new Queries { Flag = c => c == new MapPos(20, 20) };
        var mode = new StreetBuildMode(null!, q, 0, Start);
        Assert.Equal(StreetCursorRules.CursorRegion(true, true), Markers(mode, new MapPos(20, 20), q)[^1].Region);
        Assert.Equal(new Godot.Rect2(92, 600, 82, 85), StreetCursorRules.CursorRegion(true, true));
        Assert.Equal(StreetCursorRules.CursorRegion(true, false), Markers(mode, new MapPos(21, 20), q)[^1].Region);
        Assert.Equal(new Godot.Rect2(4, 600, 82, 85), StreetCursorRules.CursorRegion(true, false));
        Assert.Equal(new Godot.Rect2(179, 600, 82, 85), StreetCursorRules.CursorRegion(false, true));
    }

    [Fact]
    public void NothingWithoutPlacementOrOffTheMap()
    {
        var q = new Queries();
        var mode = new StreetBuildMode(null!, q, 0, Start);
        Assert.Empty(Markers(mode, new MapPos(-1, 5), q));
        Assert.Empty(Markers(mode, MapPos.None, q));
        mode.Cancel(deferred: true, new List<IGameCommand>());
        Assert.False(mode.Placing);
        Assert.Empty(Markers(mode, new MapPos(20, 20), q));
    }
}
