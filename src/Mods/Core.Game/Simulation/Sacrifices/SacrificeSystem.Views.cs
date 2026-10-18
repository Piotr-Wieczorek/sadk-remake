using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// What the panels, the presentation and (later) the map scripts read of the sacrifices, and the system's state in the save's
// order (quests-sacrifices-stats.md §3.2.1, §3.2.12, §7).
public sealed partial class SacrificeSystem : ISacrificesView
{
    RunningSacrificeInfo Info(RunningSacrifice s) =>
        new(s.Id, s.Building, s.Owner, s.Target, s.Definition, s.StartTick, s.Progress(World.Tick), s.RemainingTicks(World.Tick));

    public IReadOnlyList<RunningSacrificeInfo> RunningOf(int player) =>
        PlayerTable.IsSlot(player) ? players[player].Sacrifices.Select(Info).ToArray() : Array.Empty<RunningSacrificeInfo>();

    /// <summary>
    /// The sacrifices other players aim at <paramref name="player"/> (<c>SacrificePlayerData::CollectIncomingSacrifices</c>
    /// S 00662c70, read 2026-10-16): the records of the other players in index order, each sacrifice whose target is the player in
    /// start order.
    /// </summary>
    public IReadOnlyList<RunningSacrificeInfo> IncomingOf(int player) =>
        players.Where(p => p.PlayerIndex != player).SelectMany(p => p.Sacrifices).Where(s => s.Target == player).Select(Info).ToArray();

    public IReadOnlyList<(RegistryEntry Definition, float Progress)> CooldownsOf(int player)
    {
        if (!PlayerTable.IsSlot(player)) return Array.Empty<(RegistryEntry, float)>();
        var list = new List<(RegistryEntry, float)>();
        foreach (var (id, start) in players[player].Regenerations)
            if (Definition(id) is { } e)
                list.Add((e, (float)unchecked(World.Tick - start) / (float)DefOf(e).RegenerationDelay));
        return list;
    }

    public (RegistryEntry Definition, EntityId Building, float Progress)? ResearchOf(int player)
    {
        if (!PlayerTable.IsSlot(player)) return null;
        var r = players[player].Research;
        return r.Running && r.Definition is { } d ? (d, r.Building, r.Progress(World.Tick)) : null;
    }

    IReadOnlyList<RegistryEntry> ISacrificesView.Offers(int player)
    {
        var list = new List<RegistryEntry>();
        foreach (int id in OfferedTo(player))
            if (Definition(id) is { } e) list.Add(e);
        return list;
    }

    public bool IsResearched(int player, RegistryEntry definition) =>
        PlayerTable.IsSlot(player) && players[player].Research.Researched.ContainsKey(definition.OriginalId ?? -1);

    public (int State, RegistryEntry? Definition, float Delivered)? BuildingState(EntityId building)
    {
        if (BuildingOf(building) is not { } b || !IsSacrificeBuilding(b)) return null;
        var s = b.Sacrifice;
        return (s.State, Definition(s.SacrificeDefId), s.State == VillageSacrifice.Ordered ? CostProgress(b) : 0f);
    }

    int ISacrificesView.CheckCanOrder(EntityId building, RegistryEntry definition) =>
        BuildingOf(building) is { } b && IsSacrificeBuilding(b) ? CheckCanOrder(b, definition.OriginalId ?? -1) : -1;

    int ISacrificesView.CheckCanStart(EntityId building) =>
        BuildingOf(building) is { } b && IsSacrificeBuilding(b) ? CheckCanStart(b) : -1;

    int ISacrificesView.AbortOrCancelBlockReason(EntityId building) =>
        BuildingOf(building) is { } b && IsSacrificeBuilding(b) ? AbortOrCancelBlockReason(b) : -1;

    int ISacrificesView.ResearchState(EntityId building, RegistryEntry definition) =>
        BuildingOf(building) is { } b && IsSacrificeBuilding(b) && PlayerTable.IsSlot(b.Owner) ? ResearchState(b, definition.OriginalId ?? -1) : -1;

    float ISacrificesView.Effective(int player, int type) => Modifiers(player).Effective((SacrificeEffectType)type);

    int ISacrificesView.Flag(int player, int type) => Modifiers(player).Flag((SacrificeEffectType)type);

    bool ISacrificesView.DoublesProduct(int player, RegistryEntry good) => Modifiers(player).DoublesProduct(good);

    bool ISacrificesView.Paused => Paused;

    IReadOnlyList<EntityId> ISacrificesView.SacrificeBuildings =>
        Village is { } village ? village.SacrificeBuildings.Select(b => b.Id).ToArray() : Array.Empty<EntityId>();

    RunningSacrificeInfo? ISacrificesView.ActiveAt(EntityId building) =>
        BuildingOf(building) is { } b && IsSacrificeBuilding(b) && ActiveOf(b) is { } s ? Info(s) : null;

    /// <summary>
    /// The definitions a player is offered at a sacrifice building (<c>nMenu::InfoBoxSacrificeSelect::Update</c> S 00637340;
    /// §3.2.1): the map's list for the tribe id of the building's owner (<c>MapInfo +0x204</c>), then every key of the player's
    /// lock map 2 in ascending id; an id in both appears twice. The panel splits them into a research row and a plain row of 8
    /// each; that is the panel's.
    /// </summary>
    public IReadOnlyList<int> OfferedTo(int player)
    {
        var list = new List<int>();
        if (!PlayerTable.IsSlot(player)) return list;
        if (World.TryGetSystem<MapSystem>(out var map) && map.Info.Sacrifices.TryGetValue(Players[player].TribeId, out var fromMap))
            list.AddRange(fromMap);
        list.AddRange(players[player].AddedOffers.Keys);
        return list;
    }

    /// <summary>
    /// <c>logic.pl_sacrificeStarted(player, defId)</c> S 005b0340: the player owns a running sacrifice of the definition.
    /// </summary>
    public bool SacrificeStarted(int player, int defId) => PlayerTable.IsSlot(player) && players[player].HasSacrificeOf(defId);

    /// <summary>
    /// <c>logic.pl_getSacrificeState(player, defId)</c> S 005b0210: the delivered fraction (<see cref="CostProgress"/>) of the
    /// first finished sacrifice building of the player, in the village's order, that is ordered with the definition; null (the
    /// binding returns nothing) when there is none or the player is no active slot.
    /// </summary>
    public float? OrderProgress(int player, int defId)
    {
        if (!Players.IsActive(player) || Village is not { } village) return null;
        foreach (var b in village.Buildings)
            if (b.Owner == player && b.Finished && IsSacrificeBuilding(b) && b.Sacrifice.State == VillageSacrifice.Ordered
                && b.Sacrifice.SacrificeDefId == defId)
                return CostProgress(b);
        return null;
    }

    /// <summary>
    /// <c>menu.lockSacrifice(player, defId)</c> S 005dab40: a true entry in lock map 1 (codes 6 and 8).
    /// </summary>
    public void LockSacrifice(int player, int defId) => players[player].Locks[defId] = true;

    /// <summary>
    /// <c>menu.unlockSacrifice(player, defId)</c> S 005dabd0: the lock map 1 entry erased.
    /// </summary>
    public void UnlockSacrifice(int player, int defId) => players[player].Locks.Remove(defId);

    /// <summary>
    /// <c>menu.addSacrifice(player, defId, notify)</c> S 005dac60: a lock map 2 entry (the offer); with <c>notify</c>, <c>!New
    /// Sacrifice available</c> (type 4, the definition's name, no position).
    /// </summary>
    public void AddSacrificeOffer(int player, int defId, bool notify)
    {
        players[player].AddedOffers[defId] = true;
        if (notify && Definition(defId) is { } e) Send(player, "!New Sacrifice available", DefOf(e).Name);
    }

    /// <summary>
    /// The state in the save's order (<c>NSacrifice::System::Store</c> S 0065f500, <c>SacrificePlayerData::Store</c> S 00662b40,
    /// <c>Sacrifice::Store</c> S 00661050, <c>SacrificeResearch::Store</c> S 0065fc10; §7): <c>initialized</c>; per player the running
    /// sacrifices <c>{owner, definition id, id, start tick, building, fired bits, target}</c>, the cool-downs, the research
    /// (<c>running</c>, then start tick, building and definition when running; the researched ids; the player index), the
    /// dependencies, the free tickets. Then what the save leaves out: the pause, its start tick, the cinematic flag, the
    /// rebuilt modifier tables and the lock maps. The original's net checksum takes none of it (logic-core.md §3.6): the
    /// building's part is in the village's checksum (<see cref="Building.WriteSacrificeChecksum"/>).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        foreach (var p in players)
        {
            w.Int32(p.Sacrifices.Count);
            foreach (var s in p.Sacrifices)
            {
                w.Int32(s.Owner);
                w.Int32(s.DefinitionId);
                w.Int64(s.Id.Value);
                w.Int32(s.StartTick);
                w.Int64(s.Building.Value);
                w.Int32(s.Fired.Length);
                foreach (bool f in s.Fired) w.Bool(f);
                w.Int32(s.Target);
            }
            w.Int32(p.Regenerations.Count);
            foreach (var (id, start) in p.Regenerations)
            {
                w.Int32(id);
                w.Int32(start);
            }
            var r = p.Research;
            w.Bool(r.Running);
            if (r.Running)
            {
                w.Int32(r.StartTick);
                w.Int64(r.Building.Value);
                w.Int32(r.Definition?.OriginalId ?? -1);
            }
            w.Int32(r.Researched.Count);
            foreach (int id in r.Researched.Keys) w.Int32(id);
            w.Int32(r.PlayerIndex);
            w.Bool(p.DependenciesFlag0D);
            w.Int32(p.Dependencies.Count);
            foreach (var (id, flag) in p.Dependencies)
            {
                w.Int32(id);
                w.Bool(flag);
            }
            w.Int32(p.FreeTickets);
        }
        w.Bool(Paused);
        w.Int32(PauseStartTick);
        w.Bool(CinematicActive);
        foreach (var p in players)
        {
            p.Modifiers.WriteState(w);
            w.Int32(p.Locks.Count);
            foreach (var (id, locked) in p.Locks)
            {
                w.Int32(id);
                w.Bool(locked);
            }
            w.Int32(p.AddedOffers.Count);
            foreach (int id in p.AddedOffers.Keys) w.Int32(id);
        }
    }
}
