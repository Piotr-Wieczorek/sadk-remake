using Core.Game.AI.Construction;
using Core.Game.AI.Expansion;
using Core.Game.AI.Save;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The computer player's serialisation (ai-player.md §7), the save record and its checksum part in one place:
/// NAI::Player::Store S 00583180, Load S 00584320 and PostLoad S 00582e10, with the records of its building mirror (Ai
/// Building S 00596780 / S 005967f0 / S 00596860), needs (Ai Need S 005972a0 / S 00597350 / S 00596f70), productions
/// (Ai Production S 005976d0 / S 00597740) and harbours (Ai Harbor S 0058a630 / S 0058a6a0), and the military system
/// (Ai MilitarySystem S 00585280 / S 00585d60).
/// </para>
/// </remarks>
public sealed partial class AiPlayer
{
    /// <summary>
    /// A need of <c>needsA</c> or <c>needsB</c> by Unique.
    /// </summary>
    public AiNeed? FindNeed(EntityId id) => NeedsA.GetValueOrDefault(id) ?? NeedsB.GetValueOrDefault(id);

    /// <summary>
    /// <c>NAI::Player::Store</c> S 00583180: the tag <c>AI Player</c> v7; active; the profile id (−1 for none); and only when
    /// active: the start position; ConstructionSystem; NeedsArrangement; NeedsConstruction; ResourceMapAdds; LowResResourceMapAdds;
    /// the building map, <c>needsA</c>, <c>needsB</c> and the productions (each a u32 count and the records in ascending Unique,
    /// <c>NAI_StoreUniquePtrMap</c> S 00582600); TerritoryMap; CellSystem; ExpansionSystem; MilitarySystem; ResourceSystem;
    /// DestructionSystem; NeedCreation; LockSmith; FoodArrangement; GoodsArrangement; ProductionControl; ConqueredContinents; the
    /// nine switches; the harbour map (S 00582690); the forbidden harbour positions; the enemy exclusions (S 00582710: a u32
    /// count, an int each); <c>bEnabled</c>.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI Player", 7);
        w.Bool(Active);
        w.Int32(ProfileId);
        if (!Active) return;
        w.Cell(Start);
        Construction.Save(w);
        NeedsArrangement.Save(w);
        NeedsConstruction.Save(w);
        ResourceAdds.Save(w);
        LowResResourceAdds.Save(w);
        w.Count(Buildings.Count);
        for (int i = 0; i < Buildings.Count; i++) SaveBuilding(w, Buildings.GetValueAtIndex(i));
        SaveNeeds(w, NeedsA);
        SaveNeeds(w, NeedsB);
        w.Count(Productions.Count);
        for (int i = 0; i < Productions.Count; i++)
        {
            var p = Productions.GetValueAtIndex(i);
            w.Section("Ai Production", 0);
            w.Bool(p.Active);
            w.Unique(p.Id);
            w.Int32(p.GoodId);
            AiSave.Ref(w, p.Cell?.Id);
            AiSave.Ref(w, p.Building?.Id);
            AiSave.Ref(w, p.ServedNeed?.Id);
        }
        TerritoryMap.Save(w);
        Cells.Save(w);
        Expansion.Save(w);
        Military.Save(w);
        ResourceAi.Save(w);
        Destruction.Save(w);
        NeedCreation.Save(w);
        LockSmith.Save(w);
        FoodArrangement.Save(w);
        GoodsArrangement.Save(w);
        ProductionControl.Save(w);
        Conquered.Save(w);
        ReadOnlySpan<bool> switches = [ExpansionEnabled, CoinProductionEnabled, NeedsEnabled, SacrificesEnabled, CatapultsLocalEnabled, WaterStreets,
                                       ShipConstructionEnabled, ForestingEnabled, AttackAllowed];
        foreach (bool s in switches) w.Bool(s);
        w.Count(Harbors.Count);
        for (int i = 0; i < Harbors.Count; i++)
        {
            var h = Harbors.GetValueAtIndex(i);
            w.Section("Ai Harbor", 0);
            w.Bool(true);
            w.Unique(h.Id);
            w.Unique(h.Flag);
            AiSave.Ref(w, h.AiCell?.Id);
            w.Int32(h.ExitCount);
            w.Int32(h.ContinentId);
        }
        w.Cells(ForbiddenHarborPositions);
        w.Count(EnemyExclusions.Count);
        foreach (int e in EnemyExclusions) w.Int32(e);
        w.Bool(Enabled);
    }

    /// <summary>
    /// <c>NAI::Building::Store</c> S 00596780: the tag <c>Ai Building</c> v1; active; the Unique; the village building; the cell;
    /// the needs; the productions.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    static void SaveBuilding(SaveWriter w, AiBuilding b)
    {
        w.Section("Ai Building", 1);
        w.Bool(b.Active);
        w.Unique(b.Id);
        AiSave.Ref(w, b.Village?.Id);
        AiSave.Ref(w, b.Cell?.Id);
        AiSave.Refs(w, AiSave.ReferencesNeed, b.Needs, static n => n.Id);
        AiSave.Refs(w, AiSave.ReferencesProduction, b.Productions, static p => p.Id);
    }

    /// <summary>
    /// <c>NAI::Need::Store</c> S 005972a0 per need: the tag <c>Ai Need</c> v0; active; the Unique; the good; the cell, production
    /// and building references; the resource position; <c>placementPending</c>; the child and the parent need.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    static void SaveNeeds(SaveWriter w, SortedList<EntityId, AiNeed> needs)
    {
        w.Count(needs.Count);
        for (int i = 0; i < needs.Count; i++)
        {
            var n = needs.GetValueAtIndex(i);
            w.Section("Ai Need", 0);
            w.Bool(n.Active);
            w.Unique(n.Id);
            w.Int32(n.GoodId);
            AiSave.Ref(w, n.Cell?.Id);
            AiSave.Ref(w, n.Production?.Id);
            AiSave.Ref(w, n.Building?.Id);
            AiSave.Grid(w, n.ResourcePos);
            w.Bool(n.PlacementPending);
            AiSave.Ref(w, n.Child?.Id);
            AiSave.Ref(w, n.Parent?.Id);
        }
    }

    /// <summary>
    /// <c>NAI::Player::Load</c> S 00584320 on a fresh player (the original's <c>NAI::System::Load</c> makes every player anew):
    /// active and the profile (looked up by id; an id the registry lacks leaves none); when active the start position and its
    /// continent (<c>CacheStartCellData</c>), the modules in stream order, the switches by version (+0x94..+0x96 always,
    /// +0x97/+0x98 from 1, +0x99/+0x9a from 2, +0x9b from 4, +0x9c from 7), the harbours, the forbidden harbour positions (from 3),
    /// the enemy exclusions (from 5) and <c>bEnabled</c> (from 6, else 1). Then the post-load's six order owners (S 00582e10):
    /// NeedsConstruction, CellDepotCreation, CellClearing, MilitaryBuildingCreation (CatapultConstruction and Casern are the
    /// military half's). The references are resolved at the relink (<see cref="Relink"/>).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r, AiLoad ctx)
    {
        int v = r.Section("AI Player", 0, 1, 2, 3, 4, 5, 6, 7);
        Active = r.Bool();
        int profile = r.Int32();
        if (profile != -1)
        {
            Profile = Data.Profile(profile);
            ProfileId = Profile is null ? -1 : profile;
        }
        if (!Active) return;
        Start = r.Cell();
        StartContinentId = Map.InMap(Start) ? Map.ContinentAt(Start) : -1;
        Construction.Load(r, true);
        NeedsArrangement.Load(r);
        NeedsConstruction.Load(r);
        ResourceAdds = new ResourceMapAdds();
        LowResResourceAdds = new LowResResourceMapAdds();
        ResourceAdds.Load(r);
        LowResResourceAdds.Load(r);
        LoadBuildings(r, ctx);
        LoadNeeds(r, ctx, NeedsA);
        LoadNeeds(r, ctx, NeedsB);
        LoadProductions(r, ctx);
        TerritoryMap.Load(r);
        Cells.Load(r, ctx);
        Expansion.Load(r, true);
        Military.Load(r);
        ResourceAi.Load(r, ctx);
        Destruction.Load(r);
        NeedCreation.Load(r);
        LockSmith.Load(r);
        FoodArrangement.Load(r);
        GoodsArrangement.Load(r);
        ProductionControl.Load(r);
        Conquered.Load(r);
        ExpansionEnabled = r.Bool();
        CoinProductionEnabled = r.Bool();
        NeedsEnabled = r.Bool();
        SacrificesEnabled = CatapultsLocalEnabled = WaterStreets = ShipConstructionEnabled = ForestingEnabled = AttackAllowed = true;
        if (v > 0)
        {
            SacrificesEnabled = r.Bool();
            CatapultsLocalEnabled = r.Bool();
        }
        if (v > 1)
        {
            WaterStreets = r.Bool();
            ShipConstructionEnabled = r.Bool();
        }
        if (v > 3) ForestingEnabled = r.Bool();
        if (v > 6) AttackAllowed = r.Bool();
        LoadHarbors(r, ctx);
        ForbiddenHarborPositions.Clear();
        if (v > 2) ForbiddenHarborPositions.AddRange(r.Cells());
        EnemyExclusions.Clear();
        if (v > 4)
        {
            int n = r.Count(4);
            for (int i = 0; i < n; i++) EnemyExclusions.Add(r.Int32());
        }
        Enabled = v < 6 || r.Bool();
        Construction.RegisterOrderOwners();
    }

    /// <summary>[decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]</summary>
    void LoadBuildings(SaveReader r, AiLoad ctx)
    {
        Buildings.Clear();
        int n = r.Count(12);
        for (int i = 0; i < n; i++)
        {
            r.Section("Ai Building", 0, 1);
            bool active = r.Bool();
            var b = new AiBuilding { Id = r.Unique() };
            b.Active = active;
            var village = r.Unique();
            var cell = r.Unique();
            var needs = AiSave.Refs(r, AiSave.ReferencesNeed);
            var productions = AiSave.Refs(r, AiSave.ReferencesProduction);
            Buildings[b.Id] = b;
            ctx.Link(() =>
            {
                b.Village = Village.ById(village);
                if (b.Village is null) ctx.Missing("the village building of a computer player's building", village);
                b.Cell = cell.Value == -1 ? null : Cells.ById(cell);
                b.Needs.Clear();
                foreach (var id in needs)
                    if (FindNeed(id) is { } need) b.Needs.Add(need);
                    else ctx.Missing("a need of a computer player's building", id);
                b.Productions.Clear();
                foreach (var id in productions)
                    if (Productions.TryGetValue(id, out var p)) b.Productions.Add(p);
                    else ctx.Missing("a production of a computer player's building", id);
                // NAI::Building::PostLoad S 00596860: the type flags recomputed
                if (b.Village is { } v) UpdateTypeFlags(b, v.Definition);
            });
        }
    }

    /// <summary>[decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]</summary>
    void LoadNeeds(SaveReader r, AiLoad ctx, SortedList<EntityId, AiNeed> into)
    {
        into.Clear();
        int n = r.Count(12);
        for (int i = 0; i < n; i++)
        {
            r.Section("Ai Need", 0);
            bool active = r.Bool();
            var id = r.Unique();
            int good = r.Int32();
            var cell = r.Unique();
            var production = r.Unique();
            var building = r.Unique();
            var resource = AiSave.Grid(r);
            bool pending = r.Bool();
            var child = r.Unique();
            var parent = r.Unique();
            // Need::PostLoad S 00596f70 recomputes the two property bytes from the good
            var def = Data.Good(good);
            var need = new AiNeed { Id = id, GoodId = good, EnableDeposits = def?.EnableDeposits ?? false, EnableFields = def?.EnableFields ?? false };
            need.Active = active;
            need.ResourcePos = resource;
            need.PlacementPending = pending;
            into[id] = need;
            ctx.Link(() =>
            {
                need.Cell = cell.Value == -1 ? null : Cells.ById(cell);
                need.Production = production.Value == -1 ? null : Productions.GetValueOrDefault(production);
                need.Building = building.Value == -1 ? null : Buildings.GetValueOrDefault(building);
                need.Child = child.Value == -1 ? null : FindNeed(child);
                need.Parent = parent.Value == -1 ? null : FindNeed(parent);
            });
        }
    }

    void LoadProductions(SaveReader r, AiLoad ctx)
    {
        Productions.Clear();
        int n = r.Count(12);
        for (int i = 0; i < n; i++)
        {
            r.Section("Ai Production", 0);
            bool active = r.Bool();
            var id = r.Unique();
            int good = r.Int32();
            var cell = r.Unique();
            var building = r.Unique();
            var served = r.Unique();
            var p = new AiProduction { Id = id, GoodId = good };
            p.Active = active;
            Productions[id] = p;
            ctx.Link(() =>
            {
                p.Cell = cell.Value == -1 ? null : Cells.ById(cell);
                p.Building = building.Value == -1 ? null : Buildings.GetValueOrDefault(building);
                p.ServedNeed = served.Value == -1 ? null : FindNeed(served);
            });
        }
    }

    /// <summary>
    /// <c>Harbor::Load</c> S 0058a6a0 per harbour (valid, the Unique, the flag, the cell, the exits, the continent); the flag's
    /// cell is the harbour flag's (its post-load resolves the reference).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    void LoadHarbors(SaveReader r, AiLoad ctx)
    {
        Harbors.Clear();
        int n = r.Count(12);
        for (int i = 0; i < n; i++)
        {
            r.Section("Ai Harbor", 0);
            r.Bool();
            var id = r.Unique();
            var flag = r.Unique();
            var cell = r.Unique();
            int exits = r.Int32();
            int continent = r.Int32();
            var flagCell = World.TryGetSystem<StreetNetSystem>(out var net) && net.FlagById(flag) is { } f ? f.Cell : MapPos.None;
            var h = new AiHarbor { Id = id, Flag = flag, Cell = flagCell };
            h.ExitCount = exits;
            h.ContinentId = continent;
            Harbors[id] = h;
            ctx.Link(() => h.AiCell = cell.Value == -1 ? null : Cells.ById(cell));
        }
    }

    /// <summary>
    /// The post-load's reference resolution of the player (<c>NAI::Player::PostLoad</c> S 00582e10 over the building, need and
    /// production maps, the cells, the resource system and the harbours), run once every section is loaded; then the shared
    /// grids' widths for the two annotation grids.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void Relink(AiLoad ctx)
    {
        if (!Active) return;
        ctx.RunLinks();
        ResourceAdds.SetWidth(System.ResourceMap.Width);
        LowResResourceAdds.SetWidth(System.LowResResourceMap.Width);
    }
}
