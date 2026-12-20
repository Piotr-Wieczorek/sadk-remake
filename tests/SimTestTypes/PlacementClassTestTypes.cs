using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's placement class (PlacementClassTests): a terrace of two cells, the anchor and its direction-3 neighbour, whose
/// neighbours may be as steep as any slope class (4) against the average of radius 1, asked on its own.
/// </summary>
[SlotImplementation(Name)]
public sealed class TerracePlot : PlacementClassKind
{
    public const string Name = "test.class.terrace";

    public override int Id => 7;

    public override IReadOnlyList<int> FootprintSteps => [3];

    public override int NeighbourAverageRadius => 1;

    public override int SlopeLimit => 4;
}

/// <summary>
/// A mod's class under a base game's number: refused.
/// </summary>
[SlotImplementation("test.class.taken")]
public sealed class TakenIdPlot : PlacementClassKind
{
    public override int Id => 2;
}
