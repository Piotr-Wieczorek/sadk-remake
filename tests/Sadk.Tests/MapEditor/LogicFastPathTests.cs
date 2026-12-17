using Core.MapEditor.Logic;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The logical editor's fast path (deferred water bits over a run) is decided by what each condition says of itself
/// (<see cref="ILogicCondition.ReadsOnlyThroughRunMaps"/>, <see cref="ILogicCondition.Children"/>), not by its assembly.
/// </summary>
public sealed class LogicFastPathTests
{
    sealed class ModCondition : ILogicCondition
    {
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) => true;
    }

    static LogicCatalog CatalogWithMod() =>
        new(LogicBase.Conditions().Append(new LogicConditionType("test.mod", "!test.mod", 9000, [], (_, _) => new ModCondition())),
            LogicBase.Operations(), LogicBase.Kinds(), null!, []);

    [Fact]
    public void AModConditionUnderNeighboursIsFoundThroughChildren()
    {
        var catalog = CatalogWithMod();
        var step = new LogicStep(LogicBase.Prefix + "neighbours") { Child = new LogicStep("test.mod") };
        var neighbours = LogicEngine.Condition(catalog, LogicGrid.Cells, step, 1, []);
        Assert.NotNull(neighbours);
        Assert.True(neighbours.ReadsOnlyThroughRunMaps);
        var child = Assert.Single(neighbours.Children);
        Assert.False(child.ReadsOnlyThroughRunMaps);
    }

    [Fact]
    public void ABaseChildUnderNeighboursReadsOnlyThroughRunMaps()
    {
        var catalog = CatalogWithMod();
        var step = new LogicStep(LogicBase.Prefix + "neighbours") { Child = new LogicStep(LogicBase.Prefix + "none") };
        var neighbours = LogicEngine.Condition(catalog, LogicGrid.Cells, step, 1, []);
        Assert.NotNull(neighbours);
        Assert.All(neighbours.Children, c => Assert.True(c.ReadsOnlyThroughRunMaps));
    }
}
