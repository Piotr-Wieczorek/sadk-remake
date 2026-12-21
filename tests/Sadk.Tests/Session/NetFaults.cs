using System.Diagnostics;
using Sadk.Session.Net;

namespace Sadk.Tests.Session;

/// <summary>
/// The network soak (docs/development.md "Tests"): with <c>SADK_NET_SOAK=&lt;seed&gt;</c> the tests that drive a match over the UDP
/// link (<see cref="RejoinTests"/>, <see cref="NetSaveTests"/>) lose a share of their datagrams and stop one machine now and then
/// for a random while, shorter and longer than the disconnect timeout: the whole machine (its node deaf both ways, its ticks and
/// its session not run, as in a pause of the runtime) or its ticks alone (its node goes on, as in a long frame or a save). Without
/// the variable nothing is injected and the tests run as they are.
/// </summary>
sealed class NetFaults
{
    /// <summary>The soak's seed, null when no soak runs.</summary>
    public static readonly int? Seed = int.TryParse(Environment.GetEnvironmentVariable("SADK_NET_SOAK"), out int s) ? s : null;

    public static bool On => Seed is not null;

    /// <summary>The share of arriving datagrams each node drops in a soak, in percent.</summary>
    public const int LossPercent = 5;

    /// <summary>
    /// The ticks a soak's match runs on after its target without stops before it must be in step and in sync: whatever a stop
    /// left under way (a return, a resync) ends in them.
    /// </summary>
    public const int TailTicks = 80;

    /// <summary>The shortest and longest stop, in seconds.</summary>
    public const double ShortestStop = 0.2, LongestStop = 3.0;

    static int nodes;

    /// <summary>
    /// The options of one node: with its share of loss in a soak, each node by a seed of its own.
    /// </summary>
    public static UdpNodeOptions Node(UdpNodeOptions options) =>
        On ? options with { LossPercent = LossPercent, LossSeed = Seed!.Value * 7919 + Interlocked.Increment(ref nodes) } : options;

    readonly Random random = new(Seed ?? 0);
    readonly Stopwatch clock = Stopwatch.StartNew();
    double next = 0.3, until;
    int stopped = -1;
    bool deafened;
    UdpNode? node;

    /// <summary>The stops so far: whole machines and ticks alone.</summary>
    public int Stops { get; private set; }

    /// <summary>
    /// Whether peer <paramref name="index"/> (of <paramref name="count"/>; <paramref name="live"/> says which still run) runs now:
    /// false while it is the one stopped. A stop begins at a random time for a random live peer and ends by itself.
    /// </summary>
    public bool Runs(int index, int count, Func<int, bool> live, Func<int, UdpNode> nodeOf)
    {
        if (!On) return true;
        if (quiet) return true;
        double now = clock.Elapsed.TotalSeconds;
        if (stopped >= 0 && now >= until) End();
        if (stopped < 0 && now >= next)
        {
            int peer = random.Next(count);
            if (live(peer))
            {
                stopped = peer;
                until = now + ShortestStop + random.NextDouble() * (LongestStop - ShortestStop);
                Stops++;
                // a whole machine: nothing arrives or leaves; else only its ticks and its session stand
                if (random.Next(2) == 0 && nodeOf(peer) is { Layer.Deaf: false } n)
                {
                    node = n;
                    n.Layer.Deaf = deafened = true;
                    DeafStops++;
                }
                trace.Add($"{now,7:0.00} peer {peer} stops {(deafened ? "deaf" : "ticks")} for {until - now:0.00} s");
            }
            else next = now + 0.1;
        }
        return index != stopped;
    }

    void End()
    {
        trace.Add($"{clock.Elapsed.TotalSeconds,7:0.00} peer {stopped} runs again");
        if (deafened && node is not null) node.Layer.Deaf = false;
        deafened = false;
        node = null;
        stopped = -1;
        next = clock.Elapsed.TotalSeconds + 0.1 + random.NextDouble() * 0.9;
    }

    bool quiet;
    readonly List<string> trace = new();
    readonly Dictionary<NetSession, int> seen = new();

    /// <summary>
    /// Takes down, with the second of the run it was seen in, each notice peer <paramref name="name"/>'s session gave since the last
    /// call (the run calls it for every live peer each round, stopped or not; the first call only marks what came before the run):
    /// the log names when each happened beside the stops.
    /// </summary>
    public void Watch(string name, NetSession session)
    {
        if (!On) return;
        var notices = session.Notices;
        if (!seen.TryGetValue(session, out int from))
        {
            seen[session] = notices.Count;
            return;
        }
        if (notices.Count == from) return;
        double now = clock.Elapsed.TotalSeconds;
        for (int i = from; i < notices.Count; i++) trace.Add($"{now,7:0.00} {name}: {notices[i].Kind} {notices[i].Text}");
        seen[session] = notices.Count;
    }

    /// <summary>
    /// No more stops in this run (its quiet tail): one under way ends now.
    /// </summary>
    public void Quiet()
    {
        if (stopped >= 0) End();
        quiet = true;
    }

    /// <summary>
    /// Ends a stop that is under way (the end of a run: the machine runs again) and, in a soak with <c>SADK_NET_SOAK_LOG=&lt;file&gt;</c>,
    /// appends one line of what the run met: the stops, each peer's tick (and whether it hosts), returns (a player back with a host),
    /// resyncs and drops; for a match that did not get there (or every one with <c>SADK_NET_SOAK_TRACE=1</c>) the stops and the
    /// notices by the second.
    /// </summary>
    public void Finish(string test, IEnumerable<(string Name, int Tick, NetSession Session)> peers, bool reached)
    {
        if (stopped >= 0) End();
        if (!On || Environment.GetEnvironmentVariable("SADK_NET_SOAK_LOG") is not { Length: > 0 } file) return;
        var each = peers.Select(p =>
        {
            var notices = p.Session.Notices;
            int returns = notices.Count(n => n.Kind == SessionNoticeKind.Reconnected && !p.Session.IsHost);
            int dropped = notices.Count(n => n.Kind == SessionNoticeKind.PlayerDropped);
            return $"{p.Name}@{p.Tick}{(p.Session.IsHost ? " hosts" : "")} back {returns} resyncs {p.Session.Resyncs} dropped {dropped}";
        });
        var line = $"{test} seed {Seed} {(reached ? "reached" : "STALLED")} stops {Stops} (deaf {DeafStops}): {string.Join("; ", each)}{Environment.NewLine}";
        // a match that did not get there: the stops and every peer's notices by the second, for the reason
        foreach (var p in peers) Watch(p.Name, p.Session);
        if (!reached || Environment.GetEnvironmentVariable("SADK_NET_SOAK_TRACE") == "1")
            line += string.Concat(trace.Select(t => $"    {t}{Environment.NewLine}"));
        lock (LogLock) File.AppendAllText(file, line);
    }

    static readonly object LogLock = new();

    /// <summary>The stops of a whole machine (its node deaf).</summary>
    public int DeafStops { get; private set; }
}
