using System.Globalization;
using Sadk.Engine.Simulation;

namespace Core.Game.Victory;

/// <summary>
/// The victory conditions as an extension section of the remake (decision of the save and load work, for review). The original
/// saves none of them (players-victory.md §7, save-format.md §7): <c>VictoryConditions</c> has no store or load, and a loaded
/// game starts with every state, <c>won</c> flag and time at 0; the next tick eliminates the castle-less slots again (with that
/// tick as their time, posting the <c>!DEFEAT</c> letters again), forgets the losers (state 2) and a failed scenario (state 3),
/// and declares a decided match's winner a second time (a second <c>FinishGame</c> in a lobby match), live 2026-10-12.
/// <para>
/// None of this reaches the original's lockstep checksum, so keeping it changes no compatibility, but it reaches the remake's
/// state hash and its events: without it a loaded game would differ from the uninterrupted one from the first tick on (the
/// unused slots eliminated at tick 0 would get the load's tick). So the remake keeps the conditions here, and a loaded game
/// continues as the uninterrupted one, without the second declaration. A faithful variant (the original's forgetting) would be
/// a switch that skips this section's load.
/// </para>
/// </summary>
[SaveSection(SavePart.Extension)]
public sealed partial class VictorySystem : ISaveSection
{
    /// <summary>
    /// The remake's own record (tag <c>Victory Conditions</c> v0, not a name of the original): per slot 0..7 the progress record
    /// (mode 3 value, mode 2 value, enemy count, enemies without a headquarters), <c>won</c>, the state and its tick.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Victory Conditions", 0);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            var e = Conditions.Entries[i];
            w.Int32(e.Mode3Value);
            w.Int32(e.Mode2Value);
            w.Int32(e.EnemyCount);
            w.Int32(e.EnemiesWithoutHq);
            w.Bool(Conditions.Won[i]);
            w.Int32(Conditions.State[i]);
            w.Int32(Conditions.StateTime[i]);
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Victory Conditions", 0);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            var e = Conditions.Entries[i];
            e.Mode3Value = r.Int32();
            e.Mode2Value = r.Int32();
            e.EnemyCount = r.Int32();
            e.EnemiesWithoutHq = r.Int32();
            Conditions.Won[i] = r.Bool();
            int state = r.Int32();
            if (state is < VictoryConditions.Playing or > VictoryConditions.QuestFailed) throw r.Fail($"slot {i}: the victory state {state}");
            Conditions.State[i] = state;
            Conditions.StateTime[i] = r.Int32();
        }
    }

    /// <summary>
    /// What the presentation of a new game got from the ticks before the save: each active player's progress, which also becomes the last value shown, so the next tick reports only changes as in the uninterrupted
    /// game. Eliminations and the declaration are not announced again: the view (<see cref="IVictoryView"/>) answers who is out
    /// and who has won.
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        // the victory quest (slot 0) is the map script's quest table now, restored and announced by its section
        if (!Condition.ShowsProgress(Context)) return;
        var table = World.System<PlayerTable>();
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            if (!table[i].Active) continue;
            var progress = ProgressOf(i);
            shownProgress[i] = progress;
            World.Emit(new VictoryProgress(i, progress.Current, progress.Goal));
        }
    }

    /// <summary>
    /// The full state hash only: the original hashes no victory state (players-victory.md §8, <c>ComputeChecksum</c>
    /// S 00784080). Left out while the match's local outcome writes the conditions (<see cref="LocalOutcome"/>, mode 5): then
    /// they are per machine, and so is every later step that reads them.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        if ((LocalOutcome & LocalOutcomeWrites.Conditions) != 0) return;
        Conditions.WriteState(w);
    }
}
