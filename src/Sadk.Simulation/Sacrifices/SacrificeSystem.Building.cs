using Sadk.Engine;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <remarks>
/// <para>
/// The sacrifice part of a building (ai::village::VillageSacrifice, quests-sacrifices-stats.md §3.2.2..§3.2.4, §3.2.8), read
/// in Ghidra 2026-10-16: Update S 00561940, CheckCanOrder S 00561240, Order S 00561410, CheckCanStart S 00560f20, Start S
/// 005615e0, OnExpired S 00561870, AbortActive S 00560d70, CancelOrder S 00560e80, GetAbortOrCancelBlockReason S 00560ed0,
/// dtor S 00560cf0; the building's part of Building::Update S 0055e2f0 and Building::dtor S 0055ce70.
/// </para>
/// </remarks>
public sealed partial class SacrificeSystem
{
    /// <summary>
    /// The automatic class (S 00532960, tested inline by <c>VillageSacrifice::Update</c>): <c>constructionTime &lt; 1</c> and not a
    /// headquarters type (<c>depot</c>, <c>casern</c> and <c>territoryBuilding</c> all set). Such a building starts an ordered
    /// sacrifice by itself and cannot cancel an order (in the data: <c>sacrificeOlympicFlame</c>).
    /// </summary>
    public static bool IsAutomaticClass(BuildingDef d) => d.Construction.ConstructionTime < 1 && !VillageSystem.IsHeadquartersType(d);

    /// <summary>
    /// Whether the building's type is a sacrifice building (working mode 9, <c>BuildingWorkingMode_Sacrifice</c>; the work
    /// behaviour's <see cref="Work.IWorkBehaviour.IsSacrifice"/>).
    /// </summary>
    public bool IsSacrificeBuilding(Building b) => Village is { } village && village.WorkOf(b).IsSacrifice;

    /// <summary>
    /// <c>VillageSacrifice::Update</c> S 00561940, called by the village for every finished building of working mode 9 after its
    /// stock keeping and before its hit points (<c>Building::Update</c> S 0055e2f0): a spent building whose output stock holds
    /// no good at all becomes ready (definition −1); an ordered building of the automatic class starts when
    /// <see cref="CheckCanStart"/> is 0, with the target stored (−1 unless a command set it). [deviation: crash] S 00561940: a
    /// definition aimed at an enemy with a target that is not a player index is not started; the original reads its player
    /// table out of bounds there (§3.2.4).
    /// </summary>
    public void UpdateBuilding(Building b)
    {
        var s = b.Sacrifice;
        if (s.State == VillageSacrifice.Spent)
        {
            if (b.OutputStock.EntryCount == 0)
            {
                s.State = VillageSacrifice.Ready;
                s.SacrificeDefId = -1;
            }
        }
        else if (s.State == VillageSacrifice.Ordered && IsAutomaticClass(b.Definition) && CheckCanStart(b) == 0)
        {
            if (Definition(s.SacrificeDefId) is { } e && DefOf(e).Target == SacrificeTarget.Enemies
                && (!PlayerTable.IsSlot(s.TargetPlayer) || TargetRule is not null && !MayTarget(b.Owner, e, s.TargetPlayer))) return;
            StartOrdered(b);
        }
    }

    /// <summary>
    /// <c>VillageSacrifice::CheckCanOrder(defId)</c> S 00561240: the rule <c>sacrifice.order</c> (<see cref="OrderRule"/>; the
    /// base game's <see cref="CoreGameSacrificeOrder"/> gives the original's codes, §3.2.3) over the facts the original reads: 1
    /// not ready; 5 the owner's research runs at this building; 4 the definition needs research not done; 7 it is cooling down;
    /// 2 it targets an enemy and the owner has none; 6 it is locked for the owner; 0 can be ordered. The offer is not tested. A
    /// definition the registry lacks, or an owner that is no player slot, gives −1 (1 when the building is not ready, as the
    /// original tests the state first); the rule is not asked then.
    /// </summary>
    public int CheckCanOrder(Building b, int defId)
    {
        var s = b.Sacrifice;
        bool ready = s.State == VillageSacrifice.Ready;
        if (Definition(defId) is not { } entry || !PlayerTable.IsSlot(b.Owner)) return ready ? -1 : 1;
        var owner = players[b.Owner];
        return OrderRule.CanOrder(new SacrificeOrderQuery(b.Id, b.Owner, entry, DefOf(entry))
        {
            Ready = ready,
            ResearchHere = owner.Research.IsAtBuilding(b.Id),
            Researched = owner.Research.Researched.ContainsKey(defId),
            CoolingDown = owner.Regenerations.ContainsKey(defId),
            HasEnemy = HasTarget(b.Owner, entry, DefOf(entry)),
            Locked = owner.IsLocked(defId),
        });
    }

    /// <summary>
    /// <c>VillageSacrifice::Order(defId, useFreeTicket)</c> S 00561410; every caller tests <see cref="CheckCanOrder"/> first and
    /// passes no free ticket. Without a free ticket every cost entry goes into the building's request list (carriers deliver into
    /// the input stock) and, for a definition aimed at enemies, <c>!Player orders sacrifice</c> (the owner's name) and
    /// <c>!Sacrifice ordered</c> (the definition's name) go to every active player but the owner (type 4, no position); with one
    /// (unreachable) a ticket is used and nothing is requested. Then state 3 with the definition, and the "ordered" callback.
    /// </summary>
    public void Order(Building b, int defId, bool useFreeTicket = false)
    {
        var s = b.Sacrifice;
        var entry = Definition(defId) ?? throw new ArgumentException($"no sacrifice definition {defId}", nameof(defId));
        var def = DefOf(entry);
        if (!useFreeTicket)
        {
            s.FreeTicket = false;
            b.Requests.AddRequests(def.Costs);
            if (def.Target == SacrificeTarget.Enemies)
            {
                SendToAllExcept(b.Owner, "!Player orders sacrifice", OwnerName(b.Owner));
                SendToAllExcept(b.Owner, "!Sacrifice ordered", def.Name);
            }
        }
        else
        {
            s.FreeTicket = true;
            players[b.Owner].FreeTickets--;
        }
        s.State = VillageSacrifice.Ordered;
        s.SacrificeDefId = defId;
        World.Emit(new SacrificeState(b.Id, SacrificeStateKind.Ordered) { Definition = entry, Owner = b.Owner });
    }

    /// <summary>
    /// <c>VillageSacrifice::CheckCanStart</c> S 00560f20: 1 nothing ordered, before anything else; then the rule
    /// <c>sacrifice.start</c> (<see cref="StartRule"/>; the base game's <see cref="CoreGameSacrificeStart"/> gives the original's
    /// codes, §3.2.4) over the facts the original reads: 2 a sacrifice runs here; 4 spent; 3 the input stock lacks a cost entry
    /// (unless a free ticket was used); 6 cooling down; 5 the owner already runs one of this definition; 7 it targets an enemy
    /// and the owner has none; 8 locked for the owner; 0 can start. The state need not be 3. A definition the registry lacks, or
    /// an owner that is no player slot, gives 2 or 4 as the original's first tests do, else −1; the rule is not asked then.
    /// </summary>
    public int CheckCanStart(Building b)
    {
        var s = b.Sacrifice;
        if (s.SacrificeDefId == -1) return 1;
        bool running = s.Active.IsValid, spent = s.State == VillageSacrifice.Spent;
        if (Definition(s.SacrificeDefId) is not { } entry || !PlayerTable.IsSlot(b.Owner)) return running ? 2 : spent ? 4 : -1;
        var def = DefOf(entry);
        var owner = players[b.Owner];
        return StartRule.CanStart(new SacrificeStartQuery(b.Id, b.Owner, entry, def)
        {
            Running = running,
            Spent = spent,
            Paid = s.FreeTicket || b.InputStock.HasAll(def.Costs),
            CoolingDown = owner.Regenerations.ContainsKey(s.SacrificeDefId),
            RunsOne = owner.HasSacrificeOf(s.SacrificeDefId),
            HasEnemy = HasTarget(b.Owner, entry, def),
            Locked = owner.IsLocked(s.SacrificeDefId),
        });
    }

    /// <summary>
    /// The start parameter of command 0x20026 and <c>logic.vi_startSacrifice</c> (component +0x0c), set before
    /// <see cref="StartOrdered"/>.
    /// </summary>
    public void SetTarget(Building b, int target) => b.Sacrifice.TargetPlayer = target;

    /// <summary>
    /// <c>ai::village::VillageSacrifice::Start</c> S 005615e0 (its callers test <see cref="CheckCanStart"/>), in this order: the
    /// "order ended" callback; the messages (type 4, no position): aimed at enemies, <c>!Player started a sacrifice against
    /// you!</c> (the owner's name) and <c>!A Sacrifice is targeted at you!</c> (the definition's name) to the target; aimed at the
    /// owner, the target becomes the owner and, only for a definition with a peace-time effect (type 10,
    /// <c>HasEffectType</c> S 00556540), the same two to every active player but the owner; then the sacrifice is started
    /// (<see cref="StartSacrifice"/>), the target reset to −1, the input stock cleared (the cost is consumed here, all at once)
    /// and the state 1.
    /// </summary>
    public void StartOrdered(Building b)
    {
        var s = b.Sacrifice;
        var entry = Definition(s.SacrificeDefId)!;
        var def = DefOf(entry);
        World.Emit(new SacrificeState(b.Id, SacrificeStateKind.OrderEnded) { Definition = entry, Owner = b.Owner });
        if (def.Target == SacrificeTarget.Enemies)
        {
            Send(s.TargetPlayer, "!Player started a sacrifice against you!", OwnerName(b.Owner));
            Send(s.TargetPlayer, "!A Sacrifice is targeted at you!", def.Name);
        }
        else if (def.Target == SacrificeTarget.Owner)
        {
            s.TargetPlayer = b.Owner;
            if (def.Effects.Any(e => e.Type == SacrificeEffectType.PeaceTime))
            {
                SendToAllExcept(s.TargetPlayer, "!Player started a sacrifice against you!", OwnerName(b.Owner));
                SendToAllExcept(s.TargetPlayer, "!A Sacrifice is targeted at you!", def.Name);
            }
        }
        StartSacrifice(b, entry, s.TargetPlayer);
        s.TargetPlayer = -1;
        b.InputStock.Clear();
        s.State = VillageSacrifice.Running;
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>VillageSacrifice::OnExpired(sacrifice)</c> S 00561870, from the removal's unlink: the reference cleared, state 0, and
    /// <c>!Sacrifice expired!</c> (type 4, the definition's name, at the building) to the owner when the sacrifice has expired or
    /// the building is marked outside its territory (set by its destruction too), and the definition is abortable.
    /// [decision: closed — the building's side of RemoveSacrifice's unlink, which is open]
    /// </summary>
    void OnExpired(Building b, RunningSacrifice sacrifice)
    {
        var s = b.Sacrifice;
        s.Active = EntityId.None;
        s.State = VillageSacrifice.Spent;
        if ((sacrifice.IsExpired(World.Tick) || b.MarkedOutsideTerritory) && sacrifice.Def.Abortable)
            World.Emit(new MessagePosted(b.Owner, "!Sacrifice expired!", MessageType, b.Cell) { Args = new[] { sacrifice.Def.Name } });
    }

    /// <summary>
    /// <c>VillageSacrifice::GetAbortOrCancelBlockReason</c> S 00560ed0: the rule <c>sacrifice.abort</c> (<see cref="AbortRule"/>;
    /// the base game's <see cref="CoreGameSacrificeAbort"/> gives the original's codes, §3.2.8): running, 0 when the definition
    /// is abortable, else 3; otherwise 1 nothing ordered, 2 spent, 3 a building of the automatic class, else 0.
    /// </summary>
    public int AbortOrCancelBlockReason(Building b)
    {
        var s = b.Sacrifice;
        bool running = s.State == VillageSacrifice.Running;
        return AbortRule.CanAbortOrCancel(new SacrificeAbortQuery(b.Id, b.Owner, b.Definition, Definition(s.SacrificeDefId))
        {
            Running = running,
            Ordered = s.SacrificeDefId != -1,
            Abortable = running && ActiveOf(b) is { } active && active.Def.Abortable,
            Spent = s.State == VillageSacrifice.Spent,
            Automatic = IsAutomaticClass(b.Definition),
        });
    }

    /// <summary>
    /// Command 0x20025 (executor S 00782660, <c>CanAbortOrCancel</c> S 00561050 tested first): a running sacrifice is aborted
    /// (<see cref="AbortActive"/>), an order cancelled (<see cref="CancelOrder"/>).
    /// </summary>
    public void AbortOrCancel(Building b)
    {
        if (b.Sacrifice.State == VillageSacrifice.Running) AbortActive(b);
        else CancelOrder(b);
    }

    /// <summary>
    /// <c>ai::village::VillageSacrifice::AbortActive</c> S 00560d70: the running sacrifice removed (<see cref="RemoveSacrifice"/>:
    /// the cool-down starts, nothing is refunded), then no definition and state 2: the building is ready at once.
    /// </summary>
    public void AbortActive(Building b)
    {
        var s = b.Sacrifice;
        if (ActiveOf(b) is { } running) RemoveSacrifice(running);
        s.SacrificeDefId = -1;
        s.State = VillageSacrifice.Ready;
    }

    /// <summary>
    /// <c>ai::village::VillageSacrifice::CancelOrder</c> S 00560e80: the request list cleared, the whole input stock moved into the
    /// output stock (the worker carries it out), state 0, the "order ended" callback. No cool-down; the definition stays until the
    /// output stock is empty.
    /// </summary>
    public void CancelOrder(Building b)
    {
        var s = b.Sacrifice;
        b.Requests.ClearAll();
        b.InputStock.MoveAllTo(b.OutputStock);
        s.State = VillageSacrifice.Spent;
        World.Emit(new SacrificeState(b.Id, SacrificeStateKind.OrderEnded) { Definition = Definition(s.SacrificeDefId), Owner = b.Owner });
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// The sacrifice part of <c>Building::dtor</c> S 0055ce70, called by the village when it destroys a building's components:
    /// a research reference that is set unlinks that research (<c>Building_UnlinkSacrificeResearch</c> S 0053be30: the building's
    /// reference and the research's building cleared, <c>running</c> false; no callback, nothing recorded), then
    /// <c>VillageSacrifice::dtor</c> S 00560cf0 removes a sacrifice still running here (the building is already marked, so an
    /// abortable definition sends <c>!Sacrifice expired!</c>; the cool-down starts).
    /// </summary>
    public void OnBuildingDestroyed(Building b)
    {
        if (b.Sacrifice.ResearchRef != -1)
        {
            if (PlayerTable.IsSlot(b.Sacrifice.ResearchRef)) UnlinkResearch(b, players[b.Sacrifice.ResearchRef].Research);
            b.Sacrifice.ResearchRef = -1;
        }
        if (b.Sacrifice.Active.IsValid && FindRunning(b.Sacrifice.Active) is { } running) RemoveSacrifice(running);
    }

    /// <summary>
    /// <c>VillageSacrifice::GetCostProgress</c> S 005613a0: the input stock's total units over the summed amounts of the
    /// definition's costs, float32; 0 without an ordered definition.
    /// </summary>
    public float CostProgress(Building b)
    {
        if (Definition(b.Sacrifice.SacrificeDefId) is not { } entry) return 0f;
        int total = Logic.GoodLists.TotalUnits(DefOf(entry).Costs);
        return (float)b.InputStock.TotalUnits / (float)total;
    }

    /// <summary>
    /// The running sacrifice of a building (<c>VillageSacrifice +0x18</c> resolved), or null.
    /// </summary>
    public RunningSacrifice? ActiveOf(Building b) => b.Sacrifice.Active.IsValid ? FindRunning(b.Sacrifice.Active) : null;

    /// <summary>
    /// A running sacrifice by id (<c>FindSacrificeById</c> S 00661f50 over the eight records).
    /// </summary>
    [ModApi]
    public RunningSacrifice? FindRunning(EntityId id)
    {
        foreach (var p in players)
            foreach (var s in p.Sacrifices)
                if (s.Id == id) return s;
        return null;
    }

    /// <summary>
    /// The message type of every sacrifice message (category 4).
    /// </summary>
    static int MessageType => 4;

    string OwnerName(int player) => PlayerTable.IsSlot(player) ? Players[player].Name : "";

    /// <summary>
    /// <c>PlayerMessages_SendToPlayer(4, player, key, arg, (−1, −1))</c> S 005c00e0.
    /// [decision: closed — the messages of Order and StartOrdered; a mod posts its own MessagePosted]
    /// </summary>
    void Send(int player, string key, string arg) =>
        World.Emit(new MessagePosted(player, key, MessageType, MapPos.None) { Args = new[] { arg } });

    /// <summary>
    /// <c>PlayerMessages_SendToAllExcept(4, except, key, arg, (−1, −1))</c> S 005c0120: every active player but one.
    /// [decision: closed — the messages of Order and StartOrdered; a mod posts its own MessagePosted]
    /// </summary>
    void SendToAllExcept(int except, string key, string arg)
    {
        var table = Players;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (i != except && table[i].Active) Send(i, key, arg);
    }

    internal Building? BuildingOf(EntityId id) => id.IsValid ? Village?.ById(id) : null;
}
