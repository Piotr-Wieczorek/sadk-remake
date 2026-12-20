using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The player's harbours as the street net reports them (Player::AddHarbor S 00584100, Player::RemoveHarbor S 005837d0); the
/// Expansion/ files file them into their cells.
/// </para>
/// </remarks>
public sealed partial class AiPlayer
{
    /// <summary>
    /// <c>Player::AddHarbor(flag)</c> S 00584100: only a flag with a navy object (+0x17c) becomes a harbour (Expansion/ files it
    /// into its cell).
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void AddHarbor(Flag flag)
    {
        if (!flag.Harbour.IsValid) return;
        AddHarborOf(flag);
    }

    /// <summary>
    /// <c>Player::RemoveHarbor(flag)</c> S 005837d0: only while the flag still has its navy object (+0x17c); the harbour filed
    /// under the flag's Unique is taken out (Expansion/ unlinks it from its cell).
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void RemoveHarbor(Flag flag)
    {
        if (!flag.Harbour.IsValid) return;
        RemoveHarborOf(flag);
    }
}
