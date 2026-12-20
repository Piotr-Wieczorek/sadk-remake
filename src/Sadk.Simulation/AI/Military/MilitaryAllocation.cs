namespace Core.Game.AI.Military;

/// <summary>
/// <c>NAI::MilitarySettings</c> (<c>MilitarySystem</c> member; ai-player.md §3.11): the computer player's garrison allocation over
/// the distance zones, tuned to its stock of soldiers. Named apart from the player's own allocation
/// (<see cref="Core.Game.MilitarySettings"/>), which it sets.
/// </summary>
public sealed class MilitaryAllocation
{
    readonly AiPlayer player;

    internal MilitaryAllocation(AiPlayer player) => this.player = player;

    /// <summary>
    /// +0x08: active (set by the activation, cleared by the deactivation; the update does not test it).
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c: the calls left before the next tuning may apply.
    /// </summary>
    public int Countdown { get; internal set; }

    /// <summary>
    /// The activation of <c>MilitarySystem::Activate</c> S 00584d00: active, the countdown 0.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        Active = true;
        Countdown = 0;
    }

    /// <summary>
    /// <c>Generic_ClearByte08</c> S 0058c1d0 from <c>MilitarySystem::Deactivate</c> S 00585970: not active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate() => Active = false;

    /// <summary>
    /// <c>NAI::MilitarySettings::Update</c> S 00599d60 (every 53 ticks): with the profile's allocation switch and a cell holding a
    /// depot (<c>CellSystem::HasCellWithDepot</c> S 0058aa50), the countdown is decremented; below 1, with <c>v</c> the player's
    /// medium-zone factor and <c>S</c> its stocked soldiers (single precision, the constants are floats):
    /// <code><![CDATA[
    /// S == 0:                    x = v * 2.6666665;  near = max(min(x, 1), 0.25);  medium = min(x * 0.3, 1)
    /// territory * 2^-7 < S:      x = min(v * 3.3333333 * 1.25, 4);  near = max(0.25, min(x, 1));  medium = min(x * 0.3, 1)
    /// ]]></code>
    /// Either case sets the countdown back to the profile's <see cref="Sadk.Engine.Content.AiLimitsSection.AllocationPause"/> and writes the two factors as the commands 0x20013 and 0x20014
    /// do (<c>NPlayer::Military::SetDistanceAllocationFactor</c> S 005c0980, indices 2 and 1); the far zone is never written.
    /// </summary>
    public void Update()
    {
        if (player.Profile is not { Allocation: true }) return;
        if (!player.Cells.All.Any(c => c.Depots.Count > 0)) return;
        if (--Countdown >= 1) return;
        float soldiers = player.StockedSoldiers();
        float limit = player.Territory * 0.0078125f;
        var military = player.GamePlayer.Military;
        float v = military.MediumFactor;
        if (soldiers == 0f)
        {
            Countdown = player.Limits.AllocationPause;
            float x = v * 2.6666665f;
            float clamped = x > 1f ? 1f : x;
            military.NearFactor = clamped > 0.25f ? clamped : 0.25f;
            float medium = x * 0.3f;
            military.MediumFactor = medium > 1f ? 1f : medium;
            return;
        }
        if (!(limit < soldiers)) return;
        Countdown = player.Limits.AllocationPause;
        float grown = v * 3.3333333f * 1.25f;
        float y = Math.Min(grown, 4f);
        military.NearFactor = Math.Max(0.25f, Math.Min(y, 1f));
        military.MediumFactor = Math.Min(y * 0.3f, 1f);
    }
}
