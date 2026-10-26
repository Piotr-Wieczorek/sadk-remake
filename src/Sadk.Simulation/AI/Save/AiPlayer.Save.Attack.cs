using Core.Game.AI.Military;
using Core.Game.AI.Save;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

// The attack modules' records of the AI military's store (ai-player.md §7; MilitarySystem::Store S 00585280 / Load S 00585d60):
// the AttackSystem with its target selection and execution, the attack watches, the fight history and the limiter.
public sealed partial class AiPlayer
{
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
