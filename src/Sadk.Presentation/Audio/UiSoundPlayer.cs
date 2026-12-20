using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// <c>ai::audio::UiSoundPlayer</c> (<c>SoundSystem +0x40</c>; audio.md §3.5): the interface's sounds (clicks, the message
/// list's notifications, dialogs, the lobby's minigames), non-positional, on the interface bus, never looping. Of several
/// sounds asked for in one frame only the one with the highest priority plays, and of equal priorities the first.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class UiSoundPlayer
{
    readonly SoundSystem owner;
    readonly ISoundOutput output;
    // +0x08: the channels started, in order
    readonly List<int> channels = new();

    internal UiSoundPlayer(SoundSystem owner, ISoundOutput output)
    {
        this.owner = owner;
        this.output = output;
    }

    /// <summary>
    /// <c>+0x04</c>: set by <c>Sound_Init</c>, cleared by <c>Sound_Shutdown</c>; <c>PlayUiSound</c> S 00569ee0 plays only while set.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// The channels listed.
    /// </summary>
    public IReadOnlyList<int> Listed => channels;

    /// <summary>
    /// <c>UiSoundPlayer::Play</c> S 0056f700: a channel started in this frame (FMOD position 0) whose record's priority is at least
    /// the new one's keeps its place and nothing plays; one of lower priority is stopped and unlisted. Then a random variant
    /// starts at the record's volume, its loop mode off.
    /// </summary>
    public void Play(int id)
    {
        if (!Enabled || owner.Library.Get(id) is not { } record) return;
        for (int i = 0; i < channels.Count;)
        {
            int c = channels[i];
            // only a fresh channel of a loaded sample counts (FindSampleEntryByChannel finds no stream)
            if (!output.IsFresh(c) || SampleRecordOf(c) is not { } other) { i++; continue; }
            if (other.Priority >= record.Priority) return;
            output.Stop(c);
            channels.RemoveAt(i);
            entries.Remove(c);
        }
        int entry = owner.PickRandomVariant(id);
        if (entry < 0) return;
        int channel = output.PlayEntry(entry, AudioBuses.Interface);
        if (channel == -1) return;
        channels.Add(channel);
        entries[channel] = entry;
        output.SetGain(channel, record.Volume / AudioMath.VolumeSteps);
        output.SetLoopOff(channel);
        output.SetPaused(channel, false);
        owner.NoteStarted(SoundPlayerKind.Interface, id, entry);
    }

    readonly Dictionary<int, int> entries = new();

    // SoundManager::FindSampleEntryByChannel S 005c6a00 (samples only, no streams) and FindPropertyBySoundId S 0056a190
    bool IsSample(int channel) => entries.TryGetValue(channel, out int entry) && entry < owner.Library.Entries.Count && !owner.Library.Entries[entry].Stream;

    SoundRecord? SampleRecordOf(int channel) => IsSample(channel) ? owner.Library.RecordOfEntry(entries[channel]) : null;

    /// <summary>
    /// <c>UiSoundPlayer::PruneChannels</c> S 0056f550, each frame: an ended channel is unlisted; a playing one stays listed only
    /// while its record is a GUI record (the channel itself plays on). [known] A playing channel whose
    /// <c>FindSampleEntryByChannel</c> S 005c6a00 is −1 (a stream: a music record played as an interface sound) is tested again
    /// without advancing (<c>JZ 0056f590</c> at 0056f5de), so the original's frame spins until the stream ends; here such a
    /// channel stays listed (a presentation-only deviation).
    /// </summary>
    internal void PruneChannels()
    {
        for (int i = 0; i < channels.Count;)
        {
            int c = channels[i];
            bool keep = output.IsPlaying(c) && (!IsSample(c) || SampleRecordOf(c)?.Type == Sadk.Engine.Content.SoundType.Gui);
            if (keep) { i++; continue; }
            channels.RemoveAt(i);
            entries.Remove(c);
        }
    }

    /// <summary>
    /// Every listed interface sound stops and the list empties.
    /// </summary>
    public void StopAll()
    {
        foreach (var c in channels) output.Stop(c);
        channels.Clear();
        entries.Clear();
    }
}
