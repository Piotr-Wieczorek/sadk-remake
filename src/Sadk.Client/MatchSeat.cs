using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// The player slot a match is shown as (docs/remake/sim-boundary.md §2: the simulation has no local player, the presentation
/// picks one): the setup's first local human (<see cref="SlotKind.LocalHuman"/>; <see cref="Plays"/> true), or, in a match
/// without one (computer players only), slot 0, watched rather than played (<see cref="Plays"/> false). Either way the HUD,
/// the fog of war, the messages, the outcome and the debug commands are the slot's.
/// </summary>
/// <param name="Slot">the slot the view follows</param>
/// <param name="Plays">a local human plays the slot</param>
public readonly record struct MatchSeat(int Slot, bool Plays)
{
    /// <summary>
    /// The seat of a setup: its first local human's slot, else slot 0, watched.
    /// </summary>
    public static MatchSeat Of(MatchSetup setup)
    {
        for (int i = 0; i < setup.Slots.Count; i++)
            if (setup.Slots[i].Kind == SlotKind.LocalHuman) return new MatchSeat(i, true);
        return new MatchSeat(0, false);
    }
}
