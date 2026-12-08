using Core.Game.Entities;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Chests;

/// <summary>
/// A map chest (<c>LogicChest</c>, 0x30 bytes, ctor S 00539240; logic-core.md §3.5): a <c>NLogic::Unique</c> on a cell that the
/// player whose territory covers it for <see cref="ChestSystem.OwningTime"/> ticks opens (<see cref="ChestSystem"/>). It holds
/// goods (<see cref="ContentKind"/> 1: <c>logic.map_createChest</c>) or, in a network match, the referee's chest number
/// (kind 0: <see cref="ChestSystem.DistributeForNetworkMatch"/>). <see cref="MapEntity.Owner"/> is <c>+0x18</c>, the player
/// whose territory held the cell at the last update (−1 none), frozen once the chest is open.
/// <para>
/// Its <see cref="MapEntity.Type"/> is the doodad it is drawn as: the game config's chest doodad while closed, the open-chest
/// doodad once open (<c>cfg_setChestDoodadId</c>, <c>cfg_setOpenChestDoodadId</c>; the render side's <c>OnChestCreated</c>
/// S 006819e0 and <c>OnChestOpened</c> S 00680c80 pick them the same way). Null when the config names none.
/// </para>
/// </summary>
[ModApi]
public sealed class Chest : MapEntity
{
    /// <summary>
    /// The content kind of a chest with goods (<c>logic.map_createChest</c> S 005ad740, the debug map tool S 00604dd0).
    /// </summary>
    public const int GoodsContent = 1;

    /// <summary>
    /// The content kind of a network match's chest (S 00775dd0): its content is the referee's (<see cref="ChestId"/>).
    /// </summary>
    public const int RefereeContent = 0;

    public override EntityKind Kind => EntityKind.Chest;

    /// <summary>
    /// <c>+0x1c</c>: <see cref="GoodsContent"/> or <see cref="RefereeContent"/>; a save stores every kind but 1 as kind 0's record.
    /// </summary>
    public int ContentKind { get; internal set; } = -1;

    /// <summary>
    /// <c>+0x20</c>: the good's id (−1 none), for <see cref="GoodsContent"/>.
    /// </summary>
    public int GoodId { get; internal set; } = -1;

    /// <summary>
    /// <c>+0x24</c>: the number of units, for <see cref="GoodsContent"/>.
    /// </summary>
    public int GoodCount { get; internal set; }

    /// <summary>
    /// <c>+0x28</c>: the referee's chest number of a network match's chest (a draw of the distribution's generator).
    /// </summary>
    public uint ChestId { get; internal set; }

    /// <summary>
    /// <c>+0x2c</c>: the ticks the cell has stayed in <see cref="MapEntity.Owner"/>'s territory (signed; the update counts it
    /// also while the cell is nobody's).
    /// </summary>
    public int OpenProgress { get; internal set; }

    /// <summary>
    /// <c>LogicChest::SetContentGood</c> S 005391e0: the good and its count, unchecked.
    /// </summary>
    public void SetContentGood(int goodId, int count)
    {
        GoodId = goodId;
        GoodCount = count;
    }

    /// <summary>
    /// <c>LogicChest::IsOpenable</c> S 00539210: an owner, and at least <paramref name="owningTime"/> ticks of progress (signed).
    /// </summary>
    public bool IsOpen(int owningTime) => Owner != -1 && owningTime <= OpenProgress;
}

/// <summary>
/// A chest was opened (<c>LogicChestSystem::Update</c> S 0052d660, the tick its progress reached the owning time): announced
/// after the <c>chests.opened</c> rule (<see cref="IChestOpenedRule"/>) paid its content, before the chest's look turns to the
/// open-chest doodad and the messages go out.
/// </summary>
/// <param name="Chest">the chest</param>
/// <param name="Player">the player who opened it (its owner)</param>
/// <param name="ContentKind">its <see cref="Chest.ContentKind"/></param>
/// <param name="Cell">its cell</param>
[ModApi]
public sealed record ChestOpened(EntityId Chest, int Player, int ContentKind, MapPos Cell) : SimEvent;

/// <summary>
/// What <see cref="IChestOpenedRule"/> is asked: a chest that has just opened, its owner the player who opened it.
/// </summary>
/// <param name="Chest">the chest, open</param>
/// <param name="Chests">the chest system</param>
[ModApi]
public readonly record struct ChestOpenedQuery(Chest Chest, ChestSystem Chests);

/// <summary>
/// <c>chests.opened</c>: what opening a chest gives its owner (the chest system's observers, notified in
/// <c>LogicChestSystem::Update</c> S 0052d660). The base game's (<see cref="OriginalChestOpened"/>) is the village's observer.
/// </summary>
[ModApi]
[GameRule("chests.opened")]
public interface IChestOpenedRule
{
    /// <summary>
    /// Pays the chest's content (once, on the tick it opens).
    /// </summary>
    void Open(in ChestOpenedQuery query);
}

/// <summary>
/// The base of a layer of <c>chests.opened</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class ChestOpenedLayer(IChestOpenedRule below) : StackedRule<IChestOpenedRule>(below), IChestOpenedRule
{
    /// <inheritdoc cref="IChestOpenedRule.Open"/>
    public virtual void Open(in ChestOpenedQuery query) => Below.Open(query);
}

/// <summary>
/// core.game's <c>chests.opened</c> (<see cref="IChestOpenedRule"/>), <c>NVillage::System::AddGoodsToPlayerStoreBuilding</c>
/// S 005587c0: a chest with goods puts them into the output stock of the owner's headquarters (the first building of the
/// village's depot list owned by the player whose type is a headquarters type, finished or not:
/// <c>FindPlayerBuildingWithDefFlags</c> S 005579a0); without one the goods are lost. A network match's chest gives nothing
/// here: its content is the referee's (<c>Referee_OnChestOpened_SendClaimChest</c> S 00782a60, the second observer, sends
/// <c>ClaimChest</c> 0xDAC with the chest number; [TODO] S 00782a60: the referee is not built).
/// </summary>
[Rule]
public sealed class OriginalChestOpened : IChestOpenedRule
{
    /// <summary>
    /// The rule without a mod set (a world built without rules).
    /// </summary>
    public static OriginalChestOpened Instance { get; } = new();

    public void Open(in ChestOpenedQuery query)
    {
        var c = query.Chest;
        var world = query.Chests.World;
        if (c.ContentKind != Chest.GoodsContent || !world.TryGetSystem<Village.VillageSystem>(out var village)) return;
        Village.Building? hq = null;
        foreach (var b in village.DepotBuildings)
            if (b.Owner == c.Owner && Village.VillageSystem.IsHeadquartersType(b.Definition)) { hq = b; break; }
        if (hq is null) return;
        // Stock::AddEntry S 00539e10 with the chest's GoodAmount; a good id the registry does not know has no stock entry
        // [deviation: the original adds an entry for any id] S 005587c0
        if (world.Registry is { } registry && registry.TryGetById(Sadk.Engine.Content.BaseKinds.Good, c.GoodId, out var good))
            village.AddToStock(hq, good, c.GoodCount);
    }
}
