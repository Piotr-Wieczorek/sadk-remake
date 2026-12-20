using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Chests;

/// <summary>
/// The names of the chest contents (<see cref="IChestContent"/>): the registry and the base game's two, the original's content
/// kinds of a <c>LogicChest</c> under their numbers 0 and 1.
/// </summary>
[ModApi(Since = "0.4")]
public static class ChestContentNames
{
    /// <summary>
    /// The registry of the chest contents.
    /// </summary>
    public const string Registry = "chests.content";

    /// <summary>
    /// 0: a network match's chest, its content the referee's (<see cref="Chest.ChestId"/>, S 00775dd0).
    /// </summary>
    public const string Referee = "chests.content.referee";

    /// <summary>
    /// 1: goods (<see cref="Chest.GoodId"/>, <see cref="Chest.GoodCount"/>; <c>logic.map_createChest</c> S 005ad740).
    /// </summary>
    public const string Goods = "chests.content.goods";
}

/// <summary>
/// What a chest holds and gives, a kind of the chests (docs/remake/mods.md §14.6): the content its <see cref="Chest.ContentKind"/>
/// names. The base game's opening rule (<see cref="OriginalChestOpened"/>, <c>chests.opened</c>) asks the content to pay itself
/// on the tick the chest opens; the chest's record holds the good and its count for a content that
/// <see cref="HoldsGoods"/>, else the chest number (<c>LogicChest::Store</c> S 00539360). The base game's two are the original's
/// kinds 0 and 1; a mod adds a content under a name of its own with an id of 2 or more and places a chest with it
/// (<see cref="ChestSystem.AddChest(string, MapPos)"/>); what more it keeps per chest goes into the mod's own state. A save that
/// names a kind no content of the match has is refused. A class with a parameterless constructor under a base name replaces
/// that content (its id must stay the same). One object serves every match: a content keeps nothing of its own.
/// <code><![CDATA[
/// [SlotImplementation("treasure.map")]
/// public sealed class TreasureMap : ChestContentKind
/// {
///     public override int Id => 2;
///     public override void Open(in ChestOpenedQuery query) => Explore.Reveal(query.Chests.World, query.Chest.Owner);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(ChestContentNames.Registry, Pieces = true)]
public interface IChestContent
{
    /// <summary>
    /// The content's number, a chest's <see cref="Chest.ContentKind"/>: the original's 0 and 1 for the base game's, 2 or more for
    /// a mod's. Unique in the mod set; saved with every chest.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// The chest's record holds <see cref="Chest.GoodId"/> and <see cref="Chest.GoodCount"/> (the original's kind 1); otherwise
    /// <see cref="Chest.ChestId"/>.
    /// </summary>
    bool HoldsGoods { get; }

    /// <summary>
    /// Pays the chest's content to its owner, once, on the tick it opens. It runs inside the simulation's tick.
    /// </summary>
    void Open(in ChestOpenedQuery query);
}

/// <summary>
/// The base of a chest content (<see cref="IChestContent"/>): the chest number in the record, nothing paid.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class ChestContentKind : IChestContent
{
    /// <inheritdoc/>
    public abstract int Id { get; }

    /// <inheritdoc/>
    public virtual bool HoldsGoods => false;

    /// <inheritdoc/>
    public virtual void Open(in ChestOpenedQuery query) { }
}

/// <summary>
/// The network match's chest (kind 0): its content is the referee's (<c>Referee_OnChestOpened_SendClaimChest</c> S 00782a60,
/// the chest system's second observer, sends <c>ClaimChest</c> 0xDAC with the chest number); nothing is paid here.
/// [TODO] S 00782a60: the referee is not built.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(ChestContentNames.Referee)]
public sealed class CoreGameRefereeContent : ChestContentKind
{
    /// <inheritdoc/>
    public override int Id => Chest.RefereeContent;
}

/// <summary>
/// Goods (kind 1), <c>NVillage::System::AddGoodsToPlayerStoreBuilding</c> S 005587c0: the goods go into the output stock of
/// the owner's headquarters (the first building of the village's depot list owned by the player whose type is a headquarters
/// type, finished or not: <c>FindPlayerBuildingWithDefFlags</c> S 005579a0); without one the goods are lost.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(ChestContentNames.Goods)]
public sealed class CoreGameGoodsContent : ChestContentKind
{
    /// <inheritdoc/>
    public override int Id => Chest.GoodsContent;

    /// <inheritdoc/>
    public override bool HoldsGoods => true;

    /// <inheritdoc/>
    public override void Open(in ChestOpenedQuery query)
    {
        var c = query.Chest;
        var world = query.Chests.World;
        if (!world.TryGetSystem<Village.VillageSystem>(out var village)) return;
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

public sealed partial class ChestSystem
{
    IChestContent[]? contents;
    Dictionary<string, int>? contentIds;

    /// <summary>
    /// The base game's contents (<see cref="ChestContentNames"/>) are the original's two kinds.
    /// </summary>
    public static int BaseContentCount => 2;

    /// <summary>
    /// The match's chest contents (<see cref="IChestContent"/>, docs/remake/mods.md §14.6) in the order of their ids: the base
    /// game's two, then a mod's. Resolved once per world.
    /// </summary>
    /// <exception cref="InvalidOperationException">a base content is missing, two contents share an id, or a mod's id is below 2</exception>
    public IReadOnlyList<IChestContent> Contents => contents ??= ResolveContents();

    /// <summary>
    /// The content a chest's kind names, or null when the match has none with the id.
    /// </summary>
    public IChestContent? ContentOf(int kind)
    {
        var all = contents ??= ResolveContents();
        if (kind >= 0 && kind < BaseContentCount) return all[kind];
        foreach (var c in all)
            if (c.Id == kind) return c;
        return null;
    }

    /// <summary>
    /// The id of the content registered under the name, or null.
    /// </summary>
    public int? ContentId(string name)
    {
        if (contentIds is null)
        {
            var ids = new Dictionary<string, int>();
            if (World.Named.Registry(ChestContentNames.Registry) is { } registry)
                foreach (var e in registry.Entries)
                    if (World.Named.TryGet<IChestContent>(ChestContentNames.Registry, e.Name, out var content)) ids[e.Name] = content.Id;
            contentIds = ids;
        }
        return contentIds.TryGetValue(name, out int id) ? id : null;
    }

    /// <summary>
    /// A chest of the content registered under the name (<see cref="AddChest(int, MapPos)"/>).
    /// </summary>
    /// <exception cref="ArgumentException">no content of the match has the name</exception>
    public Chest AddChest(string content, MapPos cell) =>
        AddChest(ContentId(content) ?? throw new ArgumentException($"no chest content is named {content}", nameof(content)), cell);

    IChestContent[] ResolveContents()
    {
        var found = new List<(string Name, IChestContent Content)>();
        if (World.Named.Registry(ChestContentNames.Registry) is { } registry)
            foreach (var e in registry.Entries)
                if (World.Named.TryGet<IChestContent>(ChestContentNames.Registry, e.Name, out var content)) found.Add((e.Name, content));
        found.Sort((a, b) => a.Content.Id.CompareTo(b.Content.Id));
        for (int i = 1; i < found.Count; i++)
            if (found[i].Content.Id == found[i - 1].Content.Id)
                throw new InvalidOperationException($"the chest contents {found[i - 1].Name} and {found[i].Name} share the id {found[i].Content.Id}");
        for (int id = 0; id < BaseContentCount; id++)
            if (id >= found.Count || found[id].Content.Id != id)
                throw new InvalidOperationException($"the chest content {id} of the base game is missing (a mod's content needs an id of {BaseContentCount} or more)");
        return found.Select(f => f.Content).ToArray();
    }
}
