using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;

namespace Sadk.Presentation.Audio;

/// <summary>
/// The game sound system, <c>ai::sound::SoundSystem</c> (0xe0, ctor S 0056ac60; sadk-resurrected <c>docs/sim/audio.md</c>): the
/// table of sounds with their variants, the five players (positional effects, ambient emitters, interface sounds, music with its
/// playlist, voice-over), ducking and pause, run once per frame on the unscaled frame time (§4). It plays through an
/// <see cref="ISoundOutput"/> (Godot's players in the game, a fake in tests) and never reads or writes simulation state: what
/// it needs of a match (positions, the game speed) its callers hand it (sim-boundary.md §4.2).
/// <para>
/// The category volumes are the buses' (<see cref="AudioBuses"/>): each player plays on the bus of its category, as the
/// original multiplies <c>categoryVolume[type]</c> into each channel (S 0056d8d0, S 0056bab0, S 0056ec40, S 0056f700), so the
/// original's <c>SetCategoryVolume</c> S 00569f80 is a bus volume here.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SoundSystem : IEffectSounds
{
    readonly ISoundOutput output;

    /// <param name="library">the sound table</param>
    /// <param name="output">the mixer</param>
    /// <param name="rules">the mod set's audio rules (<see cref="AudioRules.From"/>; <see cref="AudioRules.None"/> without a
    /// set)</param>
    /// <param name="random">the variant and playlist draws (the original's C <c>rand()</c>, a presentation stream: not the
    /// simulation's generator, audio.md §8)</param>
    public SoundSystem(SoundLibrary library, ISoundOutput output, AudioRules rules, Random? random = null)
    {
        Library = library;
        Rules = rules;
        this.output = output;
        Random = random ?? new Random();
        Effects = new EffectChannels(this, output);
        Emitters = new SoundEmitterManager(this, output);
        Ui = new UiSoundPlayer(this, output);
        Music = new MusicPlayer(this, output);
        Playlist = new SoundPlaylist(this, output);
        Voice = new VoiceOverPlayer(this, output);
        Loops = new SoundLoops(this, output);
    }

    /// <summary>
    /// The sound table.
    /// </summary>
    public SoundLibrary Library { get; }

    /// <summary>
    /// The mod set's audio rules (docs/remake/mod-api.md M2): what the players ask where a mod may decide otherwise.
    /// </summary>
    public AudioRules Rules { get; }

    /// <summary>
    /// The variant and playlist draws (the original's C <c>rand()</c>), a presentation stream: <see cref="PickRandomVariant"/>
    /// and <c>audio.pickTrack</c> (<see cref="TrackPickQuery.Random"/>) draw from it.
    /// </summary>
    public Random Random { get; }

    /// <summary>
    /// <c>+0x00</c>: the play, stop, pause and update entry points do nothing while it is false (no audio device).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// The game speed <c>Play3D</c> compares with 3.0 (<c>UserProfile +0x24</c>; 0 while paused, 1 outside a match).
    /// </summary>
    public Func<float> GameSpeed { get; set; } = () => 1f;

    /// <summary>
    /// <c>+0xdc</c>: ducked for a cinematic (<see cref="SetDucking"/>).
    /// </summary>
    public bool Ducked { get; private set; }

    /// <summary>
    /// <c>+0x10</c> <c>NSound::ActiveChannels</c>: the effects <see cref="Play3D"/> started.
    /// </summary>
    public EffectChannels Effects { get; }

    /// <summary>
    /// <c>+0x14</c>: the ambient emitters.
    /// </summary>
    public SoundEmitterManager Emitters { get; }

    /// <summary>
    /// <c>+0x40</c>: the interface sounds.
    /// </summary>
    public UiSoundPlayer Ui { get; }

    /// <summary>
    /// <c>+0x58</c>: the music channels and their cross-fades.
    /// </summary>
    public MusicPlayer Music { get; }

    /// <summary>
    /// <c>+0x6c</c>: the in-match playlist.
    /// </summary>
    public SoundPlaylist Playlist { get; }

    /// <summary>
    /// <c>+0xa0</c>: the voice-over.
    /// </summary>
    public VoiceOverPlayer Voice { get; }

    /// <summary>
    /// The loops their owners hold at a volume of their own (a map's weather; the remake's own).
    /// </summary>
    public SoundLoops Loops { get; }

    // the handlers of OnStarted, in subscription order
    Action<SoundStarted>? started;

    /// <summary>
    /// <paramref name="handler"/> hears each sound this system starts, before the consumers of <see cref="SoundEvents.Started"/>;
    /// dispose the result to stop. For the run's <c>--trace-audio</c>, a tool or a test, which hold this system (one per mod
    /// set); a mod registers a consumer instead, which reaches every set's system and goes with the mod.
    /// </summary>
    public IDisposable OnStarted(Action<SoundStarted> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        started += handler;
        return new Unsubscribe(() => started -= handler);
    }

    sealed class Unsubscribe(Action undo) : IDisposable
    {
        Action? undo = undo;

        public void Dispose()
        {
            undo?.Invoke();
            undo = null;
        }
    }

    /// <summary>
    /// Where a consumer of <see cref="SoundEvents.Started"/> that threw is reported (nowhere by default; the game's log in the
    /// run's audio).
    /// </summary>
    public Action<string>? Problem { get; set; }

    // the consumers that threw, left out from then on (an entry under the name with another value takes its place again)
    readonly HashSet<object> failedConsumers = new(ReferenceEqualityComparer.Instance);

    // a sound started: the trace, then the consumers of the current scope in their order
    internal void NoteStarted(SoundPlayerKind player, int id, int entry, Vector3? at = null, string? file = null)
    {
        var consumers = SoundEvents.Started.Current.Entries;
        if (started is null && consumers.Count == 0) return;
        var e = new SoundStarted(player, id, entry, Library.Get(id)?.Name ?? "",
            file ?? (entry >= 0 && entry < Library.Entries.Count ? Library.Entries[entry].Path : null), at);
        started?.Invoke(e);
        foreach (var c in consumers)
        {
            if (failedConsumers.Contains(c.Value)) continue;
            try { c.Value(e); }
            catch (Exception ex)
            {
                failedConsumers.Add(c.Value);
                Problem?.Invoke($"the sound consumer {c.Name} of {c.Owner} failed and is left out: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// <c>SoundSystem::PickRandomVariant</c> S 0056a2a0: <c>variants[rand() % count]</c>, repeats allowed; −1 for a record without
    /// files or an unknown id.
    /// </summary>
    public int PickRandomVariant(int id)
    {
        var group = Library.Variants(id);
        return group.Count == 0 ? -1 : group[Random.Next(group.Count)];
    }

    /// <summary>
    /// <c>SoundSystem::Play3D</c> S 0056a2f0: a positional effect of a record at a place, or following <paramref name="source"/>.
    /// Started only when <c>audio.audible</c> says so (<see cref="IAudibleRule"/>; the base game's: not while the game runs
    /// faster than 3 unless it loops, nor when the listener is at or beyond the record's cut-off; tested once, at the start);
    /// then a random variant on the bus of the record's type, at the record's volume (a quarter for a <c>Sound</c> record while
    /// ducked), fixed at <paramref name="position"/> or tracked.
    /// </summary>
    public void Play3D(int id, Vector3 position, ISoundSource? source = null)
    {
        if (!Enabled || Library.Get(id) is not { } record) return;
        if (!Rules.Audible.Audible(new AudibleQuery(record, output.ListenerPosition, position, GameSpeed()))) return;
        int entry = PickRandomVariant(id);
        if (entry < 0) return;
        int channel = output.PlayEntry(entry, AudioBuses.OfType(record.Type));
        if (channel == -1) return;
        Effects.Add(channel, source, record);
        // a fixed place once (Set3DAttributes); a source is polled every frame and placed at once: [known] SoundManager::
        // Set3DTracking S 005c6b30 asks the source (ActiveChannels::GetChannelPositionAndVelocity S 0056dca0) and calls
        // FSOUND_3D_SetAttributes when it registers the channel
        var at = source?.SoundPosition ?? position;
        output.SetPosition(channel, at);
        output.SetGain(channel, (Ducked ? Rules.Ducking.Volume(new DuckingQuery(SoundPlayerKind.Effect, record, record.Volume)) : record.Volume) / AudioMath.VolumeSteps);
        output.SetPaused(channel, false);
        NoteStarted(SoundPlayerKind.Effect, id, entry, at);
    }

    /// <inheritdoc/>
    public int IdOfSound(string keyOrName)
    {
        int id = Library.FindIdByKey(keyOrName);
        return id != -1 ? id : Library.FindIdByName(keyOrName);
    }

    /// <inheritdoc/>
    public int IdOf(string name) => Library.FindIdByName(name);

    /// <inheritdoc/>
    public SoundRecord? Record(int id) => Library.Get(id);

    /// <summary>
    /// <c>SoundSystem::StopSourceSound</c> S 00569f10: stops the first effect of this record that follows this source (a timed
    /// animation event ends).
    /// </summary>
    public void StopSourceSound(int id, ISoundSource source)
    {
        if (Enabled) Effects.StopBySourceAndSound(source, id);
    }

    /// <summary>
    /// <c>SoundSystem::RemoveSource</c> S 00569f60: the source goes; its looping effects stop, the others play on where it was.
    /// </summary>
    public void RemoveSource(ISoundSource source)
    {
        if (Enabled) Effects.RemoveSource(source, keepPersistent: true);
    }

    /// <summary>
    /// <c>SoundSystem::PlayUiSound</c> S 00569ee0.
    /// </summary>
    public void PlayUiSound(int id)
    {
        if (Enabled) Ui.Play(id);
    }

    /// <summary>
    /// <c>SoundSystem::PlayMusicGroup</c> S 0056a410: a random variant of a music record becomes the current track.
    /// </summary>
    public void PlayMusicGroup(int id)
    {
        if (!Enabled) return;
        int entry = PickRandomVariant(id);
        if (entry >= 0) Music.Play(entry);
    }

    /// <summary>
    /// <c>SoundSystem::PlayMusic</c> S 00569f40: a chosen variant becomes the current track.
    /// </summary>
    public void PlayMusic(int entry)
    {
        if (Enabled && entry >= 0) Music.Play(entry);
    }

    /// <summary>
    /// <c>SoundSystem::StopMusic</c> S 00569f50: no current track; every music channel fades out.
    /// </summary>
    public void StopMusic()
    {
        if (Enabled) Music.CurrentSoundId = -1;
    }

    /// <summary>
    /// <c>SoundSystem::SetDucking</c> S 0056a0b0 (the cinematic screen): the emitters and the music take the new volume at once;
    /// effects already playing keep theirs, effects started while ducked take <c>audio.ducking</c>'s (<see cref="IDuckingRule"/>;
    /// the base game's: a quarter for a <c>Sound</c> record). Voice-over, interface sounds and loops are not ducked. It does not
    /// test <c>Enabled</c>.
    /// </summary>
    public void SetDucking(bool ducked)
    {
        Ducked = ducked;
        Emitters.ApplyVolumeAll();
        Music.ApplyVolumeAll();
        Emitters.ApplyVolumeAll();
    }

    /// <summary>
    /// <c>Sound_PauseAll</c> S 00569ff0 (the game paused, <c>nMenu::Game::SetPaused</c> S 005ea9b0): effects, emitters (and the
    /// emitters started later) and the voice-over pause; music and interface sounds play on.
    /// </summary>
    public void PauseAll()
    {
        if (!Enabled) return;
        Effects.SetPausedAll(true);
        Emitters.SetPausedAll(true);
        Loops.SetPausedAll(true);
        Voice.SetPaused(true);
    }

    /// <summary>
    /// <c>Sound_ResumeAll</c> S 0056a020.
    /// </summary>
    public void ResumeAll()
    {
        if (!Enabled) return;
        Effects.SetPausedAll(false);
        Emitters.SetPausedAll(false);
        Loops.SetPausedAll(false);
        Voice.SetPaused(false);
    }

    /// <summary>
    /// <c>SoundSystem::Update</c> S 00569e60, once per frame with the unscaled frame time: the tracked positions, the ended
    /// effects, the emitters, the interface list, the music fades, the playlist, the voice-over.
    /// </summary>
    public void Update(float dt)
    {
        if (!Enabled) return;
        Effects.Track();
        Effects.Update();
        Emitters.Update(dt);
        Ui.PruneChannels();
        Music.Update(dt);
        Playlist.Update(dt);
        Voice.Update(dt);
    }

    /// <summary>
    /// The mod set changes: everything but the music stops (<see cref="StopAll"/>); the music's channels are returned, still
    /// playing, for the next set's sound system to fade out (<see cref="MusicPlayer.FadeOut"/>). They hold nothing of this
    /// system or its table: a channel handle and a volume.
    /// </summary>
    public IReadOnlyList<MusicPlayer.MusicChannel> StopAllButMusic()
    {
        var leaving = Music.Leave();
        StopAll();
        return leaving;
    }

    /// <summary>
    /// Everything stops (the mod set unloads, <c>Sound_Shutdown</c> S 0056a830): effects, emitters, music, interface sounds,
    /// voice; the playlist is reset.
    /// </summary>
    public void StopAll()
    {
        Playlist.Reset();
        Effects.StopAll();
        Emitters.Clear();
        Loops.StopAll();
        Music.StopAll();
        Ui.StopAll();
        Voice.Stop();
    }
}

/// <summary>
/// <c>NSound::ActiveChannels</c> (0x18, S 0056dd70): the effects <c>Play3D</c> started, each with its source (or none), channel,
/// record id and record.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class EffectChannels
{
    readonly ISoundOutput output;
    readonly List<Entry> entries = new();

    internal EffectChannels(SoundSystem owner, ISoundOutput output) => this.output = output;

    /// <summary>
    /// One entry: <c>{source, channel, soundId (the record id), soundProperty}</c>.
    /// </summary>
    public sealed class Entry
    {
        public ISoundSource? Source { get; internal set; }
        public int Channel { get; init; }
        public SoundRecord Record { get; init; } = null!;
        internal bool Paused { get; set; }
    }

    /// <summary>
    /// The playing effects in list order.
    /// </summary>
    public IReadOnlyList<Entry> Entries => entries;

    // NSound::ActiveChannels::Add S 0056dee0: appended
    internal void Add(int channel, ISoundSource? source, SoundRecord record) =>
        entries.Add(new Entry { Source = source, Channel = channel, Record = record });

    /// <summary>
    /// The tracked positions (<c>SoundManager::Update</c> S 005c68b0 through <c>GetChannelPositionAndVelocity</c> S 0056dca0): a
    /// playing channel with a source takes its position; a paused one is skipped.
    /// </summary>
    internal void Track()
    {
        foreach (var e in entries)
            if (!e.Paused && e.Source is { } s) output.SetPosition(e.Channel, s.SoundPosition);
    }

    /// <summary>
    /// <c>ActiveChannels::Update</c> S 0056d9b0: from the last to the first, a channel that ended is stopped and its entry
    /// replaced by the last.
    /// </summary>
    internal void Update()
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (output.IsPlaying(entries[i].Channel)) continue;
            output.Stop(entries[i].Channel);
            RemoveAt(i);
        }
    }

    void RemoveAt(int i)
    {
        int last = entries.Count - 1;
        if (i < last) entries[i] = entries[last];
        entries.RemoveAt(last);
    }

    /// <summary>
    /// <c>ActiveChannels::StopBySourceAndSound</c>: the first entry of the source and record is stopped and removed.
    /// </summary>
    internal void StopBySourceAndSound(ISoundSource source, int id)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (!ReferenceEquals(entries[i].Source, source) || entries[i].Record.Id != id) continue;
            output.Stop(entries[i].Channel);
            RemoveAt(i);
            return;
        }
    }

    /// <summary>
    /// <c>ActiveChannels::RemoveSource</c> S 0056dad0, from the last to the first: an entry of the source is stopped and removed
    /// when <paramref name="keepPersistent"/> is false or its record loops; otherwise it plays on, no longer tracked.
    /// </summary>
    internal void RemoveSource(ISoundSource source, bool keepPersistent)
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (!ReferenceEquals(e.Source, source)) continue;
            if (keepPersistent && !e.Record.Looping)
            {
                e.Source = null;
                continue;
            }
            output.Stop(e.Channel);
            RemoveAt(i);
        }
    }

    /// <summary>
    /// <c>ActiveChannels::PauseAll</c> / <c>ResumeAll</c>.
    /// </summary>
    internal void SetPausedAll(bool on)
    {
        foreach (var e in entries)
        {
            e.Paused = on;
            output.SetPaused(e.Channel, on);
        }
    }

    internal void StopAll()
    {
        foreach (var e in entries) output.Stop(e.Channel);
        entries.Clear();
    }
}
