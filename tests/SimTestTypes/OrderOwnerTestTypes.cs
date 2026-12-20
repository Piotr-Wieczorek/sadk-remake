using Core.Game.AI;
using Core.Game.AI.Construction;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A mod's order owner of the computer players' construction (OrderOwnerKindTests), as a mod of owner "test" brings it.

/// <summary>
/// What the test owner asked and was told, per player slot, saved with the match: the owner keeps its request here and makes
/// its order object from these fields, so a loaded match polls the same request.
/// </summary>
[SimSystem("test.aiOrders")]
public sealed class TestOrderLog : SimSystem
{
    [Saved] public List<int> Requested = new();
    [Saved] public List<float> RequestedAt = new();
    [Saved] public List<int> Placed = new();
    [Saved] public List<int> Finished = new();
    [Saved] public int ForesterAsks;

    readonly ConstructionOrder[] orders = Enumerable.Range(0, 8).Select(_ => new ConstructionOrder()).ToArray();

    public ConstructionOrder OrderOf(int slot) => orders[slot];
}

/// <summary>
/// Once per player a request for the tribe's plain depot around its start, priority 1000 (above every base owner's), until the
/// construction system reports its end.
/// </summary>
[SlotImplementation(Name)]
public sealed class TestDepotOrders : AiOrderOwner
{
    public const string Name = "test.depotOrders";

    public override int Id => 20;

    public override ConstructionOrder RequestOf(AiPlayer player)
    {
        var log = player.World.System<TestOrderLog>();
        var order = log.OrderOf(player.Slot);
        int at = log.Requested.IndexOf(player.Slot);
        if (at < 0)
        {
            log.Requested.Add(player.Slot);
            log.RequestedAt.Add(player.Now);
            at = log.Requested.Count - 1;
        }
        if (log.Placed.Contains(player.Slot) || log.Finished.Contains(player.Slot)) order.Invalidate();
        else order.SetRing(player.Cells.DepotCreation.DepotType, player.Start, 8, 1000, log.RequestedAt[at]);
        return order;
    }

    public override void Placed(AiPlayer player, MapPos pos) => player.World.System<TestOrderLog>().Placed.Add(player.Slot);

    public override void Finished(AiPlayer player, bool couldNotAfford) => player.World.System<TestOrderLog>().Finished.Add(player.Slot);
}

/// <summary>
/// Counts the polls of the base forester owner and leaves its requests to it (a wrapper of
/// <see cref="AiOrderOwnerNames.Forester"/>).
/// </summary>
[SlotImplementation(AiOrderOwnerNames.Forester)]
public sealed class CountedForesterOrders(IAiOrderOwner below) : AiOrderOwner(below)
{
    public override ConstructionOrder RequestOf(AiPlayer player)
    {
        player.World.System<TestOrderLog>().ForesterAsks++;
        return base.RequestOf(player);
    }
}

/// <summary>
/// An owner that takes a base game's id.
/// </summary>
[SlotImplementation("test.clashingOrderOwner")]
public sealed class ClashingOrderOwner : AiOrderOwner
{
    public override int Id => 3;
}
