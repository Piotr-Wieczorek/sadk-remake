using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;

namespace Core.Game.Rendering.Audio;

/// <summary>
/// The base game's <c>audio.audible</c> (<see cref="IAudibleRule"/>): <c>SoundSystem::Play3D</c> S 0056a2f0 steps 2 and 3
/// (<see cref="AudioMath.Audible"/>, audio.md §3.3): a non-looping effect does not start while the game speed is above 3.0
/// (<see cref="AudioMath.FastSpeedCutoff"/>), and no effect starts unless the listener is closer than the record's cut-off
/// (<c>SoundProperty +0x58</c>, the squared <c>30 × minDistance3D</c>; all three axes), whatever <c>is3D</c> says.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameAudible : IAudibleRule
{
    /// <inheritdoc/>
    public virtual bool Audible(in AudibleQuery query) => AudioMath.Audible(query.Record, query.Listener, query.Position, query.GameSpeed);
}

/// <summary>
/// The base game's <c>audio.emitterTarget</c> (<see cref="IEmitterTargetRule"/>): <c>SoundEmitterManager::UpdateChannelVolume</c>
/// S 0056bab0 (<see cref="AudioMath.EmitterTarget"/>, audio.md §3.4): full within the record's <c>distance2D</c> of the listener
/// (horizontally), falling linearly to nothing at twice that (no lower clamp), times a fade over 80 units of height
/// (<see cref="AudioMath.EmitterHeightFade"/>), times the record's volume, truncated; a NaN (the far listener of a channel
/// fading out) gives 0.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameEmitterTarget : IEmitterTargetRule
{
    /// <inheritdoc/>
    public virtual float Target(in EmitterTargetQuery query) =>
        AudioMath.EmitterTarget(query.Record.Distance2D, query.Record.Volume, query.Listener, query.Emitter);
}

/// <summary>
/// The base game's <c>audio.ducking</c> (<see cref="IDuckingRule"/>; <c>SoundSystem::SetDucking</c> S 0056a0b0, audio.md §3.7):
/// a <c>Sound</c> record's effect at <see cref="Factor"/> of its volume, truncated (<c>SoundChannelEntry_ApplyVolume</c>
/// S 0056d8d0), every other effect as it is; an emitter's channel at <see cref="Factor"/>, truncated (S 0056bab0); the music
/// at its volume integer-divided by 4 (<c>MusicPlayer::UpdateChannelVolume</c> S 0056ec40); the other players as they are.
/// [known] The original truncates an effect once, after its category: <c>ftol(volume × (category[type] × 0.25))</c>, the
/// factor stored as float; the remake truncates <c>volume × 0.25</c> and the category is the bus's, a presentation-only
/// deviation of less than one step in 255.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameDucking : IDuckingRule
{
    /// <summary>
    /// The factor of effects and emitters while ducked: 0.25 at S 007e5df8.
    /// </summary>
    protected virtual float Factor => 0.25f;

    /// <inheritdoc/>
    public virtual float Volume(in DuckingQuery query) => query.Player switch
    {
        SoundPlayerKind.Effect => query.Record?.Type == SoundType.Sound ? AudioMath.Trunc(query.Volume * Factor) : query.Volume,
        SoundPlayerKind.Emitter => AudioMath.Trunc(query.Volume * Factor),
        SoundPlayerKind.Music => (int)query.Volume / 4,
        _ => query.Volume,
    };
}

/// <summary>
/// The base game's <c>audio.pickTrack</c> (<see cref="ITrackPickRule"/>): <c>SoundPlaylist::Update</c> S 0056e190 (audio.md
/// §3.6): a melody of a random tribe among those with melodies (<c>rand() % count</c> over the tribes in ascending order),
/// then a random record of its group; a percussion of the current tribe's group, none when it has none. Repeats allowed.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameTrackPick : ITrackPickRule
{
    /// <inheritdoc/>
    public virtual TrackPick Pick(in TrackPickQuery query)
    {
        if (query.Melody)
        {
            if (query.Melodies.Count == 0) return TrackPick.None;
            var (tribe, group) = query.Melodies.ElementAt(query.Random.Next(query.Melodies.Count));
            return new TrackPick(group[query.Random.Next(group.Count)], tribe);
        }
        return query.Percussion.TryGetValue(query.Group, out var beat) && beat.Count > 0
            ? new TrackPick(beat[query.Random.Next(beat.Count)], query.Group) : TrackPick.None;
    }
}

/// <summary>
/// The base game's <c>audio.battleMusic</c> (<see cref="IBattleMusicRule"/>): <c>GameMusicState::UpdateBattleMusic</c>
/// S 0078c0e0 (audio.md §3.6): involved, the battle loop is forced when the hold has run out and no other group is forced,
/// and the hold is renewed in any case; not involved, an active loop is released (only if it is still the forced group) once
/// the hold has run out. [original-bug] The original's clock is the simulation's (<c>g_pGameSystem.nextTickTime</c>), so at
/// game speed 20 the 20 seconds are over in one; the query's clock is real time (<see cref="MatchAudio"/>).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameBattleMusic : IBattleMusicRule
{
    /// <inheritdoc/>
    public virtual BattleMusicStep Step(in BattleMusicQuery query)
    {
        if (query.Involved)
        {
            bool force = query.Until < query.Now && query.ForcedGroup == -1;
            return new BattleMusicStep(force, false, force || query.Active, query.Now + query.Hold);
        }
        if (query.Active && query.Until < query.Now) return new BattleMusicStep(false, query.ForcedGroup == query.BattleSound, false, query.Until);
        return new BattleMusicStep(false, false, query.Active, query.Until);
    }
}
