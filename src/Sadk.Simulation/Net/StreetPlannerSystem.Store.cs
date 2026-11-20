using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// The street planners in a save. The original does not save them (they belong to <c>NLogic::System</c>, not to a section of
/// its logic part) and cancels every active one at the start of its post-load (save-format.md §3.6 step 1, S 005273d0:
/// <c>StreetPlanner::CancelConstruction</c> S 00663740, state 6, then the planners stopped and started again). The remake keeps
/// each planner's state in its checksum, so it writes the eight states and street ids into its extension part; the load
/// restores them and <see cref="PostLoad"/> cancels the active ones as the original does: a game saved while a player drags
/// a street continues without that street (as the original's does), so its checksums differ from the run that was not
/// interrupted from that tick on.
/// </summary>
public sealed partial class StreetPlannerSystem : ISaveSection
{
    /// <summary>
    /// The planners in player order: the i32 state and the street under construction's <c>Unique</c>.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Count(planners.Length);
        foreach (var p in planners)
        {
            w.Int32(p.State);
            w.Unique(p.StreetId);
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        int n = r.Count(24);
        for (int i = 0; i < n; i++)
        {
            int state = r.Int32();
            var street = r.Unique();
            if (i < planners.Length) planners[i].Restore(state, street);
        }
    }

    /// <summary>
    /// Step 1 of <c>NLogic::System::PostLoad</c> S 005273d0: every active planner cancelled (its street under construction
    /// removed from the net, state 6), with the "planner changed" event the tick's cancel raises.
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        foreach (var planner in planners)
            if (planner.IsActive)
            {
                planner.Cancel();
                World.Emit(planner.Changed(0));
            }
    }

    /// <summary>
    /// The planners in the remake's canonical form (state, street under construction): the remake's own bookkeeping, in the
    /// state hash only, not in the transmitted checksum, which is the original's for the base game (<c>World.ComputeChecksum</c>).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        foreach (var p in planners)
        {
            w.Int32(p.State);
            w.Int64(p.StreetId.Value);
        }
    }
}
