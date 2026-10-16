using Sadk.Engine.Simulation;

namespace Sadk.Headless;

/// <summary>
/// The players' message lists of a scripted <c>world</c> session, kept as the match's message list keeps the local player's
/// (core.game's <c>MessageStore</c>; players-victory.md §2.7, §3.9): a post with <see cref="MessagePosted.Refresh"/> resets the
/// time of the first listed message, oldest first, that <see cref="MessagePosted.Refreshes"/> accepts
/// (<c>NPlayer::Messages::FindMatchingWithArg</c> S 005c1e40, <c>Timer_ResetTo600AndRegister</c> S 005c0230); any other post
/// is added with 600 s (<c>NPlayer::Message::ctor_WithPosition</c> S 005c0740). Each tick takes the tick's simulated time off
/// every message and removes those at ≤ 0 (<c>Messages::RemoveExpired</c> S 005c1c10, which the original's message list polls
/// once a second). Unlike the match it keeps every player's list, and nothing is removed by a right click.
/// </summary>
sealed class MessageTally
{
    /// <summary>
    /// A new or refreshed message's time (600.0, <c>0x44160000</c> in S 005c0740 and S 005c0230).
    /// </summary>
    public const float Lifetime = 600f;

    sealed class Listed(MessagePosted post)
    {
        public MessagePosted Post { get; } = post;

        public float TimeRemaining { get; set; } = Lifetime;
    }

    readonly List<Listed> listed = new();
    readonly SortedDictionary<string, (int Posted, int Added)> byKey = new(StringComparer.Ordinal);

    /// <summary>
    /// The simulated seconds of one tick (the session clock's tick interval).
    /// </summary>
    public double TickSeconds { get; set; } = 0.1;

    /// <summary>
    /// One tick: every listed message's time falls by <see cref="TickSeconds"/>, the run-out ones go.
    /// </summary>
    public void Tick()
    {
        foreach (var l in listed) l.TimeRemaining -= (float)TickSeconds;
        listed.RemoveAll(l => !(l.TimeRemaining > 0f));
    }

    /// <summary>
    /// Takes a post: the listed message it refreshes (whose cell the line names), or null when it was added.
    /// </summary>
    public MessagePosted? Note(MessagePosted m)
    {
        var counts = byKey.GetValueOrDefault(m.MessageKey);
        counts.Posted++;
        if (m.Refresh)
            foreach (var l in listed)
                if (l.Post.Player == m.Player && m.Refreshes(l.Post.Type, l.Post.MessageKey, Arg(l.Post), l.Post.Cell))
                {
                    l.TimeRemaining = Lifetime;
                    byKey[m.MessageKey] = counts;
                    return l.Post;
                }
        counts.Added++;
        byKey[m.MessageKey] = counts;
        listed.Add(new Listed(m));
        return null;
    }

    /// <summary>
    /// Per text key: the posts and the messages they added.
    /// </summary>
    public IEnumerable<(string Key, int Posted, int Added)> Counts => byKey.Select(kv => (kv.Key, kv.Value.Posted, kv.Value.Added));

    static string Arg(MessagePosted m) => m.Args.Count > 0 ? m.Args[0] : "";
}
