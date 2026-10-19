using Sadk.Engine.Simulation;

namespace Core.Game.AI;

// The computer player's save record (ai-player.md §7): NAI::Player::Store S 00583180, Load S 00584320 and PostLoad S 00582e10,
// with the records of its building mirror (Ai Building S 00596780 / S 005967f0 / S 00596860), needs (Ai Need S 005972a0 /
// S 00597350 / S 00596f70), productions (Ai Production S 005976d0 / S 00597740) and harbours (Ai Harbor S 0058a630 / S 0058a6a0),
// and the military system (Ai MilitarySystem S 00585280 / S 00585d60).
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
        foreach (var b in Buildings.Values) SaveBuilding(w, b);
        SaveNeeds(w, NeedsA);
        SaveNeeds(w, NeedsB);
        w.Count(Productions.Count);
        foreach (var p in Productions.Values)
        {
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
        SaveMilitary(w);
        ResourceAi.Save(w);
        Destruction.Save(w);
        NeedCreation.Save(w);
        LockSmith.Save(w);
        FoodArrangement.Save(w);
        GoodsArrangement.Save(w);
        ProductionControl.Save(w);
        Conquered.Save(w);
        foreach (bool s in new[] { ExpansionEnabled, CoinProductionEnabled, NeedsEnabled, SacrificesEnabled, CatapultsLocalEnabled, WaterStreets,
                     ShipConstructionEnabled, ForestingEnabled, AttackAllowed })
            w.Bool(s);
        w.Count(Harbors.Count);
        foreach (var h in Harbors.Values)
        {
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
    /// </summary>
    static void SaveBuilding(SaveWriter w, AiBuilding b)
    {
        w.Section("Ai Building", 1);
        w.Bool(b.Active);
        w.Unique(b.Id);
        AiSave.Ref(w, b.Village?.Id);
        AiSave.Ref(w, b.Cell?.Id);
        AiSave.Refs(w, AiSave.ReferencesNeed, b.Needs.Select(n => n.Id));
        AiSave.Refs(w, AiSave.ReferencesProduction, b.Productions.Select(p => p.Id));
    }

    /// <summary>
    /// <c>NAI::Need::Store</c> S 005972a0 per need: the tag <c>Ai Need</c> v0; active; the Unique; the good; the cell, production
    /// and building references; the resource position; <c>placementPending</c>; the child and the parent need.
    /// </summary>
    static void SaveNeeds(SaveWriter w, SortedDictionary<EntityId, AiNeed> needs)
    {
        w.Count(needs.Count);
        foreach (var n in needs.Values)
        {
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
        LoadMilitary(r);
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
        Construction.RegisterOrderOwner(NeedsConstruction);
        RegisterCellOwners();
        Construction.RegisterOrderOwner(MilitaryCreation);
        // [TODO] S 00582e10: CatapultConstruction and Casern are registered here too (the military half, not built)
    }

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

    void LoadNeeds(SaveReader r, AiLoad ctx, SortedDictionary<EntityId, AiNeed> into)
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
    /// <c>MilitarySystem::Store</c> S 00585280: the tag <c>Ai MilitarySystem</c> v2; active; MilitaryBuildingCreation; then the
    /// military half's modules, which the remake does not run (ai-player.md §3.10 to §3.16). They are written as the original's
    /// <c>MilitarySystem::Activate</c> S 00584d00 leaves them (their constructors S 00585b60 with the activations), except the
    /// attack execution's expansion request (<see cref="AttackExpansionTarget"/>) and the casern placement switch
    /// (<see cref="CasernPlacementEnabled"/>), which the remake keeps:
    /// <list type="bullet">
    /// <item><description>MilitarySettings (S 00599cc0): active, countdown 0;</description></item>
    /// <item><description>AttackSystem (S 00599ad0): active; the target selection (S 005a85b0: active, three empty targets,
    /// S 005a9a20: (−1, −1), kind 0, time 0, player −1); the execution (S 005a0620: active, six positions (−1, −1), the request);
    /// the delay −1;</description></item>
    /// <item><description>SoldierCreation (S 005994e0): active;</description></item>
    /// <item><description>CatapultConstruction (S 00598cc0, <c>Activate</c> S 005991a0): active; the scan position at the
    /// territory grid's size; best score <c>FLT_MAX</c>; best position (−1, −1); <c>cellsPerStep = max(1, w · h /
    /// (catapultConstructionTime / 5))</c>; no order;</description></item>
    /// <item><description>WeaponProduction and CoinProduction (S 00598890, S 00598560; <c>AiProduction_Activate</c> S 00598880):
    /// active, +0x0c = 1, time 0;</description></item>
    /// <item><description>MilitaryUpgrade (S 005981f0): active, index 0;</description></item>
    /// <item><description>Casern (S 00597d50; <c>ResetPlacement</c> S 00597cf0): active, the cell iterator reset, no order, the
    /// placement switch;</description></item>
    /// <item><description>no attack watches; an empty fight history (S 0059b890); MilitaryLimiter (S 00597c00): active, next tick
    /// 0.</description></item>
    /// </list>
    /// </summary>
    void SaveMilitary(SaveWriter w)
    {
        w.Section("Ai MilitarySystem", 2);
        w.Bool(MilitaryActive);
        MilitaryCreation.Save(w);
        // [TODO] S 00585280: the modules below are the military half's activated state, not their running state
        w.Section("AI MilitarySettings", 0);
        w.Bool(true);
        w.Int32(0);
        w.Section("Ai AttackSystem", 1);
        w.Bool(true);
        w.Section("Ai AttackTargetSelection", 1);
        w.Bool(true);
        for (int i = 0; i < 3; i++)
        {
            w.Section("Ai AttackTarget", 0);
            AiSave.Grid(w, GridPos.None);
            w.Int32(0);
            w.Single(0f);
            w.Int32(-1);
        }
        w.Section("Ai AttackExecution", 3);
        w.Bool(true);
        for (int i = 0; i < 6; i++) w.Cell(MapPos.None);
        AiSave.Target(w, AttackExpansionTarget);
        w.Int32(-1);
        w.Section("AI SoldierCreation", 0);
        w.Bool(true);
        w.Section("AI CatapultConstruction", 0);
        w.Bool(true);
        AiSave.Grid(w, new GridPos(TerritoryMap.Width, TerritoryMap.Height));
        w.Single(float.MaxValue);
        AiSave.Grid(w, GridPos.None);
        // the original divides by the profile's time / 5 unguarded (a time below 5, or no profile, faults there); 1 here
        int sweep = (Profile?.Catapult.ConstructionTime ?? 0) / 5;
        int perStep = sweep == 0 ? 1 : TerritoryMap.Width * TerritoryMap.Height / sweep;
        w.UInt32((uint)Math.Max(1, perStep));
        AiSave.Order(w, new ConstructionOrder());
        foreach (string module in new[] { "AI WeaponProduction", "AI CoinProduction" })
        {
            w.Section(module, 0);
            w.Bool(true);
            w.Int32(1);
            w.Single(0f);
        }
        w.Section("AI MilitaryUpgrade", 1);
        w.Bool(true);
        w.UInt32(0);
        w.Section("AI Casern", 0);
        w.Bool(true);
        var casernCells = new MinMaxCellIterator();
        casernCells.Init(Map.Width, Map.Height);
        AiSave.Iterator(w, casernCells);
        AiSave.Order(w, new ConstructionOrder());
        w.Bool(CasernPlacementEnabled);
        w.Count(0);
        w.Section("Ai FightSettings", 0);
        w.Count(0);
        w.Section("AI MilitaryLimiter", 0);
        w.Bool(true);
        w.UInt32(0);
    }

    /// <summary>
    /// <c>MilitarySystem::Load</c> S 00585d60: active; MilitaryBuildingCreation; the military half's records, read by their
    /// versions (<c>Ai AttackSystem</c>: the delay from 1; <c>Ai AttackTargetSelection</c>: one target at 0, three from 1;
    /// <c>Ai AttackExecution</c>: nothing more at 0, one position and the request at 1, three positions and the request at 2, six
    /// and the request from 3; <c>AI MilitaryUpgrade</c>: a 64-bit value at 0, the index from 1; the attack watches (<c>Ai Fight</c>
    /// v1: active, the Unique, the fight, <c>handled</c> from 1) and the fight history (<c>Ai FightSettings</c>, records
    /// <c>Ai FightData</c> v1: two ints, two counts each followed by a dropped int at version 0, a map position) from version 1;
    /// the limiter from version 2). The remake keeps the active byte, the attack execution's request and the casern placement
    /// switch; the rest is dropped.
    /// </summary>
    void LoadMilitary(SaveReader r)
    {
        int v = r.Section("Ai MilitarySystem", 0, 1, 2);
        MilitaryActive = r.Bool();
        MilitaryCreation.Load(r);
        // [TODO] S 00585d60: the military half's state below is read and dropped until that half is built
        r.Section("AI MilitarySettings", 0);
        r.Bool();
        r.Int32();
        int attack = r.Section("Ai AttackSystem", 0, 1);
        r.Bool();
        int selection = r.Section("Ai AttackTargetSelection", 0, 1);
        r.Bool();
        for (int i = 0; i < (selection == 0 ? 1 : 3); i++)
        {
            r.Section("Ai AttackTarget", 0);
            AiSave.Grid(r);
            r.Int32();
            r.Single();
            r.Int32();
        }
        int execution = r.Section("Ai AttackExecution", 0, 1, 2, 3);
        r.Bool();
        if (execution > 0)
        {
            int positions = execution == 1 ? 1 : execution == 2 ? 3 : 6;
            for (int i = 0; i < positions; i++) r.Cell();
            AiSave.Target(r, AttackExpansionTarget);
        }
        if (attack > 0) r.Int32();
        r.Section("AI SoldierCreation", 0);
        r.Bool();
        r.Section("AI CatapultConstruction", 0);
        r.Bool();
        AiSave.Grid(r);
        r.Single();
        AiSave.Grid(r);
        r.UInt32();
        AiSave.Order(r, new ConstructionOrder());
        foreach (string module in new[] { "AI WeaponProduction", "AI CoinProduction" })
        {
            r.Section(module, 0);
            r.Bool();
            r.Int32();
            r.Single();
        }
        int upgrade = r.Section("AI MilitaryUpgrade", 0, 1);
        r.Bool();
        if (upgrade > 0) r.UInt32();
        else r.Int64();
        r.Section("AI Casern", 0);
        r.Bool();
        AiSave.Iterator(r, new MinMaxCellIterator());
        AiSave.Order(r, new ConstructionOrder());
        CasernPlacementEnabled = r.Bool();
        if (v > 0)
        {
            int watches = r.Count(24);
            for (int i = 0; i < watches; i++)
            {
                int fv = r.Section("Ai Fight", 0, 1);
                r.Bool();
                r.Unique();
                r.Unique();
                if (fv > 0) r.Bool();
            }
            r.Section("Ai FightSettings", 0);
            int records = r.Count(12);
            for (int i = 0; i < records; i++)
            {
                int dv = r.Section("Ai FightData", 0, 1);
                r.Int32();
                r.Int32();
                for (int k = 0; k < 2; k++)
                {
                    r.UInt32();
                    if (dv < 1) r.Int32();
                }
                r.Cell();
            }
        }
        if (v >= 2)
        {
            r.Section("AI MilitaryLimiter", 0);
            r.Bool();
            r.UInt32();
        }
    }

    /// <summary>
    /// The post-load's reference resolution of the player (<c>NAI::Player::PostLoad</c> S 00582e10 over the building, need and
    /// production maps, the cells, the resource system and the harbours), run once every section is loaded; then the shared
    /// grids' widths for the two annotation grids.
    /// </summary>
    internal void Relink(AiLoad ctx)
    {
        if (!Active) return;
        ctx.RunLinks();
        ResourceAdds.SetWidth(System.ResourceMap.Width);
        LowResResourceAdds.SetWidth(System.LowResResourceMap.Width);
    }
}
