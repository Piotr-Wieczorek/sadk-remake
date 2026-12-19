using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.MapEditor;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map editor's code-review round: the guarded stroke's rollback, the boundary to mod code, and Check map asking the
/// placement's rules.
/// </summary>
public sealed class EditorReviewTests
{
    /// <summary>
    /// A change that throws inside an open edit is taken back by <c>Undo(End())</c> as the guarded stroke does: the edit is closed,
    /// and the map is as it was.
    /// </summary>
    [Fact]
    public void AThrowingChangeInAnOpenEditIsTakenBackAndClosed()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var edit = s.Edit;
        var cell = new MapPos(20, 20);
        int before = edit.Map.HeightAt(cell.SampleVertex);
        edit.Begin("test");
        try
        {
            edit.SetHeight(cell.SampleVertex, before + 3);
            throw new InvalidCastException("a mod's change");
        }
        catch (Exception)
        {
            if (edit.Open is not null) edit.Undo(edit.End());
        }
        Assert.Null(edit.Open);
        Assert.Equal(before, edit.Map.HeightAt(cell.SampleVertex));
    }

    /// <summary>
    /// A check that throws something other than the few the runner used to expect (an InvalidCastException) is reported as a problem
    /// with its registration id; the checks after it still run.
    /// </summary>
    [Fact]
    public void ACheckThatThrowsIsReportedWithItsId()
    {
        using var bad = TestRegistrar.To.Register(MapChecks.Registry, new MapCheck("test.bad", 9000, _ => throw new InvalidCastException("boom")));
        using var good = TestRegistrar.To.Register(MapChecks.Registry, new MapCheck("test.good", 9100,
            _ => [new MapProblem(ProblemLevel.Warning, "fine", null)]));
        var problems = MapChecks.Run(new MapCheckInput(null!, null!, null!));
        Assert.Contains(problems, p => p.Level == ProblemLevel.Error && p.Text.StartsWith("!core.mapeditor.check.failed"));
        Assert.Contains(problems, p => p.Text == "fine");
    }

    /// <summary>
    /// Check map's deposit and animal reasons are the placement's own (<c>MapEditing.WhyNotDeposit</c>, <c>WhyNotAnimal</c>): on
    /// three shipped maps the cells it lists are the cells the raw grid bits it used to read list.
    /// </summary>
    [Theory]
    [InlineData("MP_2P_steinfjord")]
    [InlineData("MP_4P_icicles")]
    [InlineData("MP_6P_ship_ahoi")]
    public void CheckMapListsWhatTheGridBitsListed(string name)
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map(name);
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, loaded);
        var map = s.Edit.Map;
        var world = s.World;
        List<IEntityView> Of(EntityKind kind)
        {
            var ids = new List<EntityId>();
            world.Query(kind, map.All, ids);
            return ids.Select(i => world.TryGet<IEntityView>(i, out var v) ? v : null).OfType<IEntityView>().ToList();
        }
        bool Blocking(MapPos c) => MatchKit.Registry.TryGetById(BaseKinds.Pattern, map.PatternAt(c), out var p) && p.Definition is PatternDef { Blocked: true };
        var expected = new List<MapPos>();
        foreach (var d in Of(EntityKind.Deposit))
            if (map.InMap(d.Cell) && (map.HasBits(d.Cell, GridBits.Water) || map.InVertexGrid(d.FinePos) && map.HeightAt(d.FinePos) < map.WaterLevel
                                      || map.HasBits(d.Cell, GridBits.Cliff) || Blocking(d.Cell)))
                expected.Add(d.Cell);
        foreach (var a in Of(EntityKind.Animal))
            if (map.InMap(a.Cell) && (map.HasBits(a.Cell, GridBits.Water) || map.HasBits(a.Cell, GridBits.Cliff) || Blocking(a.Cell)
                                      || (map.GridStateAt(a.Cell) & MapChecks.AnimalBlockingBits) != 0))
                expected.Add(a.Cell);
        var listed = MapChecks.Objects(new MapCheckInput(world, EditorWorlds.ExportMap(world, loaded.Map), MatchKit.Registry))
            .Where(p => p.Cell is not null && p.Text.Length > 0 && p.Fix is not null).Select(p => p.Cell!.Value).ToList();
        Assert.Equal(expected.OrderBy(c => c.Y).ThenBy(c => c.X), listed.OrderBy(c => c.Y).ThenBy(c => c.X));
    }
}
