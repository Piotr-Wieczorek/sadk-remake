using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <remarks>
/// <para>
/// The presentation's local time scale (the original's <c>UserProfile +0x24</c> written by the presentation itself).
/// </para>
/// </remarks>
public sealed partial class SimHost
{
    float? localTimeScale;

    /// <summary>
    /// The presentation's own time scale over the session's game speed, which <see cref="Clock"/>'s
    /// <see cref="SimClock.TimeScale"/> reports in its place and the presentation's time scale (Godot's <c>Engine.TimeScale</c>,
    /// which scales the time the driver is fed) follows: so it sets how many ticks run per real second, never what a tick
    /// computes. The cinematic screen ramps it to 1 and back (<c>nMenu::Cinematic::Update</c> S 005fb3e0, <c>OnHide</c>
    /// S 005faee0).
    /// <para>
    /// It is local, outside the command stream, the save and the checksums, as in the original: the cinematic writes the
    /// profile's float directly (<c>Generic_SetDword_24</c> S 00579870), while the speed command 0x20023 (S 00782a20,
    /// <c>SetGameSpeed</c>) also sets the network manager's ticks per net tick (S 0040e560, the session's
    /// <see cref="SimClock.GameSpeed"/>), which the cinematic leaves alone.
    /// </para>
    /// <para>
    /// The scale holds until the speed command runs (its <see cref="SpeedChanged"/> handed over to the presentation), as the
    /// command overwrites the profile's float: the session's speed rules again. A scale equal to the session's speed clears it.
    /// </para>
    /// </summary>
    /// <param name="scale">the time scale, above 0</param>
    public void SetLocalTimeScale(float scale)
    {
        if (!(scale > 0)) throw new ArgumentOutOfRangeException(nameof(scale), scale, "a time scale is above 0 (the pause is the presentation's)");
        localTimeScale = scale == Clock.GameSpeed ? null : scale;
    }

    /// <summary>
    /// The local time scale is dropped: the session's game speed rules (<see cref="SetLocalTimeScale"/>).
    /// </summary>
    public void ClearLocalTimeScale() => localTimeScale = null;

    /// <summary>
    /// The local time scale while it holds (<see cref="SetLocalTimeScale"/>), else null.
    /// </summary>
    public float? LocalTimeScale => localTimeScale;

    // the time scale over the session's speed: the local one while it holds
    float TimeScaleOver(int speed) => localTimeScale ?? speed;

    // a speed command handed over drops the local time scale (the command writes the profile's float, S 00782a20)
    void DropLocalTimeScaleOnSpeedChange(List<TickRecord> records)
    {
        if (localTimeScale is null) return;
        foreach (var r in records)
            foreach (var e in r.Events.Span)
                if (e is SpeedChanged)
                {
                    localTimeScale = null;
                    return;
                }
    }
}
