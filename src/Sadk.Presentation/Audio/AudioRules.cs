using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Sadk.Presentation.Audio;

/// <summary>
/// What <see cref="IAudibleRule"/> is asked: a positional effect about to start (<c>SoundSystem::Play3D</c> S 0056a2f0).
/// </summary>
/// <param name="Record">the effect's sound record</param>
/// <param name="Listener">where the listener is (<see cref="AudioService.ListenerPosition"/>)</param>
/// <param name="Position">where the effect is asked to play (a source's effect: the place given with it)</param>
/// <param name="GameSpeed">the game speed (<c>UserProfile +0x24</c>): the match's time scale, 0 while it is paused, 1 outside a
/// match</param>
[ModApi(Since = "0.4")]
public readonly record struct AudibleQuery(SoundRecord Record, Vector3 Listener, Vector3 Position, float GameSpeed);

/// <summary>
/// <c>audio.audible</c>: whether a positional effect starts at all. Asked once by <see cref="SoundSystem.Play3D"/>, before a
/// variant is drawn (an effect it refuses draws nothing and takes no channel); an effect that started plays to its end
/// wherever the listener goes. The base game's (core.game, <c>CoreGameAudible</c>; <c>Play3D</c> S 0056a2f0 steps 2 and 3): not
/// while the game runs faster than 3.0 unless the record loops, and only while the listener is closer to the place than the
/// record's cut-off (<see cref="SoundRecord.AudibleDistanceSq"/>, the squared <c>30 × minDistance3D</c>, over all three axes),
/// whatever <see cref="SoundRecord.Is3D"/> says. A presentation rule (<see cref="SlotAttribute.Presentation"/>): resolved per
/// mod set, never recorded.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("audio.audible", Presentation = true)]
public interface IAudibleRule
{
    /// <summary>
    /// True: the effect starts.
    /// </summary>
    bool Audible(in AudibleQuery query);
}

/// <summary>
/// What <see cref="IEmitterTargetRule"/> is asked: the channel of an ambient emitter about to take its volume
/// (<c>SoundEmitterManager::UpdateChannelVolume</c> S 0056bab0), each frame for each channel the emitters hold.
/// </summary>
/// <param name="Record">the record of the emitter that owns the channel</param>
/// <param name="Listener">where the listener is; for a channel no nearest emitter claimed this frame
/// <c>−float.MaxValue</c> on every axis, the original's way to let it fade out (step 4 of <c>SoundEmitterManager::Update</c>
/// S 0056d2e0)</param>
/// <param name="Emitter">where the emitter stands</param>
[ModApi(Since = "0.4")]
public readonly record struct EmitterTargetQuery(SoundRecord Record, Vector3 Listener, Vector3 Emitter);

/// <summary>
/// <c>audio.emitterTarget</c>: the volume an ambient emitter's channel fades to (whole volume steps, 0..255), which the
/// channel reaches at 255 steps a second (<see cref="AudioMath.EmitterRamp"/>); a channel whose volume and target are both 0
/// stops. Which emitters play stays the sound system's: the four nearest distinct sounds, each from its nearest emitter
/// (<see cref="SoundEmitterManager"/>). The base game's (core.game, <c>CoreGameEmitterTarget</c>; S 0056bab0,
/// <see cref="AudioMath.EmitterTarget"/>): full within the record's <see cref="SoundRecord.Distance2D"/> of the listener
/// (horizontally), falling linearly to nothing at twice that, times a fade over 80 units of height, times the record's volume,
/// truncated; the far listener gives 0.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("audio.emitterTarget", Presentation = true)]
public interface IEmitterTargetRule
{
    /// <summary>
    /// The channel's target volume in volume steps.
    /// </summary>
    float Target(in EmitterTargetQuery query);
}

/// <summary>
/// The sound system's players (<see cref="SoundSystem"/>): what started a sound (<see cref="SoundStarted"/>) and whose
/// channel the ducking asks about (<see cref="DuckingQuery"/>). A closed set: the sound system's own members, which a mod
/// does not add to.
/// </summary>
[ModApi(Since = "0.4")]
public enum SoundPlayerKind
{
    /// <summary>
    /// A positional effect (<see cref="SoundSystem.Play3D"/>; the trace's <c>3d</c>).
    /// </summary>
    Effect,

    /// <summary>
    /// An ambient emitter's channel (<see cref="SoundEmitterManager"/>).
    /// </summary>
    Emitter,

    /// <summary>
    /// An interface sound (<see cref="UiSoundPlayer"/>; the trace's <c>ui</c>).
    /// </summary>
    Interface,

    /// <summary>
    /// A music channel (<see cref="MusicPlayer"/>).
    /// </summary>
    Music,

    /// <summary>
    /// The voice-over (<see cref="VoiceOverPlayer"/>).
    /// </summary>
    Voice,

    /// <summary>
    /// A loop its owner holds at a volume of its own (<see cref="SoundLoops"/>: a map's weather).
    /// </summary>
    Loop,
}

/// <summary>
/// What <see cref="IDuckingRule"/> is asked: a channel taking its volume while the screen is ducked (a cinematic,
/// <see cref="SoundSystem.SetDucking"/>).
/// </summary>
/// <param name="Player">whose channel: an effect when it starts, an emitter's channel and the current music track every
/// frame (and at once when the ducking changes)</param>
/// <param name="Record">the channel's sound record (an emitter's, the track's), null for a channel whose record the set no
/// longer has</param>
/// <param name="Volume">the channel's volume in volume steps as it would be without the ducking: an effect's record volume, an
/// emitter channel's faded volume (truncated), the track's record volume</param>
[ModApi(Since = "0.4")]
public readonly record struct DuckingQuery(SoundPlayerKind Player, SoundRecord? Record, float Volume);

/// <summary>
/// <c>audio.ducking</c>: how far a channel is lowered while the screen is ducked (<c>SoundSystem::SetDucking</c> S 0056a0b0):
/// asked only while ducked, for effects as they start (an effect that plays on keeps its volume when the ducking changes) and
/// for the emitters' channels and the music every frame. The interface sounds, the voice-over and the loops are never
/// asked. The base game's (core.game, <c>CoreGameDucking</c>): a <c>Sound</c> record's effect at a quarter (0.25 at S 007e5df8,
/// S 0056d8d0, truncated), every other effect as it is, an emitter's channel at a quarter (S 0056bab0, truncated), the music at
/// its volume integer-divided by 4 (S 0056ec40).
/// </summary>
[ModApi(Since = "0.4")]
[Slot("audio.ducking", Presentation = true)]
public interface IDuckingRule
{
    /// <summary>
    /// The channel's volume while ducked, in volume steps.
    /// </summary>
    float Volume(in DuckingQuery query);
}

/// <summary>
/// The pick <see cref="ITrackPickRule"/> answers: the record of the next track and, for a melody, the tribe whose group
/// becomes the playlist's current one.
/// </summary>
/// <param name="Record">the music record to play (a random variant of it is drawn by the playlist), −1 for none (a record's id is
/// a hash of its key: any other negative value is a record)</param>
/// <param name="Tribe">a melody's tribe, the group whose percussion follows; ignored for a percussion track</param>
[ModApi(Since = "0.4")]
public readonly record struct TrackPick(int Record, int Tribe)
{
    /// <summary>
    /// No track: the playlist waits for its next update.
    /// </summary>
    public static TrackPick None => new(-1, -1);
}

/// <summary>
/// What <see cref="ITrackPickRule"/> is asked: the playlist's next track is due (<c>SoundPlaylist::Update</c> S 0056e190: no
/// group is forced and the current track is 2 s from its end, or none plays).
/// </summary>
/// <param name="Melody">a melody is due (a new group, from the melodies); else the current group's percussion</param>
/// <param name="Group">the tribe of the last melody (<see cref="SoundPlaylist.CurrentGroup"/>), −1 for none</param>
/// <param name="Melodies">the melody records per tribe, ascending tribe (<see cref="SoundPlaylist.Melodies"/>)</param>
/// <param name="Percussion">the percussion records per tribe, ascending tribe (<see cref="SoundPlaylist.Percussion"/>)</param>
/// <param name="Random">the sound system's draws (the original's C <c>rand()</c>, a presentation stream, audio.md §8)</param>
[ModApi(Since = "0.4")]
public readonly record struct TrackPickQuery(bool Melody, int Group, IReadOnlyDictionary<int, List<int>> Melodies,
    IReadOnlyDictionary<int, List<int>> Percussion, Random Random);

/// <summary>
/// <c>audio.pickTrack</c>: the playlist's next track. After a melody the playlist asks for its group's percussion, after
/// that for a melody again, without end; a melody that is no track (<see cref="TrackPick.None"/>) is asked for again at the
/// next update, a percussion that is none is skipped. The base game's (core.game, <c>CoreGameTrackPick</c>; S 0056e190): a
/// melody of a random tribe among those with melodies, a random record of its group; then a random percussion record of the
/// same tribe, none when it has none. The draws are <c>rand() % count</c>, repeats allowed.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("audio.pickTrack", Presentation = true)]
public interface ITrackPickRule
{
    /// <summary>
    /// The next track.
    /// </summary>
    TrackPick Pick(in TrackPickQuery query);
}

/// <summary>
/// What <see cref="IBattleMusicRule"/> is asked: a frame of a running match (<c>GameMusicState::UpdateBattleMusic</c>
/// S 0078c0e0).
/// </summary>
/// <param name="Involved">the local player is involved in a fight (<see cref="MusicFacts.Fighting"/>)</param>
/// <param name="Now">the clock of the hold in seconds (real time: <see cref="MatchAudio"/>)</param>
/// <param name="Until">when the hold runs out (<see cref="GameMusicState.BattleMusicUntil"/>)</param>
/// <param name="Active">the battle loop was forced by the match's music (<see cref="GameMusicState.BattleMusicActive"/>)</param>
/// <param name="ForcedGroup">the record forced over the playlist now (<see cref="SoundPlaylist.ForcedGroup"/>), −1 for none</param>
/// <param name="BattleSound">the battle loop's record (the music document's <c>&lt;Battle sound&gt;</c>), −1 for none</param>
/// <param name="Hold">the seconds the loop holds after the last involvement (the document's <c>hold</c>)</param>
[ModApi(Since = "0.4")]
public readonly record struct BattleMusicQuery(bool Involved, float Now, float Until, bool Active, int ForcedGroup, int BattleSound, float Hold);

/// <summary>
/// The step <see cref="IBattleMusicRule"/> answers: what the match's music does this frame.
/// </summary>
/// <param name="Force">the battle loop is forced over the playlist now</param>
/// <param name="Release">the forced group is released now (the playlist picks its next track)</param>
/// <param name="Active">the battle loop counts as the match's from now on</param>
/// <param name="Until">the hold's new end</param>
[ModApi(Since = "0.4")]
public readonly record struct BattleMusicStep(bool Force, bool Release, bool Active, float Until);

/// <summary>
/// <c>audio.battleMusic</c>: when the battle loop is forced over the playlist and when it lets go. The base game's (core.game,
/// <c>CoreGameBattleMusic</c>; S 0078c0e0): involved, the loop is forced when the hold has run out and no other group is
/// forced, and the hold is renewed in any case; not involved, an active loop is released (only if it is still the forced
/// group) once the hold has run out. [original-bug] S 0078c0e0 counts the hold in simulation seconds, so at a high game speed
/// the 20 seconds are over in one: the remake's clock is real time (<see cref="MatchAudio"/>).
/// </summary>
[ModApi(Since = "0.4")]
[Slot("audio.battleMusic", Presentation = true)]
public interface IBattleMusicRule
{
    /// <summary>
    /// The frame's step.
    /// </summary>
    BattleMusicStep Step(in BattleMusicQuery query);
}

/// <summary>
/// The audio's presentation rules of a mod set (<see cref="SoundSystem.Rules"/>), each the top of its stack, fetched once when
/// the set's sound system is made (<see cref="From"/>): a call is one interface call.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class AudioRules
{
    /// <param name="audible">the top of <c>audio.audible</c></param>
    /// <param name="emitterTarget">the top of <c>audio.emitterTarget</c></param>
    /// <param name="ducking">the top of <c>audio.ducking</c></param>
    /// <param name="pickTrack">the top of <c>audio.pickTrack</c></param>
    /// <param name="battleMusic">the top of <c>audio.battleMusic</c></param>
    public AudioRules(IAudibleRule audible, IEmitterTargetRule emitterTarget, IDuckingRule ducking, ITrackPickRule pickTrack,
        IBattleMusicRule battleMusic)
    {
        Audible = audible;
        EmitterTarget = emitterTarget;
        Ducking = ducking;
        PickTrack = pickTrack;
        BattleMusic = battleMusic;
    }

    /// <summary>
    /// <c>audio.audible</c> (<see cref="IAudibleRule"/>).
    /// </summary>
    public IAudibleRule Audible { get; }

    /// <summary>
    /// <c>audio.emitterTarget</c> (<see cref="IEmitterTargetRule"/>).
    /// </summary>
    public IEmitterTargetRule EmitterTarget { get; }

    /// <summary>
    /// <c>audio.ducking</c> (<see cref="IDuckingRule"/>).
    /// </summary>
    public IDuckingRule Ducking { get; }

    /// <summary>
    /// <c>audio.pickTrack</c> (<see cref="ITrackPickRule"/>).
    /// </summary>
    public ITrackPickRule PickTrack { get; }

    /// <summary>
    /// <c>audio.battleMusic</c> (<see cref="IBattleMusicRule"/>).
    /// </summary>
    public IBattleMusicRule BattleMusic { get; }

    /// <summary>
    /// The rules of a sound system without a mod set (before the first set loads, after one is unloaded): silence (no effect
    /// is audible, emitters stay at 0, no track is picked, no battle loop, the ducking silences). Its library is empty, so none
    /// of them is asked.
    /// </summary>
    public static AudioRules None { get; } = new(Silence.Instance, Silence.Instance, Silence.Instance, Silence.Instance, Silence.Instance);

    /// <summary>
    /// The tops of a mod set's presentation rules; a rule that no mod of the set implements (a set without core.game: a test,
    /// a tool) is reported to <paramref name="missing"/> and stands silent, as in <see cref="None"/>.
    /// </summary>
    public static AudioRules From(PresentationRules rules, Action<string>? missing = null)
    {
        T Top<T>(T silent) where T : class
        {
            if (rules.TryGet<T>(out var top)) return top;
            missing?.Invoke($"no mod of the set implements {PresentationRules.NameOf(typeof(T)) ?? typeof(T).Name}: it stands silent");
            return silent;
        }
        return new AudioRules(Top<IAudibleRule>(Silence.Instance), Top<IEmitterTargetRule>(Silence.Instance),
            Top<IDuckingRule>(Silence.Instance), Top<ITrackPickRule>(Silence.Instance), Top<IBattleMusicRule>(Silence.Instance));
    }

    // what stands for a rule no mod implements: silence
    sealed class Silence : IAudibleRule, IEmitterTargetRule, IDuckingRule, ITrackPickRule, IBattleMusicRule
    {
        public static readonly Silence Instance = new();

        public bool Audible(in AudibleQuery query) => false;

        public float Target(in EmitterTargetQuery query) => 0f;

        public float Volume(in DuckingQuery query) => 0f;

        public TrackPick Pick(in TrackPickQuery query) => TrackPick.None;

        public BattleMusicStep Step(in BattleMusicQuery query) => new(false, false, false, query.Until);
    }
}
