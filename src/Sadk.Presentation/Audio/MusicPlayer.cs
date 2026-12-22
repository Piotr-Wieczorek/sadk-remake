using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// <c>ai::audio::MusicPlayer</c> (<c>SoundSystem +0x58</c>; audio.md §3.6): the music channels, streamed, on the music bus. The
/// current track rises from silence to its record's volume and every other falls to silence, each at 256 volume steps per
/// second of real time, so every change of track is a cross-fade of about one second; a silent or ended channel stops.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MusicPlayer
{
    readonly SoundSystem owner;
    readonly ISoundOutput output;
    // +0x08: channel → {channel, soundId, target, current}, in channel order
    readonly SortedList<int, MusicChannel> channels = new();
    readonly List<MusicChannel> fading = new();

    internal MusicPlayer(SoundSystem owner, ISoundOutput output)
    {
        this.owner = owner;
        this.output = output;
        Channels = channels.Values.AsReadOnly();
    }

    /// <summary>
    /// <c>MusicChannel</c> (S 0056f480). A channel handed over from the sound system of the mod set before (<see cref="FadeOut"/>)
    /// has no sound id (−1): it names no entry of this set's table, so it is never the current track and falls to silence.
    /// </summary>
    public sealed class MusicChannel
    {
        public int Channel { get; init; }
        public int SoundId { get; init; }
        public float Target { get; internal set; }
        public float Current { get; internal set; }
    }

    /// <summary>
    /// <c>+0x04</c>: the sound id of the current track, −1 for none.
    /// </summary>
    public int CurrentSoundId { get; internal set; } = -1;

    /// <summary>
    /// The music channels, by channel.
    /// </summary>
    public IReadOnlyCollection<MusicChannel> Channels { get; }

    /// <summary>
    /// <c>MusicPlayer::Play</c> S 0056f480: a track already on a channel becomes the current one again (no restart); otherwise it
    /// starts silent and becomes the current one.
    /// </summary>
    internal void Play(int soundId)
    {
        if (channels.Values.Any(c => c.SoundId == soundId))
        {
            CurrentSoundId = soundId;
            return;
        }
        int channel = output.PlayEntry(soundId, AudioBuses.Music);
        if (channel == -1) return;
        channels[channel] = new MusicChannel { Channel = channel, SoundId = soundId };
        output.SetGain(channel, 0f);
        output.SetPaused(channel, false);
        CurrentSoundId = soundId;
        owner.NoteStarted(SoundPlayerKind.Music, owner.Library.RecordOfEntry(soundId)?.Id ?? -1, soundId);
    }

    /// <summary>
    /// <c>MusicPlayer::Update</c> S 0056f1f0: each channel's fade; a channel whose target and volume are both 0, or that ended,
    /// stops. A fade advances by the frame's real time, at most <see cref="AudioMath.MaxFadeStep"/>
    /// (<see cref="AudioMath.FadeStep"/>): a long frame holds it instead of making a step (the original's step is the frame's
    /// whole time).
    /// </summary>
    internal void Update(float dt)
    {
        float step = AudioMath.FadeStep(dt);
        // Preserve channel order while removing stopped tracks.
        fading.Clear();
        for (int i = 0; i < channels.Count; i++) fading.Add(channels.GetValueAtIndex(i));
        foreach (var c in fading)
        {
            UpdateChannelVolume(c, step);
            if ((AudioMath.Trunc(c.Current) == 0 && AudioMath.Trunc(c.Target) == 0) || !output.IsPlaying(c.Channel))
            {
                output.Stop(c.Channel);
                channels.Remove(c.Channel);
            }
        }
    }

    /// <summary>
    /// <c>MusicPlayer::UpdateChannelVolume</c> S 0056ec40: the current track's target is its record's volume (while ducked
    /// <c>audio.ducking</c>'s, <see cref="IDuckingRule"/>; the base game's: integer-divided by 4), every other channel's 0.
    /// </summary>
    void UpdateChannelVolume(MusicChannel c, float dt)
    {
        var record = owner.Library.RecordOfEntry(c.SoundId);
        int volume = record?.Volume ?? 0;
        c.Target = c.SoundId != CurrentSoundId ? 0f
            : owner.Ducked ? owner.Rules.Ducking.Volume(new DuckingQuery(SoundPlayerKind.Music, record, volume)) : volume;
        c.Current = AudioMath.Ramp(c.Current, c.Target, AudioMath.MusicRamp, dt);
        output.SetGain(c.Channel, AudioMath.MusicGain(c.Current));
    }

    /// <summary>
    /// <c>SoundMusicPlayer_ApplyVolumeAll</c>: the gains again, without advancing the fades.
    /// </summary>
    internal void ApplyVolumeAll()
    {
        foreach (var c in channels.Values) UpdateChannelVolume(c, 0f);
    }

    /// <summary>
    /// The mod set changes (<see cref="SoundSystem.StopAllButMusic"/>): the channels leave this player as they are, playing at
    /// their volume, for the next set's player to fade out; none is stopped, no track is current any more.
    /// </summary>
    internal IReadOnlyList<MusicChannel> Leave()
    {
        var leaving = channels.Values.Select(c => new MusicChannel { Channel = c.Channel, SoundId = -1, Target = 0f, Current = c.Current }).ToList();
        channels.Clear();
        CurrentSoundId = -1;
        return leaving;
    }

    /// <summary>
    /// The music channels of the mod set before (<see cref="Leave"/>) play on here and fade out as any track that is not the
    /// current one (256 steps per second, <see cref="Update"/>): the old track ends in its usual fade, and this set's music
    /// comes in through the usual cross-fade, instead of everything stopping at once at the change (issue #3). A remake
    /// deviation of the presentation: the original never changes its sound table while it runs.
    /// </summary>
    public void FadeOut(IEnumerable<MusicChannel> leaving)
    {
        foreach (var c in leaving)
            channels[c.Channel] = new MusicChannel { Channel = c.Channel, SoundId = -1, Target = 0f, Current = c.Current };
    }

    internal void StopAll()
    {
        foreach (var c in channels.Values) output.Stop(c.Channel);
        channels.Clear();
        CurrentSoundId = -1;
    }
}

/// <summary>
/// <c>ai::audio::SoundPlaylist</c> (0x34, S 0056eb30; audio.md §3.6): in a match, a melody track of a random tribe, then a
/// percussion track of the same tribe, without end, each next track starting 2 s before the current one ends, cross-faded by
/// the music player; which track is <c>audio.pickTrack</c>'s (<see cref="ITrackPickRule"/>, the base game's the original's
/// draws). A forced group (a briefing, the battle loop) stops the rotation while it lasts.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SoundPlaylist
{
    /// <summary>
    /// The next track starts this long before the current one ends (2.0, S 0056e190).
    /// </summary>
    public const float Overlap = 2f;

    readonly SoundSystem owner;
    readonly ISoundOutput output;
    // map A (melodies) and map B (percussion): tribe → record ids, ascending tribe
    readonly SortedDictionary<int, List<int>> melodies = new(), percussion = new();

    internal SoundPlaylist(SoundSystem owner, ISoundOutput output)
    {
        this.owner = owner;
        this.output = output;
    }

    /// <summary>
    /// <c>+0x04</c>: set by <c>Sound_Init</c>; not read by <c>Update</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// <c>+0x08</c>: seconds since the start.
    /// </summary>
    public float Elapsed { get; private set; }

    /// <summary>
    /// <c>+0x0c</c>: when the next track is picked.
    /// </summary>
    public float NextStartTime { get; private set; }

    /// <summary>
    /// <c>+0x10</c>: the next pick is a melody (map A).
    /// </summary>
    public bool PickNewGroup { get; private set; } = true;

    /// <summary>
    /// <c>+0x14</c>: the tribe of the last melody, −1.
    /// </summary>
    public int CurrentGroup { get; private set; } = -1;

    /// <summary>
    /// <c>+0x30</c>: the record forced over the playlist, −1 when the playlist runs.
    /// </summary>
    public int ForcedGroup { get; private set; } = -1;

    /// <summary>
    /// The melody records per tribe.
    /// </summary>
    public IReadOnlyDictionary<int, List<int>> Melodies => melodies;

    /// <summary>
    /// The percussion records per tribe.
    /// </summary>
    public IReadOnlyDictionary<int, List<int>> Percussion => percussion;

    /// <summary>
    /// <c>SoundPlaylist::AddTrack</c> S 0056ebf0: a music record into its tribe's group, of percussion or of melodies; the same
    /// record twice is listed twice.
    /// </summary>
    public void AddTrack(int id)
    {
        if (owner.Library.Get(id) is not { } r) return;
        var map = r.Percussion ? percussion : melodies;
        if (!map.TryGetValue(r.MusicTribe, out var list)) map[r.MusicTribe] = list = new List<int>();
        list.Add(id);
    }

    /// <summary>
    /// <c>SoundPlaylist::SetForcedGroup</c> S 0056e150: a record plays over the playlist (once, when it is not already forced).
    /// </summary>
    public void SetForcedGroup(int id)
    {
        if (ForcedGroup == id) return;
        ForcedGroup = id;
        owner.PlayMusicGroup(id);
    }

    /// <summary>
    /// <c>SoundPlaylist::ClearForcedGroup</c> S 0056e170: the playlist picks its next track at the next update; the forced one
    /// fades out.
    /// </summary>
    public void ClearForcedGroup()
    {
        if (ForcedGroup == -1) return;
        ForcedGroup = -1;
        NextStartTime = Elapsed;
    }

    /// <summary>
    /// <c>SoundPlaylist_Reset</c> S 0056e680: both maps cleared, the next pick at once and a melody, no group, nothing forced,
    /// the music stopped.
    /// </summary>
    public void Reset()
    {
        melodies.Clear();
        percussion.Clear();
        NextStartTime = Elapsed;
        PickNewGroup = true;
        CurrentGroup = -1;
        ForcedGroup = -1;
        owner.StopMusic();
    }

    /// <summary>
    /// <c>SoundPlaylist::Update</c> S 0056e190: when the next track is due and nothing is forced, <c>audio.pickTrack</c> names
    /// it (<see cref="ITrackPickRule"/>): a melody, which makes its tribe the current group (none: asked again at the next
    /// update), or the current group's percussion (none: skipped); a random variant of the record plays, and the next track is
    /// due 2 s before its end.
    /// </summary>
    internal void Update(float dt)
    {
        Elapsed += dt;
        if (ForcedGroup != -1 || Elapsed <= NextStartTime) return;
        var pick = owner.Rules.PickTrack.Pick(new TrackPickQuery(PickNewGroup, CurrentGroup, melodies, percussion, owner.Random));
        if (PickNewGroup)
        {
            if (pick.Record == -1) return;
            Start(pick.Record);
            CurrentGroup = pick.Tribe;
            PickNewGroup = false;
            return;
        }
        // a record's id is a hash, negative as often as not: −1 alone is none
        if (pick.Record != -1) Start(pick.Record);
        PickNewGroup = true;
    }

    void Start(int id)
    {
        int entry = owner.PickRandomVariant(id);
        owner.PlayMusic(entry);
        NextStartTime = output.Duration(entry) + Elapsed - Overlap;
    }
}

/// <summary>
/// <c>ai::audio::VoiceOverPlayer</c> (0x2c, <c>SoundSystem +0xa0</c>; audio.md §3.8): one spoken file at a time, started 0.2 s
/// after it is asked for, at full gain on the voice bus (the original's category 2, shared with the interface; a bus of its
/// own here), paused with the game.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class VoiceOverPlayer
{
    /// <summary>
    /// The start delay (0.2 s, <c>VoiceOverPlayer::Play</c> S 0056e100).
    /// </summary>
    public const float StartDelay = 0.2f;

    readonly SoundSystem owner;
    readonly ISoundOutput output;

    internal VoiceOverPlayer(SoundSystem owner, ISoundOutput output)
    {
        this.owner = owner;
        this.output = output;
    }

    /// <summary>
    /// <c>+0x04</c>: the file waiting or playing; empty when idle.
    /// </summary>
    public string Path { get; private set; } = "";

    /// <summary>
    /// <c>+0x20</c>.
    /// </summary>
    public float Delay { get; private set; }

    /// <summary>
    /// <c>+0x24</c>.
    /// </summary>
    public bool Paused { get; private set; }

    /// <summary>
    /// <c>+0x28</c>: −1 while idle.
    /// </summary>
    public int Channel { get; private set; } = -1;

    /// <summary>
    /// <c>VoiceOverPlayer::Play</c> S 0056e100: the current voice stops; this one starts after the delay.
    /// </summary>
    /// <param name="path">the voice file's logical path (<c>Menu_PlayVoiceOver</c> S 005db000 makes
    /// <c>voices\&lt;name&gt;.ogg</c> in the language folder)</param>
    public void Play(string path)
    {
        if (!owner.Enabled) return;
        Stop();
        Path = path;
        Delay = StartDelay;
    }

    /// <summary>
    /// <c>VoiceOverPlayer::Stop</c> S 0056e030.
    /// </summary>
    public void Stop()
    {
        if (Channel != -1) output.Stop(Channel);
        Channel = -1;
        Path = "";
        Delay = 0;
    }

    /// <summary>
    /// <c>VoiceOverPlayer::SetPaused</c>.
    /// </summary>
    internal void SetPaused(bool on)
    {
        Paused = on;
        if (Channel != -1) output.SetPaused(Channel, on);
    }

    /// <summary>
    /// <c>VoiceOverPlayer::Update</c> S 0056e070: idle with a file and not paused, the delay runs down and the file starts; a
    /// voice that ended stops.
    /// </summary>
    internal void Update(float dt)
    {
        if (Channel == -1)
        {
            if (Path.Length == 0 || Paused) return;
            if (Delay > 0f) { Delay -= dt; return; }
            Channel = output.PlayFile(Path, AudioBuses.Voice);
            // [known] the original leaves the path set and the channel −1, so it tries again every frame (S 0056e070); a file
            // that does not load is given up here (a presentation-only deviation)
            if (Channel == -1) { Stop(); return; }
            // VoiceOverPlayer_ApplyVolume S 0056df80: trunc(category 2 × 255), the category being the bus's
            output.SetGain(Channel, 1f);
            output.SetPaused(Channel, false);
            owner.NoteStarted(SoundPlayerKind.Voice, -1, -1, file: Path);
            return;
        }
        if (!output.IsPlaying(Channel)) Stop();
    }
}
