using Core.Game.AI.Save;
using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// <c>NAI::Trigger</c> (ai-player.md §2.3, §7): an armed flag with its start time (game time) and a value.
/// <c>Start</c> S 005a7960: active, start time = now, value 1.0.
/// </summary>
public sealed class AiTrigger
{
    public bool Active { get; internal set; }
    public float StartTime { get; internal set; }
    public float Value { get; internal set; }

    public void Start(float now)
    {
        Active = true;
        StartTime = now;
        Value = 1.0f;
    }

    public void Stop() => Active = false;
}

/// <summary>
/// One mark of <c>CellFull</c> (<c>CellFullElement</c>, ctor S 005a61c0): its trigger and the linear back-off count.
/// </summary>
public sealed class CellFullMark
{
    public AiTrigger Trigger { get; } = new();
    public uint ExpireCount { get; internal set; }
}

/// <summary>
/// <c>NAI::Cell</c> (0x160; ai-player.md §2.3): one 16 x 16 block of the player's territory with its building lists, needs,
/// productions, harbours and triggers. <c>Cell::Init</c> S 005949e0 draws its Unique and arms the no-depot trigger.
/// </summary>
public sealed partial class AiCell
{
    internal AiCell(AiPlayer player) => Player = player;

    public AiPlayer Player { get; }

    public EntityId Id { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x24 / +0x28: the position in AI-cell units.
    /// </summary>
    public GridPos Pos { get; internal set; }

    /// <summary>
    /// +0x2c / +0x30: the representative map position (§2.3), (−1, −1) until a building or harbour is filed.
    /// </summary>
    public MapPos Centre { get; internal set; } = MapPos.None;

    /// <summary>
    /// +0x10c: the continent of the centre, filled once while −1.
    /// </summary>
    public int ContinentId { get; internal set; } = -1;

    public List<AiBuilding> Depots { get; } = new();
    public List<AiBuilding> Default { get; } = new();
    public List<AiBuilding> Military { get; } = new();
    public List<AiBuilding> Consumers { get; } = new();
    public List<AiBuilding> Kind7 { get; } = new();
    public List<AiBuilding> Caserns { get; } = new();
    public List<AiBuilding> Kind9 { get; } = new();
    public List<AiProduction> Productions { get; } = new();
    public List<AiNeed> Needs { get; } = new();
    public List<AiHarbor> Harbors { get; } = new();

    /// <summary>
    /// +0xac: "this cell wants a military building" (§3.2).
    /// </summary>
    public AiTrigger ThreatTrigger { get; } = new();

    /// <summary>
    /// +0xbc: armed while the cell has no depot.
    /// </summary>
    public AiTrigger NoDepotTrigger { get; } = new();

    /// <summary>
    /// +0xe4 with +0xf4: never armed by code (§2.3).
    /// </summary>
    public AiTrigger DemolishTrigger { get; } = new();

    public int DemolishType { get; internal set; }

    /// <summary>
    /// +0xcc <c>CellFull</c>: good id → mark, in ascending signed good id (the original's map; a sorted list here, which the
    /// checksum walks by index without allocating).
    /// </summary>
    public SortedList<int, CellFullMark> Full { get; } = new();

    public bool Initialized { get; internal set; }

    /// <summary>
    /// <c>Cell::Init</c> S 005949e0.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Init(GridPos pos, float now, EntityId id)
    {
        Pos = pos;
        NoDepotTrigger.Start(now);
        Id = id;
        Initialized = true;
    }

    /// <summary>
    /// <c>Cell::IsEmpty</c>: no building and no harbour.
    /// </summary>
    public bool IsEmpty => Depots.Count == 0 && Default.Count == 0 && Military.Count == 0 && Consumers.Count == 0 && Kind7.Count == 0
                           && Caserns.Count == 0 && Kind9.Count == 0 && Harbors.Count == 0;

    /// <summary>
    /// Every building of the cell, list by list in the order of the stored lists.
    /// </summary>
    public IEnumerable<AiBuilding> AllBuildings => Depots.Concat(Default).Concat(Military).Concat(Consumers).Concat(Kind7).Concat(Caserns).Concat(Kind9);

    /// <summary>
    /// <c>Cell::UpdateCenterIfCloser</c> S 00595610: a position strictly nearer to the geometric centre
    /// <c>(x·16 + 8, y·16 + 8)</c> replaces the centre; then <c>EnsureContinentId</c>.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void UpdateCentreIfCloser(MapPos pos)
    {
        var mid = new MapPos(Pos.X * 16 + 8, Pos.Y * 16 + 8);
        if (HexGrid.Distance(pos, mid) < HexGrid.Distance(Centre, mid))
        {
            Centre = pos;
            EnsureContinentId();
        }
    }

    /// <summary>
    /// <c>Cell::EnsureContinentId</c> S 00595150: the continent of the centre, read once while unknown.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void EnsureContinentId()
    {
        if (ContinentId != -1) return;
        var map = Player.Map;
        if (map.InMap(Centre)) ContinentId = map.ContinentAt(Centre);
    }

    /// <summary>
    /// <c>NAI_AddBuildingToCell</c> S 005978a0: the building's cell set and its productions filed (<c>AttachToCell</c>
    /// S 00596e40), then the building filed into exactly one list by priority: military, depot, casern, consumer, working mode
    /// 7, working mode 9, default. Every list but the depots' and the caserns' recomputes the threat trigger; the depot list
    /// disarms the no-depot trigger; all refine the centre.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void AddBuilding(AiBuilding b)
    {
        b.Cell = this;
        foreach (var p in b.Productions)
        {
            p.Cell = this;
            AddProduction(p);
        }
        var pos = b.Village?.Cell ?? MapPos.None;
        if (b.IsMilitary) { Military.Add(b); UpdateThreatTrigger(); }
        else if (b.IsDepot) { Depots.Add(b); NoDepotTrigger.Stop(); }
        else if (b.IsCasern) Caserns.Add(b);
        else if (b.IsConsumer) { Consumers.Add(b); UpdateThreatTrigger(); }
        else if (b.Village?.Definition.Production.WorkingMode == Sadk.Engine.Content.BuildingWorkingMode.Hunting) { Kind7.Add(b); UpdateThreatTrigger(); }
        else if (b.IsKind9) { Kind9.Add(b); UpdateThreatTrigger(); }
        else { Default.Add(b); UpdateThreatTrigger(); }
        UpdateCentreIfCloser(pos);
    }

    /// <summary>
    /// <c>NAI_Cell_UnassignBuilding</c>: the building out of its list; the last depot leaving arms the no-depot trigger; the
    /// threat trigger recomputed for the lists that recompute it on adding.
    /// </summary>
    internal void RemoveBuilding(AiBuilding b, float now)
    {
        if (Depots.Remove(b))
        {
            if (Depots.Count == 0) NoDepotTrigger.Start(now);
        }
        else if (Caserns.Remove(b)) { }
        else if (Military.Remove(b) || Consumers.Remove(b) || Kind7.Remove(b) || Kind9.Remove(b) || Default.Remove(b)) UpdateThreatTrigger();
        b.Cell = null;
    }

    /// <summary>
    /// <c>Cell::AddProduction</c> S 00595850: an unserved need of the good in the cell is linked to it, then it is filed.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void AddProduction(AiProduction p)
    {
        if (FindUnassignedNeedOfType(p.GoodId) is { } need) AiPlayer.LinkNeedProduction(need, p);
        Productions.Add(p);
    }

    /// <summary>
    /// <c>Cell::AddNeed</c> S 00595880: a free production of the good in the cell is linked to it, then it is filed.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void AddNeed(AiNeed n)
    {
        if (FindFreeProductionOfType(n.GoodId, false) is { } p) AiPlayer.LinkNeedProduction(n, p);
        Needs.Add(n);
    }

    internal void RemoveNeed(AiNeed n)
    {
        Needs.Remove(n);
        if (n.Production is { } p)
        {
            p.ServedNeed = null;
            n.Production = null;
        }
    }

    internal void RemoveProduction(AiProduction p)
    {
        Productions.Remove(p);
        if (p.ServedNeed is { } n)
        {
            n.Production = null;
            p.ServedNeed = null;
        }
    }

    /// <summary>
    /// <c>Cell::FindUnassignedNeedOfType</c> S 005952c0: the first need of the good without a production.
    /// </summary>
    public AiNeed? FindUnassignedNeedOfType(int good) => Needs.FirstOrDefault(n => n.GoodId == good && n.Production is null);

    /// <summary>
    /// <c>Cell::FindFreeProductionOfType</c> S 00595450: the first production of the good (a group good: of one of its
    /// members, tried in member order) that serves no need, or, with <c>alsoUnboundNeed</c>, whose need has no building.
    /// </summary>
    public AiProduction? FindFreeProductionOfType(int good, bool alsoUnboundNeed)
    {
        if (Player.IsGroup(good))
        {
            foreach (int member in Player.GroupMembers(good))
                if (member != -1 && FindFreeProductionOfType(member, alsoUnboundNeed) is { } m) return m;
            return null;
        }
        foreach (var p in Productions)
        {
            if (!(p.ServedNeed is null || (alsoUnboundNeed && p.ServedNeed.Building is null))) continue;
            if (Player.IsGroup(p.GoodId) ? Player.GroupMembers(p.GoodId).Contains(good) : p.GoodId == good) return p;
        }
        return null;
    }

    /// <summary>
    /// <c>Cell::HasFreeProductionOfType</c> S 00595750.
    /// </summary>
    public bool HasFreeProductionOfType(int good) => FindFreeProductionOfType(good, false) is not null;

    /// <summary>
    /// <c>Cell::CountObjectsOfType</c> S 005951c0: the productions of the good in the cell; a group good sums its members.
    /// </summary>
    public int CountObjectsOfType(int good)
    {
        int n = 0;
        if (!Player.IsGroup(good))
        {
            foreach (var p in Productions)
                if (p.GoodId == good) n++;
            return n;
        }
        foreach (int member in Player.GroupMembers(good)) n += CountObjectsOfType(member);
        return n;
    }

    /// <summary>
    /// The needs of a good filed in the cell.
    /// </summary>
    public int CountNeedsOfType(int good)
    {
        int count = 0;
        for (int i = 0; i < Needs.Count; i++)
            if (Needs[i].GoodId == good) count++;
        return count;
    }

    /// <summary>
    /// <c>Cell::CanAcceptNeed</c> S 00594a20: not marked full for the good, and at most <paramref name="needLimit"/> needs (19,
    /// the profile's <see cref="Sadk.Engine.Content.AiLimitsSection.CellNeeds"/>) unless the need has <c>enableFields</c>.
    /// </summary>
    public bool CanAcceptNeed(AiNeed n, int needLimit) => (Needs.Count <= needLimit || n.EnableFields) && !IsFull(n.GoodId);

    /// <summary>
    /// <c>CellFull::IsFull</c>: the good's mark is armed.
    /// </summary>
    public bool IsFull(int good) => Full.TryGetValue(good, out var m) && m.Trigger.Active;

    /// <summary>
    /// <c>CellFull::MarkFull</c> S 005a6fe0: the mark armed (made when missing; nothing while it is armed).
    /// </summary>
    public void MarkFull(int good, float now)
    {
        if (!Full.TryGetValue(good, out var m)) Full[good] = m = new CellFullMark();
        if (!m.Trigger.Active) m.Trigger.Start(now);
    }

    /// <summary>
    /// <c>CellFull</c> expiry S 005a6430 (every 37 ticks): a mark is cleared once the game time exceeds its start time
    /// + <c>expireCount · 600</c> s (<paramref name="seconds"/>, the profile's
    /// <see cref="Sadk.Engine.Content.AiLimitsSection.FullMarkSeconds"/>), and its count then raised.
    /// </summary>
    public void ExpireFullMarks(float now, float seconds)
    {
        for (int i = 0; i < Full.Count; i++)
        {
            var m = Full.GetValueAtIndex(i);
            if (m.Trigger.Active && now > m.Trigger.StartTime + m.ExpireCount * seconds)
            {
                m.Trigger.Stop();
                m.ExpireCount++;
            }
        }
    }

    /// <summary>
    /// <c>Cell::Store</c> S 00594d80: the tag <c>Ai Cell</c> v2; initialized; the Unique; the AI-cell position; the centre; the
    /// depots, default and military lists (<c>Ai ReferncesBuilding</c>); the productions; the needs; the threat and no-depot
    /// triggers; <c>CellFull</c> (S 005a6300: the tag <c>AI CellFull</c> v0, initialized, the count, per mark the good id and
    /// the element, S 005a6140: the tag <c>AI CellFullElement</c> v0, the trigger, the expire count); the demolish trigger and
    /// type; the consumers; the harbours; the continent id; the working-mode-7, casern and working-mode-9 lists. The trigger at
    /// +0x110 is not written by the original.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai Cell", 2);
        w.Bool(Initialized);
        w.Unique(Id);
        AiSave.Grid(w, Pos);
        w.Cell(Centre);
        AiSave.Refs(w, AiSave.ReferencesBuilding, Depots, static b => b.Id);
        AiSave.Refs(w, AiSave.ReferencesBuilding, Default, static b => b.Id);
        AiSave.Refs(w, AiSave.ReferencesBuilding, Military, static b => b.Id);
        AiSave.Refs(w, AiSave.ReferencesProduction, Productions, static p => p.Id);
        AiSave.Refs(w, AiSave.ReferencesNeed, Needs, static n => n.Id);
        AiSave.Trigger(w, ThreatTrigger);
        AiSave.Trigger(w, NoDepotTrigger);
        w.Section("AI CellFull", 0);
        w.Bool(true);
        w.Count(Full.Count);
        for (int i = 0; i < Full.Count; i++)
        {
            var m = Full.GetValueAtIndex(i);
            w.Int32(Full.GetKeyAtIndex(i));
            w.Section("AI CellFullElement", 0);
            AiSave.Trigger(w, m.Trigger);
            w.UInt32(m.ExpireCount);
        }
        AiSave.Trigger(w, DemolishTrigger);
        w.Int32(DemolishType);
        AiSave.Refs(w, AiSave.ReferencesBuilding, Consumers, static b => b.Id);
        AiSave.Refs(w, AiSave.ReferencesHarbor, Harbors, static h => h.Id);
        w.Int32(ContinentId);
        AiSave.Refs(w, AiSave.ReferencesBuilding, Kind7, static b => b.Id);
        AiSave.Refs(w, AiSave.ReferencesBuilding, Caserns, static b => b.Id);
        AiSave.Refs(w, AiSave.ReferencesBuilding, Kind9, static b => b.Id);
    }

    /// <summary>
    /// <c>Cell::Load</c> S 00596130 with the version gates of ai-player.md §7: before version 2 the consumers are one reference
    /// (kept when it names a record, high word not negative), version 0 holds one reference for the working-mode-7 list, the
    /// working-mode-9 list only from version 2. The references are resolved by <c>Cell::PostLoad</c> S 005947c0 (here the
    /// relink, <see cref="AiLoad"/>).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r, AiLoad ctx)
    {
        int v = r.Section("Ai Cell", 0, 1, 2);
        Initialized = r.Bool();
        Id = r.Unique();
        Pos = AiSave.Grid(r);
        Centre = r.Cell();
        var depots = AiSave.Refs(r, AiSave.ReferencesBuilding);
        var defaults = AiSave.Refs(r, AiSave.ReferencesBuilding);
        var military = AiSave.Refs(r, AiSave.ReferencesBuilding);
        var productions = AiSave.Refs(r, AiSave.ReferencesProduction);
        var needs = AiSave.Refs(r, AiSave.ReferencesNeed);
        AiSave.Trigger(r, ThreatTrigger);
        AiSave.Trigger(r, NoDepotTrigger);
        r.Section("AI CellFull", 0);
        r.Bool();
        Full.Clear();
        int marks = r.Count(4);
        for (int i = 0; i < marks; i++)
        {
            int good = r.Int32();
            var m = new CellFullMark();
            r.Section("AI CellFullElement", 0);
            AiSave.Trigger(r, m.Trigger);
            m.ExpireCount = r.UInt32();
            Full[good] = m;
        }
        AiSave.Trigger(r, DemolishTrigger);
        DemolishType = r.Int32();
        List<EntityId> consumers;
        if (v < 2)
        {
            var one = r.Unique();
            consumers = one.Value >= 0 ? new List<EntityId> { one } : new List<EntityId>();
        }
        else consumers = AiSave.Refs(r, AiSave.ReferencesBuilding);
        var harbors = AiSave.Refs(r, AiSave.ReferencesHarbor);
        ContinentId = r.Int32();
        List<EntityId> kind7;
        if (v == 0)
        {
            var one = r.Unique();
            kind7 = one.Value >= 0 ? new List<EntityId> { one } : new List<EntityId>();
        }
        else kind7 = AiSave.Refs(r, AiSave.ReferencesBuilding);
        var caserns = AiSave.Refs(r, AiSave.ReferencesBuilding);
        var kind9 = v > 1 ? AiSave.Refs(r, AiSave.ReferencesBuilding) : new List<EntityId>();
        ctx.Link(() =>
        {
            void Fill(List<AiBuilding> list, List<EntityId> ids)
            {
                list.Clear();
                foreach (var id in ids)
                    if (Player.Buildings.TryGetValue(id, out var b)) list.Add(b);
                    else ctx.Missing("the building of a cell", id);
            }
            Fill(Depots, depots);
            Fill(Default, defaults);
            Fill(Military, military);
            Fill(Consumers, consumers);
            Fill(Kind7, kind7);
            Fill(Caserns, caserns);
            Fill(Kind9, kind9);
            Productions.Clear();
            foreach (var id in productions)
                if (Player.Productions.TryGetValue(id, out var p)) Productions.Add(p);
                else ctx.Missing("the production of a cell", id);
            Needs.Clear();
            foreach (var id in needs)
                if (Player.FindNeed(id) is { } n) Needs.Add(n);
                else ctx.Missing("the need of a cell", id);
            Harbors.Clear();
            foreach (var id in harbors)
                if (Player.Harbors.TryGetValue(id, out var h)) Harbors.Add(h);
                else ctx.Missing("the harbour of a cell", id);
        });
    }

    public override string ToString() => $"ai cell {Id.Value} {Pos}";
}
