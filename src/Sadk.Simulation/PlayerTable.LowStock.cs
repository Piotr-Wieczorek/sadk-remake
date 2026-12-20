using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// What <see cref="ILowStockRule"/> is asked: an active player and its tribe.
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct LowStockQuery(int Player, RegistryEntry Tribe, TribeDef TribeDef);

/// <summary>
/// <c>players.lowStock</c>: what a player is warned of running short of (<c>Player::Update</c> S 005bf8a0 phase 10,
/// players-victory.md §3.9 step 5): the goods whose building and mobile stocks together hold fewer than their threshold
/// (<c>!low resources</c>, one message per good in the list's order) and the stocked soldiers below which <c>!low soldiers</c>
/// is posted. The base game's (<see cref="CoreGameLowStock"/>) is the original's: the costs of the tribe's construction good
/// (20, then 10 less for each further one) and its worker tool (5) (<see cref="PlayerTable.LowResourceThresholds"/>), and 5
/// soldiers.
/// <para>
/// The table asks it once per player and tribe and keeps the answer for the match (a derived table, neither saved nor hashed);
/// the counts and the message's timing (phase 10 of the player's 22, after tick 50) stay the original's. An answer's goods are
/// goods of the registry; a threshold of 0 or less never warns; a soldier count below 0 is refused.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("players.lowStock")]
public interface ILowStockRule
{
    /// <summary>
    /// The goods and their thresholds, in the order of the warnings.
    /// </summary>
    IReadOnlyList<(RegistryEntry Good, int Threshold)> Goods(in LowStockQuery query);

    /// <summary>
    /// The stocked soldiers (every soldier good of the tribe, every kind and level, <see cref="PlayerTable.StockedSoldiers"/>)
    /// below which the player is warned; 0 never warns.
    /// </summary>
    int Soldiers(in LowStockQuery query);
}

/// <summary>
/// core.game's <c>players.lowStock</c> (<see cref="ILowStockRule"/>): S 005bf8a0's lists.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameLowStock : ILowStockRule
{
    /// <summary>
    /// The soldier count of <c>!low soldiers</c> (S 005bf8a0: fewer than 5).
    /// </summary>
    public static int SoldierThreshold => 5;

    /// <summary>
    /// <see cref="PlayerTable.LowResourceThresholds"/> of the tribe.
    /// </summary>
    public virtual IReadOnlyList<(RegistryEntry Good, int Threshold)> Goods(in LowStockQuery q) => PlayerTable.LowResourceThresholds(q.TribeDef);

    /// <summary>
    /// <see cref="SoldierThreshold"/>.
    /// </summary>
    public virtual int Soldiers(in LowStockQuery q) => SoldierThreshold;
}

public sealed partial class PlayerTable
{
    // per slot: the tribe the low-stock lists were asked for and the answer (players.lowStock), derived, not saved
    readonly (TribeDef? Tribe, IReadOnlyList<(RegistryEntry Good, int Threshold)> Goods, int Soldiers)[] lowStock =
        new (TribeDef?, IReadOnlyList<(RegistryEntry, int)>, int)[SlotCount];

    /// <summary>
    /// The player's low-stock lists (<see cref="ILowStockRule"/>), asked once per tribe and kept.
    /// </summary>
    [ModApi(Since = "0.4")]
    public (IReadOnlyList<(RegistryEntry Good, int Threshold)> Goods, int Soldiers) LowStockOf(Player p)
    {
        if (p.Tribe is not { } entry || p.TribeDef is not { } tribe || !IsSlot(p.Index)) return (Array.Empty<(RegistryEntry, int)>(), 0);
        ref var cached = ref lowStock[p.Index];
        if (cached.Tribe != tribe)
        {
            var rule = World.Rules.Slot<ILowStockRule>().Top;
            var q = new LowStockQuery(p.Index, entry, tribe);
            var goods = rule.Goods(q) ?? throw new InvalidOperationException($"players.lowStock gave player {p.Index} no goods list (an empty list is none)");
            int soldiers = rule.Soldiers(q);
            if (soldiers < 0) throw new InvalidOperationException($"players.lowStock gave player {p.Index} a soldier count of {soldiers}");
            foreach (var (good, _) in goods)
                if (good?.Definition is not GoodDef)
                    throw new InvalidOperationException($"players.lowStock gave player {p.Index} {good?.Key ?? "null"}, which is no good");
            cached = (tribe, goods, soldiers);
        }
        return (cached.Goods, cached.Soldiers);
    }
}
