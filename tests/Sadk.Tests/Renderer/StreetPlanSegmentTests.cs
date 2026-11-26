using Core.Game.Net;
using Core.Game.Rendering.Selection;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// <c>StreetBuildMode::PlanSegment</c> S 0078b220 (full search, the first click) and <c>RebuildPath</c> S 0078b510 against
/// scripted street queries: the original's pre-tests decide the candidates (<c>IsPlayerUnlinkedShoreFlagAt</c> and
/// <c>CanStreetStepTo</c> for water, <c>CanStreetPassCell</c> for land), the land street wins only when strictly shorter, a
/// failed water plan falls back to land without the pass test.
/// </summary>
public sealed class StreetPlanSegmentTests
{
    static readonly MapPos Start = new(10, 10), Target = new(14, 10);

    sealed class Queries : IStreetNetQueries
    {
        public bool ShoreFlag, StepTo, PassCell;
        public int? WaterLength, LandLength;
        public EntityId Construction = EntityId.None;
        public List<(StreetType Type, EntityId Street)> Searches { get; } = new();

        public bool CanPlaceFlagAt(int player, MapPos cell) => true;

        public bool PreviewStreet(int player, StreetType type, IReadOnlyList<MapPos> path, MapPos to, List<MapPos> cells, EntityId street)
        {
            Searches.Add((type, street));
            cells.Clear();
            int? n = type == StreetType.Water ? WaterLength : LandLength;
            if (n is not { } len) return false;
            // the route: the path's end first, then len − 1 cells, the target last
            cells.Add(path[^1]);
            for (int i = 1; i < len; i++) cells.Add(new MapPos(path[^1].X + i, path[^1].Y + (type == StreetType.Water ? 1 : 0)));
            cells.Add(to);
            return true;
        }

        public bool CanCompleteStreet(int player, StreetType type, IReadOnlyList<MapPos> path) => false;
        public int GetRemoveBlockReason(EntityId flag) => 0;
        public int GetWaterStreetBlockReason(EntityId flag) => 0;
        public bool CanStreetPassCell(MapPos cell, int player, StreetType type, EntityId street) => PassCell;
        public bool CanStreetStepTo(MapPos from, MapPos to, int player, IReadOnlyList<MapPos>? pathSoFar, EntityId street) => StepTo;
        public bool IsPlayerUnlinkedShoreFlagAt(int player, MapPos cell) => ShoreFlag;
        public EntityId ConstructionStreetOf(int player) => Construction;
        public bool IsPlannerPathValid(int player) => true;
    }

    static (StreetClick Result, StreetBuildMode Mode, List<IGameCommand> Sent) Click(Queries q)
    {
        var mode = new StreetBuildMode(null!, q, 0, Start);
        var sent = new List<IGameCommand>();
        return (mode.HandleClick(Target, sent), mode, sent);
    }

    [Fact]
    public void LandAloneWhenTheStartTakesNoWaterStreet()
    {
        var q = new Queries { ShoreFlag = false, StepTo = true, PassCell = true, WaterLength = 2, LandLength = 6 };
        var (r, mode, sent) = Click(q);
        Assert.Equal(StreetClick.Accepted, r);
        Assert.Equal(StreetType.Land, mode.Type);
        Assert.Equal(new StartStreet(Start.X, Start.Y, false), sent[0]);
        Assert.DoesNotContain(q.Searches, s => s.Type == StreetType.Water);
    }

    [Fact]
    public void TheWaterPreTestFailingRulesOutWaterEvenWhenItsSearchWouldFindARoute()
    {
        // CanStreetStepTo(start, target) fails (e.g. a land shore cell one hex from the start flag): no water candidate
        var q = new Queries { ShoreFlag = true, StepTo = false, PassCell = false, WaterLength = 2 };
        var (r, _, sent) = Click(q);
        Assert.Equal(StreetClick.Refused, r);
        Assert.Empty(sent);
        Assert.Empty(q.Searches);
    }

    [Theory]
    [InlineData(3, 3, StreetType.Water)]
    [InlineData(4, 3, StreetType.Land)]
    [InlineData(2, 3, StreetType.Water)]
    public void WithBothTheLandStreetWinsOnlyWhenStrictlyShorter(int water, int land, StreetType expected)
    {
        var q = new Queries { ShoreFlag = true, StepTo = true, PassCell = true, WaterLength = water, LandLength = land };
        var (r, mode, sent) = Click(q);
        Assert.Equal(StreetClick.Accepted, r);
        Assert.Equal(expected, mode.Type);
        Assert.Equal(new StartStreet(Start.X, Start.Y, expected == StreetType.Water), sent[0]);
    }

    [Fact]
    public void AWaterPlanWithoutARouteFallsBackToLandWithoutThePassTest()
    {
        var q = new Queries { ShoreFlag = true, StepTo = true, PassCell = false, WaterLength = null, LandLength = 5 };
        var (r, mode, _) = Click(q);
        Assert.Equal(StreetClick.Accepted, r);
        Assert.Equal(StreetType.Land, mode.Type);
        // planner0's two searches (the preview refresh after the click re-plans planner1 the same way)
        Assert.Equal(new[] { StreetType.Water, StreetType.Land }, q.Searches.Take(2).Select(s => s.Type));
    }

    [Fact]
    public void TheHoverPlanIsReplannedWithTheStreetUnderConstruction()
    {
        // RebuildPath: the reference street is the player's street under construction; the first click plans without one
        var q = new Queries { PassCell = true, LandLength = 4, Construction = new EntityId(77) };
        var (_, mode, _) = Click(q);
        Assert.Equal(EntityId.None, q.Searches[0].Street);
        q.Searches.Clear();
        mode.UpdatePreview(new MapPos(20, 12));
        Assert.NotEmpty(q.Searches);
        Assert.All(q.Searches, s => Assert.Equal(new EntityId(77), s.Street));
        Assert.NotEmpty(mode.HoverPlan);
        Assert.Equal(Start, mode.HoverPlan[0]);
        Assert.Equal(new MapPos(20, 12), mode.HoverPlan[^1]);
    }
}
