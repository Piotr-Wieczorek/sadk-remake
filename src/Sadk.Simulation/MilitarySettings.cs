using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A player's military settings (<c>NPlayer::Military</c>, game-commands.md §2.5): the garrison allocation factors per
/// distance tier, the "ignore distance" flags per other player and the share of soldiers that defend. The in-game settings
/// panel sets them with commands; the allocation and the defence are the military subsystem's (military.md §3.1).
/// </summary>
public sealed partial class MilitarySettings : IMilitarySettingsView
{
    readonly bool[] ignoreDistance = new bool[PlayerTable.SlotCount];

    public MilitarySettings() => Reset();

    /// <summary>
    /// Allocation factor, far tier (+0x08).
    /// </summary>
    public float FarFactor { get; set; }

    /// <summary>
    /// Allocation factor, medium tier (+0x0c).
    /// </summary>
    public float MediumFactor { get; set; }

    /// <summary>
    /// Allocation factor, near tier (+0x10).
    /// </summary>
    public float NearFactor { get; set; }

    /// <summary>
    /// The share of soldiers that defend (+0x1c).
    /// </summary>
    public float DefenseFactor { get; set; }

    /// <summary>
    /// Whether this player's buildings ignore the distance to player <c>other</c> (+0x14 + other).
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public bool IgnoresDistanceTo(int other) => ignoreDistance[other];

    public void SetIgnoreDistance(int other, bool value) => ignoreDistance[other] = value;

    /// <summary>
    /// The defaults, constants of the code and not data: <c>NPlayer::Military::ResetDefaults</c> S 005c0930 takes the three
    /// tier factors from its callee <c>MilitaryConfig::GetDefaultDistanceAllocationFactor</c> S 00553f40 (tiers 0, 1, 2:
    /// 0.1, 0.3, 1.0; one source, not two), clears the flags and sets the defence share from the float at S 007d877c (0.5).
    /// </summary>
    public void Reset()
    {
        FarFactor = 0.1f;
        MediumFactor = 0.3f;
        NearFactor = 1.0f;
        DefenseFactor = 0.5f;
        Array.Clear(ignoreDistance);
    }
}
