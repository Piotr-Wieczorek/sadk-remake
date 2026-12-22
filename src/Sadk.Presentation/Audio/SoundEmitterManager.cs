using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// <c>SoundEmitterManager</c> (0x2c, S 0056d010; audio.md §3.4): ambient sounds placed in the world (a map's
/// <c>Logic Ambients</c>, the lobby's zones). Every frame the four nearest distinct sounds (horizontally) play, each from its
/// nearest emitter, non-positional, on the ambience bus, at a volume that is full within the record's <c>distance2D</c>, falls
/// to nothing at twice that and fades with the listener's height over 80 units, ramped at 255 steps per second.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SoundEmitterManager
{
    /// <summary>
    /// The size of the nearest list (S 0056fda0) and the channel limit of the start step (S 0056d2e0).
    /// </summary>
    public const int Nearest = 4;

    /// <summary>
    /// <c>FindEmitter</c> S 0056b760: an emitter is the one asked for when it is within this squared distance (0.1 at S 007db630).
    /// </summary>
    public const float SamePlaceSq = 0.1f;

    readonly SoundSystem owner;
    readonly ISoundOutput output;
    // +0x04: emitterKey → emitter (std::map, key order); +0x10: channel → channel record; +0x1c: sound id → channel
    readonly SortedList<int, Emitter> emitters = new();
    readonly SortedList<int, ChannelRecord> channels = new();
    readonly List<ChannelRecord> fading = new();
    readonly List<(int EmitterKey, float DistSq, int SoundId)> nearest = new(Nearest + 1);
    readonly SortedDictionary<int, int> soundToChannel = new();
    // g_SoundEmitterNextKey: process-wide in the original
    static int nextKey;
    // +0x28: applied to the channels started later
    bool paused;
    // the remake's hold (the map editor's preview of one ambient sound): the channels silent as while paused, apart from the
    // game's pause, so neither ends the other
    bool held;

    internal SoundEmitterManager(SoundSystem owner, ISoundOutput output)
    {
        this.owner = owner;
        this.output = output;
        Channels = channels.Values.AsReadOnly();
        Emitters = emitters.Values.AsReadOnly();
    }

    /// <summary>
    /// An emitter: <c>{emitterKey, prop, pos, soundId (the variant chosen), channel (−1 silent)}</c> (S 0056d0e0).
    /// </summary>
    public sealed class Emitter
    {
        public int Key { get; init; }
        public SoundRecord Record { get; init; } = null!;
        public Vector3 Position { get; init; }
        public int SoundId { get; internal set; }
        public int Channel { get; internal set; } = -1;
    }

    /// <summary>
    /// A channel record: <c>{channel, emitterKey, keep, targetVolume, currentVolume}</c> (S 0056d2e0).
    /// </summary>
    public sealed class ChannelRecord
    {
        public int Channel { get; init; }
        public int EmitterKey { get; internal set; }
        public bool Keep { get; internal set; }
        public float Target { get; internal set; }
        public float Current { get; internal set; }
    }

    /// <summary>
    /// The emitters by key.
    /// </summary>
    public IReadOnlyCollection<Emitter> Emitters { get; }

    /// <summary>
    /// The channels playing, by channel.
    /// </summary>
    public IReadOnlyCollection<ChannelRecord> Channels { get; }

    /// <summary>
    /// <c>SoundEmitterManager::AddEmitter</c> S 0056d0e0: an emitter of a record at a place, with a random variant and no
    /// channel; the update gives it one when it is among the nearest. An unknown record adds nothing.
    /// </summary>
    public void Add(int id, Vector3 position)
    {
        if (owner.Library.Get(id) is not { } record) return;
        int key = nextKey++;
        emitters[key] = new Emitter { Key = key, Record = record, Position = position, SoundId = owner.PickRandomVariant(id) };
    }

    /// <summary>
    /// <c>SoundEmitterManager::RemoveEmitter</c> S 0056d270: the emitter of this record at this place (the last one within the
    /// squared distance 0.1, <c>FindEmitter</c> S 0056b760) goes, its channel stopped. [known] The original has no guard: with
    /// no match the checked STL's <c>_invalid_parameter_noinfo</c> fires and it still reads and erases the end node; here
    /// nothing happens (a presentation-only deviation).
    /// </summary>
    public void Remove(int id, Vector3 position)
    {
        Emitter? found = null;
        foreach (var e in emitters.Values)
        {
            float dx = position.X - e.Position.X, dy = position.Y - e.Position.Y, dz = position.Z - e.Position.Z;
            if (e.Record.Id == id && dy * dy + dx * dx + dz * dz < SamePlaceSq) found = e;
        }
        if (found is null) return;
        if (found.Channel != -1) StopChannel(found.Channel);
        emitters.Remove(found.Key);
    }

    /// <summary>
    /// Every emitter goes, their channels stopped (the world is left).
    /// </summary>
    public void Clear()
    {
        foreach (var c in channels.Keys.ToList()) StopChannel(c);
        emitters.Clear();
    }

    /// <summary>
    /// <c>SoundEmitterManager::Update</c> S 0056d2e0 (audio.md §3.4): the nearest list, the claims, the fades of the unclaimed
    /// channels, the starts.
    /// </summary>
    internal void Update(float dt)
    {
        var listener = output.ListenerPosition;
        // 1. the nearest four distinct sound ids
        nearest.Clear();
        for (int i = 0; i < emitters.Count; i++)
        {
            var e = emitters.GetValueAtIndex(i);
            Offer(nearest, e.Key, e.SoundId, e.Position, listener);
        }
        // 2. no channel is kept yet. Snapshot in channel order before the fade can remove entries.
        fading.Clear();
        for (int i = 0; i < channels.Count; i++)
        {
            var c = channels.GetValueAtIndex(i);
            c.Keep = false;
            fading.Add(c);
        }
        // 3. a nearest emitter claims the channel of its sound
        foreach (var n in nearest)
        {
            var emitter = emitters[n.EmitterKey];
            if (!soundToChannel.TryGetValue(emitter.SoundId, out int channel)) continue;
            var record = channels[channel];
            if (emitter.Channel == channel)
            {
                record.Keep = true;
                continue;
            }
            // the channel changes owner without a restart; the previous owner gets a new variant
            var previous = emitters[record.EmitterKey];
            previous.Channel = -1;
            previous.SoundId = owner.PickRandomVariant(previous.Record.Id);
            emitter.Channel = channel;
            record.EmitterKey = emitter.Key;
            record.Keep = true;
        }
        // 4. the unclaimed channels fade (the listener far away) and stop when silent
        var far = new Vector3(-float.MaxValue, -float.MaxValue, -float.MaxValue);
        foreach (var record in fading)
        {
            if (record.Keep) continue;
            UpdateChannelVolume(record, far, dt);
            if (AudioMath.Trunc(record.Current) == 0 && AudioMath.Trunc(record.Target) == 0) StopChannel(record.Channel);
            else record.Keep = true;
        }
        // 5. the nearest sounds play: on their channel, or on a new one while fewer than four played before this step ([known]
        // S 0056d2e0 reads channelCount once after the fade loop and starts new channels while it != 4, so several can start in
        // one frame)
        int count = channels.Count;
        foreach (var n in nearest)
        {
            var emitter = emitters[n.EmitterKey];
            if (soundToChannel.TryGetValue(emitter.SoundId, out int playing))
            {
                UpdateChannelVolume(channels[playing], listener, dt);
                continue;
            }
            if (count == Nearest) continue;
            int channel = output.PlayEntry(emitter.SoundId, AudioBuses.Ambience);
            if (channel == -1) continue;
            emitter.Channel = channel;
            var record = new ChannelRecord { Channel = channel, EmitterKey = emitter.Key };
            channels[channel] = record;
            soundToChannel[emitter.SoundId] = channel;
            UpdateChannelVolume(record, listener, dt);
            output.SetPaused(channel, paused || held);
            owner.NoteStarted(SoundPlayerKind.Emitter, emitter.Record.Id, emitter.SoundId, emitter.Position);
        }
    }

    /// <summary>
    /// <c>Sound_NearestEmitters_Offer</c> S 0056fda0: by squared horizontal distance; one entry per sound id, replaced only by a
    /// strictly closer emitter; inserted before the first farther entry; a fifth that would go last is refused, and the list is
    /// cut back to four.
    /// </summary>
    internal static void Offer(List<(int EmitterKey, float DistSq, int SoundId)> list, int emitterKey, int soundId, Vector3 at, Vector3 listener)
    {
        float dx = at.X - listener.X, dz = at.Z - listener.Z;
        float distSq = dz * dz + dx * dx + 0f;
        // a loop, not FindIndex: its predicate would capture soundId, a closure per offer
        int existing = -1;
        for (int i = 0; i < list.Count; i++)
            if (list[i].SoundId == soundId) { existing = i; break; }
        if (existing >= 0)
        {
            if (!(distSq < list[existing].DistSq)) return;
            list.RemoveAt(existing);
        }
        int at2 = 0;
        while (at2 < list.Count && !(distSq < list[at2].DistSq)) at2++;
        if (list.Count > Nearest - 1 && at2 == list.Count) return;
        list.Insert(at2, (emitterKey, distSq, soundId));
        if (list.Count > Nearest) list.RemoveAt(list.Count - 1);
    }

    /// <summary>
    /// <c>SoundEmitterManager::UpdateChannelVolume</c> S 0056bab0: the target from the owning emitter (<c>audio.emitterTarget</c>,
    /// <see cref="IEmitterTargetRule"/>), the ramp at 255 per second, the gain (<see cref="Gain"/>).
    /// </summary>
    void UpdateChannelVolume(ChannelRecord record, Vector3 listener, float dt)
    {
        var e = emitters[record.EmitterKey];
        record.Target = owner.Rules.EmitterTarget.Target(new EmitterTargetQuery(e.Record, listener, e.Position));
        record.Current = AudioMath.Ramp(record.Current, record.Target, AudioMath.EmitterRamp, dt);
        output.SetGain(record.Channel, Gain(record.Current, e.Record));
    }

    /// <summary>
    /// <c>Sound_EmitterMgr_ApplyVolumeAll</c>: the gains again (ducking changed).
    /// </summary>
    internal void ApplyVolumeAll()
    {
        foreach (var r in channels.Values) output.SetGain(r.Channel, Gain(r.Current, emitters.TryGetValue(r.EmitterKey, out var e) ? e.Record : null));
    }

    // an emitter channel's gain (S 0056bab0): the ramped volume truncated, while ducked audio.ducking's (IDuckingRule; the base
    // game's a quarter of it, truncated)
    float Gain(float current, SoundRecord? record)
    {
        float volume = AudioMath.Trunc(current);
        return (owner.Ducked ? owner.Rules.Ducking.Volume(new DuckingQuery(SoundPlayerKind.Emitter, record, volume)) : volume) / AudioMath.VolumeSteps;
    }

    /// <summary>
    /// <c>Sound_EmitterMgr_PauseAll</c> / <c>ResumeAll</c>: the channels, and the flag the later ones start with.
    /// </summary>
    internal void SetPausedAll(bool on)
    {
        paused = on;
        ApplyPause();
    }

    /// <summary>
    /// The ambient sounds held silent or let go again (<see cref="AudioService.AmbientsHeld"/>): the channels, and the ones
    /// started later, paused while held or paused.
    /// </summary>
    public bool Held
    {
        get => held;
        set
        {
            held = value;
            ApplyPause();
        }
    }

    void ApplyPause()
    {
        foreach (var r in channels.Values) output.SetPaused(r.Channel, paused || held);
    }

    /// <summary>
    /// <c>SoundEmitterManager::StopChannel</c> S 0056d180: stopped, its emitter silent, the record and the sound's entry erased.
    /// </summary>
    void StopChannel(int channel)
    {
        output.Stop(channel);
        if (channels.Remove(channel, out var record) && emitters.TryGetValue(record.EmitterKey, out var e)) e.Channel = -1;
        foreach (var (sound, c) in soundToChannel)
            if (c == channel) { soundToChannel.Remove(sound); break; }
    }
}
