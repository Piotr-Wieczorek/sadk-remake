using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// The player slot a match is shown as (docs/remake/sim-boundary.md §2: the simulation has no local player, the presentation
/// picks one): the setup's first local human (<see cref="SlotKind.LocalHuman"/>; <see cref="Plays"/> true), or, in a match
/// without one (computer players only), the slot the start names (the free game's first row given to a computer, the match's
/// <c>watch</c>), else the first slot with a player, watched rather than played (<see cref="Plays"/> false: the machine sends
/// no command as that player, <c>SimHostOptions.Watching</c>). Either way the HUD, the fog of war, the messages, the outcome
/// and the debug commands are the slot's.
/// </summary>
/// <param name="Slot">the slot the view follows</param>
/// <param name="Plays">a local human plays the slot</param>
public readonly record struct MatchSeat(int Slot, bool Plays)
{
    /// <summary>
    /// The seat of a setup: its first local human's slot; else <paramref name="watch"/> when that slot has a player, else the
    /// first slot that has one (slot 0 when none has), watched.
    /// </summary>
    public static MatchSeat Of(MatchSetup setup, int watch = -1)
    {
        for (int i = 0; i < setup.Slots.Count; i++)
            if (setup.Slots[i].Kind == SlotKind.LocalHuman) return new MatchSeat(i, true);
        if (watch >= 0 && watch < setup.Slots.Count && setup.Slots[watch].Kind != SlotKind.Closed) return new MatchSeat(watch, false);
        for (int i = 0; i < setup.Slots.Count; i++)
            if (setup.Slots[i].Kind != SlotKind.Closed) return new MatchSeat(i, false);
        return new MatchSeat(0, false);
    }
}
