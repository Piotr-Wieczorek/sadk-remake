using Core.Game.AI.Construction;
using Core.Game.AI.Expansion;
using Core.Game.AI.Military;
using Core.Game.AI.Save;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Military;

/// <remarks>
/// <para>
/// The AI military's serialisation (ai-player.md §7; MilitarySystem::Store S 00585280 / Load S 00585d60), the save records and
/// the checksum part in one place: the system's section, the AttackSystem with its target selection and execution, the attack
/// watches, the fight history and the limiter.
/// </para>
/// </remarks>
public sealed partial class AiMilitarySystem
{
    /// <summary>
    /// <c>MilitarySystem::Store</c> S 00585280: the tag <c>Ai MilitarySystem</c> v2; active; MilitaryBuildingCreation;
    /// MilitarySettings; the AttackSystem (<see cref="SaveAttackSystem"/>); SoldierCreation; CatapultConstruction; WeaponProduction;
    /// CoinProduction; MilitaryUpgrade (S 005981f0: active, the index); Casern; the attack watches, the fight history and the
    /// limiter (<see cref="SaveAttackWatches"/>). The modules the remake does not run (ai-player.md §3.10, §3.11, §3.14) are written as the
    /// original's <c>MilitarySystem::Activate</c> S 00584d00 leaves them (their constructors S 00585b60 with the activations), except
    /// the casern placement switch (<see cref="AiPlayer.CasernPlacementEnabled"/>), which the remake keeps:
    /// <list type="bullet">
    /// <item><description>MilitarySettings (S 00599cc0): active, countdown 0;</description></item>
    /// <item><description>SoldierCreation (S 005994e0): active;</description></item>
    /// <item><description>CatapultConstruction (S 00598cc0, <c>Activate</c> S 005991a0): active; the scan position at the
    /// territory grid's size; best score <c>FLT_MAX</c>; best position (−1, −1); <c>cellsPerStep = max(1, w · h /
    /// (catapultConstructionTime / 5))</c>; no order;</description></item>
    /// <item><description>WeaponProduction and CoinProduction (S 00598890, S 00598560; <c>AiProduction_Activate</c> S 00598880):
    /// active, +0x0c = 1, time 0;</description></item>
    /// <item><description>Casern (S 00597d50; <c>ResetPlacement</c> S 00597cf0): active, the cell iterator reset, no order, the
    /// placement switch;</description></item>
    /// </list>
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai MilitarySystem", 2);
        w.Bool(Active);
        MilitaryCreation.Save(w);
        // [TODO] S 00585280: MilitarySettings, SoldierCreation, CatapultConstruction, WeaponProduction, CoinProduction and
        // Casern are written in their activated state, not a running one (not built)
        w.Section("AI MilitarySettings", 0);
        w.Bool(true);
        w.Int32(0);
        SaveAttackSystem(w);
        w.Section("AI SoldierCreation", 0);
        w.Bool(true);
        w.Section("AI CatapultConstruction", 0);
        w.Bool(true);
        AiSave.Grid(w, new GridPos(Player.TerritoryMap.Width, Player.TerritoryMap.Height));
        w.Single(float.MaxValue);
        AiSave.Grid(w, GridPos.None);
        // [deviation: crash] S 00585280: the original divides by the profile's time / 5 unguarded (a time below 5, or no
        // profile, faults there); 1 here
        int sweep = (Player.Profile?.Catapult.ConstructionTime ?? 0) / 5;
        int perStep = sweep == 0 ? 1 : Player.TerritoryMap.Width * Player.TerritoryMap.Height / sweep;
        w.UInt32((uint)Math.Max(1, perStep));
        AiSave.Order(w, new ConstructionOrder());
        foreach (string module in new[] { "AI WeaponProduction", "AI CoinProduction" })
        {
            w.Section(module, 0);
            w.Bool(true);
            w.Int32(1);
            w.Single(0f);
        }
        // MilitaryUpgrade::Store S 005981f0: active, the index
        w.Section("AI MilitaryUpgrade", 1);
        w.Bool(Upgrade.Active);
        w.UInt32(Upgrade.NextBuildingIndex);
        w.Section("AI Casern", 0);
        w.Bool(true);
        var casernCells = new MinMaxCellIterator();
        casernCells.Init(Player.Map.Width, Player.Map.Height);
        AiSave.Iterator(w, casernCells);
        AiSave.Order(w, new ConstructionOrder());
        w.Bool(Player.CasernPlacementEnabled);
        SaveAttackWatches(w);
    }

    /// <summary>
    /// The AI military's checksum part, <c>MilitarySystem::Store</c> S 00585280 without the tags: active,
    /// MilitaryBuildingCreation, the AttackSystem, MilitaryUpgrade (active, the index), the attack watches (count, then each), the
    /// fight history (count, then each), the MilitaryLimiter.
    /// <para>[TODO] S 00585280: MilitarySettings before the AttackSystem and SoldierCreation, CatapultConstruction,
    /// WeaponProduction, CoinProduction after it and Casern after MilitaryUpgrade are not built and not written.</para>
    /// </summary>
    internal void Write(ChecksumWriter w)
    {
        w.Bool(Active);
        MilitaryCreation.Write(w);
        Attack.Write(w, AttackExpansionTarget);
        w.Bool(Upgrade.Active);
        w.UInt32(Upgrade.NextBuildingIndex);
        w.UInt32((uint)AttackWatches.Count);
        foreach (var watch in AttackWatches.Values) watch.Write(w);
        w.UInt32((uint)FightHistory.Count);
        foreach (var r in FightHistory) r.Write(w);
        Limiter.Write(w);
    }

    /// <summary>
    /// <c>MilitarySystem::Load</c> S 00585d60: active; MilitaryBuildingCreation; the military half's records, read by their
    /// versions (<c>Ai AttackSystem</c>: the delay from 1; <c>Ai AttackTargetSelection</c>: one target at 0, three from 1;
    /// <c>Ai AttackExecution</c>: nothing more at 0, one position and the request at 1, three positions and the request at 2, six
    /// and the request from 3; <c>AI MilitaryUpgrade</c>: a 64-bit value at 0, the index from 1; the attack watches (<c>Ai Fight</c>
    /// v1: active, the Unique, the fight, <c>handled</c> from 1) and the fight history (<c>Ai FightSettings</c>, records
    /// <c>Ai FightData</c> v1: two ints, two counts each followed by a dropped int at version 0, a map position) from version 1;
    /// the limiter from version 2). The remake keeps the active byte, MilitaryBuildingCreation, the attack modules,
    /// MilitaryUpgrade and the casern placement switch; the state of the modules it does not run is dropped.
    /// </summary>
    internal void Load(SaveReader r)
    {
        int v = r.Section("Ai MilitarySystem", 0, 1, 2);
        Active = r.Bool();
        MilitaryCreation.Load(r);
        // [TODO] S 00585d60: the state of MilitarySettings, SoldierCreation, CatapultConstruction, WeaponProduction,
        // CoinProduction and Casern is read and dropped (not built)
        r.Section("AI MilitarySettings", 0);
        r.Bool();
        r.Int32();
        LoadAttackSystem(r);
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
        // MilitaryUpgrade::Load S 00598230: active, the index from version 1 (a 64-bit value dropped at 0, the index 0), the
        // ranking built again
        int upgrade = r.Section("AI MilitaryUpgrade", 0, 1);
        Upgrade.Active = r.Bool();
        if (upgrade > 0) Upgrade.NextBuildingIndex = r.UInt32();
        else
        {
            r.Int64();
            Upgrade.NextBuildingIndex = 0;
        }
        Upgrade.Ranking.Build();
        r.Section("AI Casern", 0);
        r.Bool();
        AiSave.Iterator(r, new MinMaxCellIterator());
        AiSave.Order(r, new ConstructionOrder());
        Player.CasernPlacementEnabled = r.Bool();
        LoadAttackWatches(r, v);
    }

    /// <summary>
    /// <c>AttackSystem::Store</c> S 00599ad0: the tag <c>Ai AttackSystem</c> v1; active; the target selection (S 005a85b0: the tag
    /// <c>Ai AttackTargetSelection</c> v1, active, three targets, each S 005a9a20: <c>Ai AttackTarget</c> v0, the low-res position,
    /// the radius, the time, the player); the execution (S 005a0620: <c>Ai AttackExecution</c> v3, active, per slot the primary and
    /// the secondary position, the expansion request); the budget.
    /// </summary>
    void SaveAttackSystem(SaveWriter w)
    {
        w.Section("Ai AttackSystem", 1);
        w.Bool(Attack.Active);
        w.Section("Ai AttackTargetSelection", 1);
        w.Bool(Attack.Selection.Active);
        foreach (var t in Attack.Selection.Targets)
        {
            w.Section("Ai AttackTarget", 0);
            AiSave.Grid(w, t.Pos);
            w.Int32(t.Radius);
            w.Single(t.Time);
            w.Int32(t.Player);
        }
        w.Section("Ai AttackExecution", 3);
        w.Bool(Attack.Execution.Active);
        for (int i = 0; i < 3; i++)
        {
            w.Cell(Attack.Execution.Primary[i]);
            w.Cell(Attack.Execution.Secondary[i]);
        }
        AiSave.Target(w, AttackExpansionTarget);
        w.Int32(Attack.Budget);
    }

    /// <summary>
    /// <c>AttackSystem::Load</c> S 00599b30: the budget only from version 1 (else −1); <c>AttackTargetSelection::Load</c> S 005a8600:
    /// one target at version 0 (slots 1 and 2 as constructed), three from 1; <c>AttackExecution::Load</c> S 005a0690: nothing after
    /// the active byte at version 0, the primary position of slot 0 and the request at 1, the three primary positions and the request
    /// at 2, per slot the primary and the secondary position and the request from 3; positions not read stay (−1, −1).
    /// </summary>
    void LoadAttackSystem(SaveReader r)
    {
        int v = r.Section("Ai AttackSystem", 0, 1);
        Attack.Active = r.Bool();
        int sv = r.Section("Ai AttackTargetSelection", 0, 1);
        Attack.Selection.Active = r.Bool();
        for (int i = 0; i < 3; i++)
        {
            var t = Attack.Selection.Targets[i];
            if (sv == 0 && i > 0)
            {
                t.Set(GridPos.None, 0, -1, 0f);
                continue;
            }
            r.Section("Ai AttackTarget", 0);
            var pos = AiSave.Grid(r);
            int radius = r.Int32();
            float time = r.Single();
            int player = r.Int32();
            t.Set(pos, radius, player, time);
        }
        int ev = r.Section("Ai AttackExecution", 0, 1, 2, 3);
        var exec = Attack.Execution;
        exec.Active = r.Bool();
        for (int i = 0; i < 3; i++)
        {
            exec.Primary[i] = MapPos.None;
            exec.Secondary[i] = MapPos.None;
        }
        if (ev == 0) AttackExpansionTarget.Clear();
        else
        {
            if (ev == 1) exec.Primary[0] = r.Cell();
            else if (ev == 2)
                for (int i = 0; i < 3; i++) exec.Primary[i] = r.Cell();
            else
                for (int i = 0; i < 3; i++)
                {
                    exec.Primary[i] = r.Cell();
                    exec.Secondary[i] = r.Cell();
                }
            AiSave.Target(r, AttackExpansionTarget);
        }
        Attack.Budget = v >= 1 ? r.Int32() : -1;
    }

    /// <summary>
    /// The tail of <c>MilitarySystem::Store</c> S 00585280: the attack watches (<c>NAI_StoreAttackWatchMap</c> S 00585150: the count,
    /// then each, S 0059b170: <c>Ai Fight</c> v1, initialized, the Unique, the fight reference, handled), the fight history
    /// (S 0059b890: <c>Ai FightSettings</c> v0, the count, each S 0059b650: <c>Ai FightData</c> v1, the opponent, we-defend, the two
    /// counts, the position) and the limiter (S 00597c00: <c>AI MilitaryLimiter</c> v0, active, the next tick).
    /// </summary>
    void SaveAttackWatches(SaveWriter w)
    {
        w.Count(AttackWatches.Count);
        foreach (var watch in AttackWatches.Values)
        {
            w.Section("Ai Fight", 1);
            w.Bool(watch.Initialized);
            w.Unique(watch.Fight);
            w.Unique(watch.Fight);
            w.Bool(watch.Handled);
        }
        w.Section("Ai FightSettings", 0);
        w.Count(FightHistory.Count);
        foreach (var rec in FightHistory)
        {
            w.Section("Ai FightData", 1);
            w.Int32(rec.Opponent);
            w.Int32(rec.WeDefend);
            w.UInt32(rec.AttackerCount);
            w.UInt32(rec.DefenderCount);
            w.Cell(rec.Pos);
        }
        w.Section("AI MilitaryLimiter", 0);
        w.Bool(Limiter.Active);
        w.UInt32(Limiter.NextTick);
    }

    /// <summary>
    /// The tail of <c>MilitarySystem::Load</c> S 00585d60 at its version <paramref name="v"/>: from 1 the attack watches (S 0059b1c0:
    /// handled only from version 1, else 0; filed by their Unique) and the fight history (S 0059b6c0: at version 0 an int after each
    /// count is read and dropped); from 2 the limiter, else the limiter activated without reading (next tick 0). At version 0 no
    /// watch and an empty history.
    /// </summary>
    void LoadAttackWatches(SaveReader r, int v)
    {
        AttackWatches.Clear();
        FightHistory.Clear();
        if (v > 0)
        {
            int watches = r.Count(24);
            for (int i = 0; i < watches; i++)
            {
                int fv = r.Section("Ai Fight", 0, 1);
                var watch = new AttackWatch { Initialized = r.Bool() };
                var id = r.Unique();
                watch.Fight = r.Unique();
                watch.Handled = fv > 0 && r.Bool();
                AttackWatches[id] = watch;
            }
            r.Section("Ai FightSettings", 0);
            int records = r.Count(12);
            for (int i = 0; i < records; i++)
            {
                int dv = r.Section("Ai FightData", 0, 1);
                var rec = new AiFightRecord { Opponent = r.Int32(), WeDefend = r.Int32() };
                rec.AttackerCount = r.UInt32();
                if (dv < 1) r.Int32();
                rec.DefenderCount = r.UInt32();
                if (dv < 1) r.Int32();
                rec.Pos = r.Cell();
                FightHistory.Add(rec);
            }
        }
        if (v >= 2)
        {
            r.Section("AI MilitaryLimiter", 0);
            Limiter.Active = r.Bool();
            Limiter.NextTick = r.UInt32();
        }
        else
        {
            Limiter.Active = true;
            Limiter.NextTick = 0;
        }
    }
}
