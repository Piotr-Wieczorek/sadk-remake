using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A <c>map.cellOwner</c> layer (WorldRuleTests): only the original's first rule holds (a source nearer than 3 owns the
/// cell); every other cell has no owner.
/// </summary>
[SlotImplementation]
public sealed class TightTerritory(ICellOwnerRule below) : CellOwnerLayer(below)
{
    [ThreadStatic] public static int Asked;

    public override int Owner(in CellOwnerQuery q)
    {
        Asked++;
        foreach (var s in q.Sources)
            if (HexGrid.Distance(s.Cell, q.Cell) < 3) return s.Player;
        return -1;
    }
}

/// <summary>
/// A <c>map.cellOwner</c> layer that forwards (WorldRuleTests): the territory must be the original's.
/// </summary>
[SlotImplementation]
public sealed class ForwardingCellOwner(ICellOwnerRule below) : CellOwnerLayer(below);

/// <summary>
/// A <c>map.resourceConsume</c> layer (WorldRuleTests): no cell ever runs dry.
/// </summary>
[SlotImplementation]
public sealed class EndlessGround(IResourceConsumeRule below) : ResourceConsumeLayer(below)
{
    public override CellResource After(in ResourceConsumeQuery q) => q.Before;
}

/// <summary>
/// A <c>map.resourceConsume</c> layer with a wrong answer (WorldRuleTests): an amount above the cap.
/// </summary>
[SlotImplementation]
public sealed class OverfullGround(IResourceConsumeRule below) : ResourceConsumeLayer(below)
{
    public override CellResource After(in ResourceConsumeQuery q) => new(GroundResources.Cap + 1, q.Before.Type);
}

/// <summary>
/// A <c>map.resourceConsume</c> layer that forwards (WorldRuleTests): the original's consume.
/// </summary>
[SlotImplementation]
public sealed class ForwardingResourceConsume(IResourceConsumeRule below) : ResourceConsumeLayer(below);
