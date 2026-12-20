using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// Sounds that loop for as long as their owner wants them, at a volume it sets every frame (the remake's own; the original has no
/// such player): a map's weather (docs/remake/map-editor.md §3.3, renderer.md §11.3) plays its kind's sound at its strength. Each
/// loop is a record's random variant on the bus of the record's type, not positional, at the record's volume times the owner's
/// share, paused with the effects (<see cref="SoundSystem.PauseAll"/>) and stopped with everything (<see cref="SoundSystem.StopAll"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SoundLoops
{
    readonly SoundSystem system;
    readonly ISoundOutput output;
    readonly Dictionary<int, (int Channel, SoundRecord Record)> loops = new();
    int next = 1;
    bool paused;

    internal SoundLoops(SoundSystem system, ISoundOutput output)
    {
        this.system = system;
        this.output = output;
    }

    /// <summary>
    /// How many loops play.
    /// </summary>
    public int Count => loops.Count;

    /// <summary>
    /// Starts a record's loop at a share of its volume (0..1); returns its handle, or 0 when it does not play (sound off, an unknown
    /// record, a record without a file, no free channel).
    /// </summary>
    public int Start(int id, float share)
    {
        if (!system.Enabled || system.Library.Get(id) is not { } record) return 0;
        int entry = system.PickRandomVariant(id);
        if (entry < 0) return 0;
        int channel = output.PlayEntry(entry, AudioBuses.OfType(record.Type));
        if (channel == -1) return 0;
        int handle = next++;
        loops[handle] = (channel, record);
        output.SetGain(channel, Gain(record, share));
        output.SetPaused(channel, paused);
        system.NoteStarted(SoundPlayerKind.Loop, id, entry);
        return handle;
    }

    /// <summary>
    /// A loop's share of its record's volume (0..1).
    /// </summary>
    public void SetShare(int handle, float share)
    {
        if (loops.TryGetValue(handle, out var l)) output.SetGain(l.Channel, Gain(l.Record, share));
    }

    /// <summary>
    /// Whether a loop still plays (its channel was not taken away).
    /// </summary>
    public bool IsPlaying(int handle) => loops.TryGetValue(handle, out var l) && output.IsPlaying(l.Channel);

    /// <summary>
    /// Stops a loop.
    /// </summary>
    public void Stop(int handle)
    {
        if (loops.Remove(handle, out var l)) output.Stop(l.Channel);
    }

    internal void SetPausedAll(bool on)
    {
        paused = on;
        foreach (var (channel, _) in loops.Values) output.SetPaused(channel, on);
    }

    internal void StopAll()
    {
        foreach (var (channel, _) in loops.Values) output.Stop(channel);
        loops.Clear();
    }

    static float Gain(SoundRecord record, float share) => record.Volume / (float)AudioMath.VolumeSteps * Math.Clamp(share, 0f, 1f);
}
