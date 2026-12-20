using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's <c>terrain.walk</c> layer (TerrainWalkTests): slopes do not slow a step and every step costs what a level one does.
/// </summary>
[SlotImplementation]
public sealed class FlatTerrainWalk(ITerrainWalkRule below) : TerrainWalkLayer(below)
{
    public override float SpeedFactor(in TerrainWalkQuery q) => 1f;

    public override int StepCost(in TerrainWalkQuery q) => base.StepCost(q with { SlopeClass = 0 });
}

/// <summary>
/// A mod's <c>terrain.walk</c> layer whose answer a world refuses: a steep step that never ends.
/// </summary>
[SlotImplementation]
public sealed class StuckTerrainWalk(ITerrainWalkRule below) : TerrainWalkLayer(below)
{
    public override float SpeedFactor(in TerrainWalkQuery q) => q.SlopeClass == 4 ? 0f : base.SpeedFactor(q);
}
