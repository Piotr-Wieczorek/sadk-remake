using Sadk.Engine.Simulation;
using Core.Game;

namespace SimTestTypes;

/// <summary>
/// A <c>players.hostility</c> layer (PlayerRuleTests): nobody is an enemy, and everyone shares sight.
/// </summary>
[SlotImplementation]
public sealed class EveryoneAtPeace(IHostilityRule below) : HostilityLayer(below)
{
    public override bool IsEnemy(in HostilityQuery q) => false;

    public override bool SharesSight(in HostilityQuery q) => true;
}

/// <summary>
/// A <c>players.hostility</c> layer that forwards (PlayerRuleTests): the original's answers.
/// </summary>
[SlotImplementation]
public sealed class ForwardingHostility(IHostilityRule below) : HostilityLayer(below);

/// <summary>
/// A <c>players.hostility</c> layer with a relation of its own (PlayerRuleTests): a vassal is never its lord's enemy and sees
/// nothing of it; the rest is the base game's.
/// </summary>
[SlotImplementation]
public sealed class Vassals(IHostilityRule below) : HostilityLayer(below)
{
    public static PlayerRelation Vassal => PlayerRelation.Named("test.vassal");

    public override bool IsEnemy(in HostilityQuery q) => q.Relation != Vassal && base.IsEnemy(q);

    public override bool SharesSight(in HostilityQuery q) => q.Relation != Vassal && base.SharesSight(q);
}

/// <summary>
/// A <c>players.startLevel</c> layer (PlayerRuleTests): no player gets the bonus stock, slot 0's mines need no food.
/// </summary>
[SlotImplementation]
public sealed class Handicaps(IStartLevelRule below) : StartLevelLayer(below)
{
    public override bool GetsStartBonus(in StartLevelQuery q) => false;

    public override bool MinesNeedFood(in StartLevelQuery q) => q.Player != 0 && base.MinesNeedFood(q);
}

/// <summary>
/// A <c>players.startLevel</c> layer that forwards (PlayerRuleTests).
/// </summary>
[SlotImplementation]
public sealed class ForwardingStartLevel(IStartLevelRule below) : StartLevelLayer(below);

/// <summary>
/// A <c>match.playerStart</c> layer (PlayerRuleTests): every player starts with five more of the good 0x301 (the fixture's
/// plank).
/// </summary>
[SlotImplementation]
public sealed class MorePlanks(IPlayerStartRule below) : PlayerStartLayer(below)
{
    public override StartPlan Plan(in PlayerStartQuery q)
    {
        var plan = base.Plan(q);
        return plan with { InitialGoods = [.. plan.InitialGoods, (0x301, 5)] };
    }
}

/// <summary>
/// A <c>match.playerStart</c> layer that forwards (PlayerRuleTests).
/// </summary>
[SlotImplementation]
public sealed class ForwardingPlayerStart(IPlayerStartRule below) : PlayerStartLayer(below);

/// <summary>
/// A <c>match.playerStart</c> layer with a wrong answer (PlayerRuleTests): a start outside the map.
/// </summary>
[SlotImplementation]
public sealed class StartOffTheMap(IPlayerStartRule below) : PlayerStartLayer(below)
{
    public override StartPlan Plan(in PlayerStartQuery q) => base.Plan(q) with { Position = new Sadk.Engine.Simulation.MapPos(-5, -5) };
}

/// <summary>
/// A <c>players.lowStock</c> layer (PlayerRuleTests): no warnings at all.
/// </summary>
[SlotImplementation]
public sealed class NoLowStockWarnings(ILowStockRule below) : LowStockLayer(below)
{
    [ThreadStatic] public static int Asked;

    public override IReadOnlyList<(Sadk.Engine.Registry.RegistryEntry Good, int Threshold)> Goods(in LowStockQuery q)
    {
        Asked++;
        return [];
    }

    public override int Soldiers(in LowStockQuery q) => 0;
}

/// <summary>
/// A <c>players.lowStock</c> layer that forwards (PlayerRuleTests).
/// </summary>
[SlotImplementation]
public sealed class ForwardingLowStock(ILowStockRule below) : LowStockLayer(below);
