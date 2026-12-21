using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// The mixer's channel table: at most <see cref="Capacity"/> channels at once (<c>FSOUND_Init(44100, 32, 0)</c> in
/// <c>Sound_Init</c> S 0056b310), each a handle with what plays on it. A channel whose sound ended is free again, as FMOD frees
/// it the moment its sound ends: the players never stop an ended interface sound (<c>UiSoundPlayer::PruneChannels</c>
/// S 0056f550 only unlists it), and a handle asked about after its end reports "not playing" (<c>Sound_IsChannelPlaying</c>).
/// <see cref="Open"/> therefore frees the ended channels before it refuses one; the owner frees them once a frame too
/// (<see cref="FreeEnded"/>).
/// </summary>
/// <typeparam name="T">what the mixer keeps per channel (its player)</typeparam>
[ModApi(Since = "0.4")]
public sealed class MixerChannels<T> where T : class
{
    readonly Dictionary<int, Slot> slots = new();
    int next = 1;

    sealed class Slot(T value)
    {
        public T Value { get; } = value;
        public bool Ended { get; set; }
    }

    /// <param name="capacity">the channels at most (<see cref="GodotSoundOutput.MaxChannels"/>)</param>
    /// <param name="free">gives a channel's player back (stopped), when it is stopped or its end frees it</param>
    public MixerChannels(int capacity, Action<T> free)
    {
        Capacity = capacity;
        Free = free;
    }

    /// <summary>
    /// The channels at most.
    /// </summary>
    public int Capacity { get; }

    Action<T> Free { get; }

    /// <summary>
    /// The channels held (ended ones not yet freed included).
    /// </summary>
    public int Count => slots.Count;

    /// <summary>
    /// The channels held, by handle.
    /// </summary>
    public IEnumerable<(int Id, T Value)> All => slots.Select(s => (s.Key, s.Value.Value));

    /// <summary>
    /// A new channel for <paramref name="value"/>: its handle, or −1 when every channel plays (the ended ones are freed first).
    /// <paramref name="refused"/> is told the count when one is refused.
    /// </summary>
    public int Open(T value, Action<int>? refused = null)
    {
        if (slots.Count >= Capacity) FreeEnded();
        if (slots.Count >= Capacity)
        {
            refused?.Invoke(slots.Count);
            return -1;
        }
        int id = next++;
        slots[id] = new Slot(value);
        return id;
    }

    /// <summary>
    /// The value of a channel that is held.
    /// </summary>
    public bool TryGet(int id, out T value)
    {
        if (slots.TryGetValue(id, out var s)) { value = s.Value; return true; }
        value = null!;
        return false;
    }

    /// <summary>
    /// The channel's sound ended (its player's <c>finished</c>).
    /// </summary>
    public void MarkEnded(int id)
    {
        if (slots.TryGetValue(id, out var s)) s.Ended = true;
    }

    /// <summary>
    /// The channel is held and its sound has not ended (<c>Sound_IsChannelPlaying</c>); an unknown or freed handle is not.
    /// </summary>
    public bool IsPlaying(int id) => slots.TryGetValue(id, out var s) && !s.Ended;

    /// <summary>
    /// Stops a channel (<c>SoundManager::StopChannel</c>): its player is given back; nothing for an unknown handle.
    /// </summary>
    public bool Stop(int id)
    {
        if (!slots.Remove(id, out var s)) return false;
        Free(s.Value);
        return true;
    }

    /// <summary>
    /// Every channel whose sound ended is freed, as FMOD frees it.
    /// </summary>
    public int FreeEnded()
    {
        // Stop calls the owner's free callback, which may change the table or re-enter FreeEnded.
        Span<int> ended = slots.Count <= 64 ? stackalloc int[slots.Count] : new int[slots.Count];
        int count = 0;
        foreach (var (id, slot) in slots)
            if (slot.Ended) ended[count++] = id;
        int n = 0;
        foreach (int id in ended[..count])
            if (Stop(id)) n++;
        return n;
    }
}
