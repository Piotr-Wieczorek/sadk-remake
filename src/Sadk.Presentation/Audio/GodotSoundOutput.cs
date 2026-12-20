using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// The mixer on Godot (the original's <c>ai::audio::SoundManager</c> over FMOD 3, audio.md §2.2): a channel is an
/// <see cref="AudioStreamPlayer3D"/> for a positional entry, an <see cref="AudioStreamPlayer"/> otherwise, taken from a pool,
/// on its bus. At most 32 channels play at once (<c>FSOUND_Init(44100, 32, 0)</c> in <c>Sound_Init</c> S 0056b310); a channel
/// whose sound ended is free again at once, as FMOD's is (<see cref="MixerChannels{T}"/>). Every play asks for
/// <c>FSOUND_FREE</c> (−1: <c>PlayEntry</c> at 005c758b / 005c75ba, <c>PlayOneShotSample</c> at 005c74b9), and the game feeds
/// FMOD what it chooses a channel by: each non-stream sample's default priority (<c>SetEntryPriority</c> S 005c6820,
/// <c>FSOUND_Sample_SetDefaults</c> with <c>sn_setPriority</c>, from S 0056b190) and reserved channels
/// (<c>Sound_SetReserved</c> S 005c6710). [TODO] fmod.dll <c>FSOUND_PlaySoundEx</c>: its channel choice for a full mixer
/// (priority and reserved) is in fmod.dll, which the Ghidra project does not hold; until it is read, a new sound is refused
/// here when all 32 play.
/// <para>
/// Files load on their first play through the asset cache (assets.md §6.1, performance.md: the original decodes every sample at
/// its start); Ogg Vorbis is decoded while it plays, so the music streams. A looping entry plays a copy of the stream with its
/// loop flag set (the cached stream stays as loaded).
/// </para>
/// <para>
/// Distance: Godot's own attenuation is off (<see cref="AudioStreamPlayer3D.AttenuationModelEnum.Disabled"/>, no low-pass, no
/// Doppler) and each positional channel's gain is set every frame from FMOD 3's roll-off (<see cref="AudioMath.Attenuation"/>);
/// Godot still pans it by the direction to the <see cref="AudioListener3D"/>, which stands where the original's listener does
/// (<see cref="SetListener"/>).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed partial class GodotSoundOutput : Node, ISoundOutput
{
    /// <summary>
    /// <c>SoundManager +0x08</c>: 32 software channels.
    /// </summary>
    public const int MaxChannels = 32;

    readonly MixerChannels<Channel> channels;
    readonly Stack<AudioStreamPlayer> free2D = new();
    readonly Stack<AudioStreamPlayer3D> free3D = new();
    readonly Dictionary<int, AudioStream?> streams = new();
    readonly Dictionary<int, AudioStream?> oneShots = new();
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    AudioListener3D listener = null!;

    sealed class Channel
    {
        public required Node Player { get; init; }
        public int Entry { get; set; } = -1;
        public bool Positional { get; init; }
        public float MinDistance { get; init; } = 1f;
        public float MaxDistance { get; init; } = 1e9f;
        public float Gain { get; set; } = 1f;
        public Vector3 Position { get; set; }
        public bool Started { get; set; }
        public bool Paused { get; set; } = true;
        public ulong StartFrame { get; set; }
    }

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public GodotSoundOutput() => channels = new MixerChannels<Channel>(MaxChannels, Release);

    /// <summary>
    /// The table whose entries <see cref="PlayEntry"/> plays.
    /// </summary>
    public SoundLibrary Library { get; set; } = new();

    /// <summary>
    /// The asset cache the files load through; null: nothing loads.
    /// </summary>
    public AssetCache? Assets { get; set; }

    /// <summary>
    /// Problems met (a file that does not load), each once.
    /// </summary>
    public event Action<string>? Problem;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        listener = new AudioListener3D { Name = "Listener" };
        AddChild(listener);
    }

    public Vector3 ListenerPosition { get; private set; }

    public void SetListener(Vector3 position, Vector3 forward, Vector3 up)
    {
        ListenerPosition = position;
        if (listener is null) return;
        var basis = Basis.LookingAt(forward.LengthSquared() > 0 ? forward : Vector3.Forward, up.LengthSquared() > 0 ? up : Vector3.Up);
        listener.GlobalTransform = new Transform3D(basis, position);
        if (!listener.IsCurrent()) listener.MakeCurrent();
    }

    /// <summary>
    /// The listener given back to the viewport's camera (no world shown).
    /// </summary>
    public void ClearListener()
    {
        ListenerPosition = Vector3.Zero;
        if (listener is not null && listener.IsCurrent()) listener.ClearCurrent();
    }

    public int PlayEntry(int entry, string bus)
    {
        if (entry < 0 || entry >= Library.Entries.Count) return -1;
        var e = Library.Entries[entry];
        if (Stream(entry) is not { } stream) return -1;
        return Open(stream, bus, e.Positional, e.MinDistance, e.MaxDistance, entry);
    }

    public int PlayFile(string path, string bus)
    {
        if (Assets is null) return -1;
        try
        {
            if (Assets.Load<AudioStream>(path, AssetKinds.Sound) is { } s) return Open(Looped(s, false), bus, false, 1f, 1e9f, -1);
        }
        catch (AssetLoadException e) { Report($"{path}: {e.Message}"); }
        return -1;
    }

    int Open(AudioStream stream, string bus, bool positional, float min, float max, int entry)
    {
        Node player;
        if (positional)
        {
            var p = free3D.Count > 0 ? free3D.Pop() : New3D();
            p.Stream = stream;
            p.Bus = bus;
            player = p;
        }
        else
        {
            var p = free2D.Count > 0 ? free2D.Pop() : New2D();
            p.Stream = stream;
            p.Bus = bus;
            player = p;
        }
        var channel = new Channel { Player = player, Entry = entry, Positional = positional, MinDistance = min, MaxDistance = max, StartFrame = Godot.Engine.GetProcessFrames() };
        int id = channels.Open(channel, held => { if (AudioService.Trace) GD.Print($"audio: no free channel ({held} playing)"); });
        if (id == -1)
        {
            Release(channel);
            return -1;
        }
        player.SetMeta("channel", id);
        return id;
    }

    AudioStreamPlayer New2D()
    {
        var p = new AudioStreamPlayer();
        p.Finished += () => Ended(p);
        AddChild(p);
        return p;
    }

    AudioStreamPlayer3D New3D()
    {
        var p = new AudioStreamPlayer3D
        {
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled, MaxDistance = 0, AttenuationFilterDb = 0,
            DopplerTracking = AudioStreamPlayer3D.DopplerTrackingEnum.Disabled, TopLevel = true,
        };
        p.Finished += () => Ended(p);
        AddChild(p);
        return p;
    }

    void Ended(Node player)
    {
        if (player.GetMeta("channel", -1).AsInt32() is var id && channels.TryGet(id, out var c) && c.Player == player) channels.MarkEnded(id);
    }

    // the entry's stream, loaded once; a looping entry gets a looping copy
    AudioStream? Stream(int entry)
    {
        if (streams.TryGetValue(entry, out var s)) return s;
        var e = Library.Entries[entry];
        AudioStream? loaded = null;
        if (Assets is not null && e.Path is not null)
            try { loaded = Assets.Load<AudioStream>(e.Path, AssetKinds.Sound); }
            catch (AssetLoadException x) { Report($"{e.Reference}: {x.Message}"); }
        if (loaded is null && e.Path is not null && Assets is not null) Report($"{e.Reference}: not loaded");
        streams[entry] = s = loaded is null ? null : Looped(loaded, e.Looping);
        return s;
    }

    // the stream with its loop flag as the entry needs it: FMOD's loop mode is per sample (S 005c7250), Godot's per stream
    static AudioStream Looped(AudioStream s, bool loop)
    {
        switch (s)
        {
            case AudioStreamOggVorbis ogg when ogg.Loop != loop:
                var o = (AudioStreamOggVorbis)ogg.Duplicate();
                o.Loop = loop;
                return o;
            case AudioStreamMP3 mp3 when mp3.Loop != loop:
                var m = (AudioStreamMP3)mp3.Duplicate();
                m.Loop = loop;
                return m;
            case AudioStreamWav wav when (wav.LoopMode != AudioStreamWav.LoopModeEnum.Disabled) != loop:
                var w = (AudioStreamWav)wav.Duplicate();
                w.LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled;
                w.LoopBegin = 0;
                w.LoopEnd = loop ? (int)(w.GetLength() * w.MixRate) : 0;
                return w;
            default:
                return s;
        }
    }

    public void SetGain(int channel, float gain)
    {
        if (!channels.TryGet(channel, out var c)) return;
        c.Gain = gain;
        Apply(c);
    }

    public void SetPaused(int channel, bool paused)
    {
        if (!channels.IsPlaying(channel) || !channels.TryGet(channel, out var c)) return;
        c.Paused = paused;
        switch (c.Player)
        {
            case AudioStreamPlayer p:
                if (!paused && !c.Started) { c.Started = true; Apply(c); p.Play(); }
                else if (c.Started) p.StreamPaused = paused;
                break;
            case AudioStreamPlayer3D p:
                if (!paused && !c.Started) { c.Started = true; p.GlobalPosition = c.Position; Apply(c); p.Play(); }
                else if (c.Started) p.StreamPaused = paused;
                break;
        }
    }

    public void SetLoopOff(int channel)
    {
        if (!channels.TryGet(channel, out var c) || c.Entry < 0) return;
        var stream = c.Player is AudioStreamPlayer p ? p.Stream : (c.Player as AudioStreamPlayer3D)?.Stream;
        if (stream is null) return;
        if (!oneShots.TryGetValue(c.Entry, out var once)) oneShots[c.Entry] = once = Looped(stream, false);
        if (once is null || ReferenceEquals(once, stream)) return;
        if (c.Player is AudioStreamPlayer q) q.Stream = once;
        else if (c.Player is AudioStreamPlayer3D r) r.Stream = once;
    }

    public void SetPosition(int channel, Vector3 position)
    {
        if (!channels.TryGet(channel, out var c) || !c.Positional) return;
        c.Position = position;
        if (c.Player is AudioStreamPlayer3D p && p.IsInsideTree()) p.GlobalPosition = position;
    }

    public bool IsPlaying(int channel) => channels.IsPlaying(channel);

    public bool IsFresh(int channel) => channels.IsPlaying(channel) && channels.TryGet(channel, out var c) && c.StartFrame == Godot.Engine.GetProcessFrames();

    public void Stop(int channel) => channels.Stop(channel);

    /// <summary>
    /// The player of a stopped or freed channel stops and goes back to its pool.
    /// </summary>
    void Release(Channel c)
    {
        switch (c.Player)
        {
            case AudioStreamPlayer p:
                p.Stop();
                p.Stream = null;
                p.StreamPaused = false;
                free2D.Push(p);
                break;
            case AudioStreamPlayer3D p:
                p.Stop();
                p.Stream = null;
                p.StreamPaused = false;
                free3D.Push(p);
                break;
        }
        c.Player.SetMeta("channel", -1);
    }

    public float Duration(int entry) => entry >= 0 && entry < Library.Entries.Count && Stream(entry) is { } s ? (float)s.GetLength() : 0f;

    /// <summary>
    /// The mod set changes: every channel stops but the music channels named in <paramref name="keep"/>, and the loaded streams
    /// are forgotten (the set's files may go). A kept channel plays on to the end of its fade with the stream its player holds:
    /// a stream is the file's bytes copied into Godot (<c>LoadFromBuffer</c> of
    /// <see cref="Sadk.Presentation.Assets.GodotLoaders"/>), which the set's unloading does not dispose (it drops the asset
    /// cache's references), so the channel holds nothing else of the old set. Its entry is forgotten (−1: the number names
    /// another file in the next set's table). Not kept: a channel on another bus, and one whose stream is a type of a mod's
    /// code (a collectible assembly), which would keep that code loaded.
    /// </summary>
    /// <returns>the channels kept</returns>
    public IReadOnlySet<int> Reset(IEnumerable<int> keep)
    {
        var kept = new HashSet<int>();
        foreach (int id in keep)
            if (channels.IsPlaying(id) && channels.TryGet(id, out var c) && c.Player is AudioStreamPlayer { Bus: var bus } p
                && bus == AudioBuses.Music && p.Stream is { } s && !s.GetType().Assembly.IsCollectible)
            {
                c.Entry = -1;
                kept.Add(id);
            }
        foreach (var (id, _) in channels.All.ToList())
            if (!kept.Contains(id)) Stop(id);
        streams.Clear();
        oneShots.Clear();
        return kept;
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // a channel whose sound ended is free, as FMOD's is (nobody stops an ended interface sound, S 0056f550)
        channels.FreeEnded();
        // FMOD's 3D roll-off, every frame, from the listener's last position
        foreach (var (_, c) in channels.All)
            if (c.Positional && c.Started) Apply(c);
    }

    void Apply(Channel c)
    {
        float gain = c.Gain;
        if (c.Positional) gain *= AudioMath.Attenuation(c.MinDistance, c.MaxDistance, c.Position.DistanceTo(ListenerPosition));
        // −80 dB is Godot's silence; the logarithm of 0 is not a volume
        float db = gain > 1e-4f ? Mathf.LinearToDb(gain) : -80f;
        switch (c.Player)
        {
            case AudioStreamPlayer p: p.VolumeDb = db; break;
            case AudioStreamPlayer3D p: p.VolumeDb = db; break;
        }
    }

    void Report(string line)
    {
        if (reported.Add(line)) Problem?.Invoke(line);
    }
}
