using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// The events of one net tick (the original's <c>TickPackage</c>, network-session.md §2.6, §3.2): on the wire the header
/// <c>"2S"</c>, the net tick, <c>"8K"</c> (<c>TickPackage::WriteHeader</c> S 00412b40), then the events back to back, with
/// no count and no delimiter between the players' blocks. A package counts the blocks appended to it and the net ids that
/// contributed them.
/// </summary>
public sealed class TickPackage
{
    /// <summary>The first magic, bytes <c>32 53</c>.</summary>
    public const ushort Magic1 = 0x5332;
    /// <summary>The second magic, bytes <c>38 4b</c>.</summary>
    public const ushort Magic2 = 0x4b38;
    public const int HeaderBytes = 8;

    readonly MemoryStream events = new();
    readonly List<uint> contributors = new();

    public TickPackage(int tick) => Tick = tick;

    public int Tick { get; }

    /// <summary>
    /// The blocks appended (<c>TickPackage +0x1c</c>).
    /// </summary>
    public int BlockCount { get; private set; }

    /// <summary>
    /// The net ids that appended a block, in order (<c>TickPackage +0x20</c>; <c>AddPlayer</c> S 00412e20 skips
    /// <see cref="NetIds.None"/> and repeats).
    /// </summary>
    public IReadOnlyList<uint> Contributors => contributors;

    /// <summary>
    /// <c>TickPackage::HasPlayer</c>: a block of this net id is in.
    /// </summary>
    public bool HasPlayer(uint netId) => contributors.Contains(netId);

    /// <summary>
    /// The events without the header.
    /// </summary>
    public int EventBytes => (int)events.Length;

    /// <summary>
    /// Appends one event's bytes (<c>TickPackage::AddEvent</c>): to the outgoing package.
    /// </summary>
    public void AddEvent(ReadOnlySpan<byte> e)
    {
        events.Write(e);
    }

    /// <summary>
    /// <c>TickPackage::AppendEvents</c> S 00412e80: appends a block whose header carries this tick, without its header, and
    /// records the contributor. A block of another tick is refused. The remake also refuses a second block of the same
    /// contributor (§9 hardening).
    /// </summary>
    public bool AppendBlock(ReadOnlySpan<byte> block, uint contributor)
    {
        if (!IsPackage(block, out int tick) || tick != Tick) return false;
        if (contributor != NetIds.None && contributors.Contains(contributor)) return false;
        events.Write(block[HeaderBytes..]);
        BlockCount++;
        if (contributor != NetIds.None) contributors.Add(contributor);
        return true;
    }

    /// <summary>
    /// The remake's: the blocks of contributor <paramref name="from"/> count as <paramref name="to"/>'s (a player who comes back on a
    /// new connection has a new net id, docs/remake/multiplayer.md §5). The bytes stay as they are; when <paramref name="to"/> has a
    /// block already, <paramref name="from"/> is only forgotten.
    /// </summary>
    public void Rebind(uint from, uint to)
    {
        int i = contributors.IndexOf(from);
        if (i < 0 || from == to || to == NetIds.None) return;
        if (contributors.Contains(to)) contributors.RemoveAt(i);
        else contributors[i] = to;
    }

    /// <summary>
    /// The package as sent: the header and the events.
    /// </summary>
    public byte[] ToBytes()
    {
        var data = new byte[HeaderBytes + EventBytes];
        WriteHeader(data, Tick);
        events.GetBuffer().AsSpan(0, EventBytes).CopyTo(data.AsSpan(HeaderBytes));
        return data;
    }

    /// <summary>
    /// The events without the header.
    /// </summary>
    public byte[] Events() => events.ToArray();

    // The package only appends. A reader sees exactly the bytes present when it opened.
    internal SimBinaryReader OpenEvents() => new(events.GetBuffer(), 0, EventBytes);

    static void WriteHeader(Span<byte> data, int tick)
    {
        BitConverter.TryWriteBytes(data[0..2], Magic1);
        BitConverter.TryWriteBytes(data[2..6], tick);
        BitConverter.TryWriteBytes(data[6..8], Magic2);
    }

    /// <summary>
    /// <c>NComm_IsS28KPacket</c> S 00412b90: at least eight bytes with both magics; the header's tick.
    /// </summary>
    public static bool IsPackage(ReadOnlySpan<byte> data, out int tick)
    {
        tick = 0;
        if (data.Length < HeaderBytes) return false;
        if (BitConverter.ToUInt16(data[0..2]) != Magic1 || BitConverter.ToUInt16(data[6..8]) != Magic2) return false;
        tick = BitConverter.ToInt32(data[2..6]);
        return true;
    }
}

/// <summary>
/// The packages of several net ticks (the original's <c>TickPackageList</c>): <c>FindOrCreate</c> S 00412a10,
/// <c>EraseOlderThan</c> S 004128e0, <c>AddReceived</c> S 00412ae0.
/// </summary>
public sealed class TickPackageList
{
    readonly SortedDictionary<int, TickPackage> packages = new();

    public TickPackage? Find(int tick) => packages.GetValueOrDefault(tick);

    public TickPackage FindOrCreate(int tick)
    {
        if (!packages.TryGetValue(tick, out var p)) packages[tick] = p = new TickPackage(tick);
        return p;
    }

    /// <summary>
    /// <c>AddReceived</c> S 00412ae0: a message that is a package goes to the package of its header's tick (made if missing);
    /// anything else is dropped.
    /// </summary>
    public bool AddReceived(ReadOnlySpan<byte> data, uint contributor)
    {
        if (!TickPackage.IsPackage(data, out int tick)) return false;
        return FindOrCreate(tick).AppendBlock(data, contributor);
    }

    /// <summary>
    /// <see cref="TickPackage.Rebind"/> in every package.
    /// </summary>
    public void Rebind(uint from, uint to)
    {
        foreach (var p in packages.Values) p.Rebind(from, to);
    }

    public void EraseOlderThan(int tick)
    {
        foreach (var t in packages.Keys.Where(t => t < tick).ToList()) packages.Remove(t);
    }

    public void Clear() => packages.Clear();

    public int Count => packages.Count;
}

/// <summary>
/// One check that arrived: a player's (by GUID) check of a net tick (<see cref="NetTickCheck"/>).
/// </summary>
public readonly record struct ChecksumEntry(int Tick, NetGuid Guid, uint NetId, NetTickCheck Checksum);

/// <summary>
/// The received checksums (the original's <c>ChecksumLog</c>, manager +0xc4, network-session.md §3.7; logic-core.md §3.6):
/// a history and the latest checksum per player.
/// </summary>
public sealed class ChecksumLog
{
    readonly List<ChecksumEntry> history = new();
    readonly List<ChecksumEntry> latest = new();

    public IReadOnlyList<ChecksumEntry> Latest => latest;

    /// <summary>
    /// <c>ChecksumLog::Add</c> S 00416030: a repeat of (tick, GUID) is dropped; the history takes it; the player's latest
    /// entry is replaced by a higher tick, a new player's appended. The caller skips players who left.
    /// </summary>
    public void Add(ChecksumEntry entry)
    {
        if (history.Any(h => h.Tick == entry.Tick && h.Guid == entry.Guid)) return;
        history.Add(entry);
        int i = latest.FindIndex(l => l.Guid == entry.Guid);
        if (i < 0) latest.Add(entry);
        else if (entry.Tick > latest[i].Tick) latest[i] = entry;
    }

    /// <summary>
    /// <c>ChecksumLog::RemoveByGuid</c>: a player who left.
    /// </summary>
    public void RemoveByGuid(NetGuid guid)
    {
        history.RemoveAll(h => h.Guid == guid);
        latest.RemoveAll(h => h.Guid == guid);
    }

    /// <summary>
    /// <c>ChecksumLog::PruneBefore</c> S 00415740: the history older than the tick.
    /// </summary>
    public void PruneBefore(int tick) => history.RemoveAll(h => h.Tick < tick);

    public void Clear()
    {
        history.Clear();
        latest.Clear();
    }

    /// <summary>
    /// <c>ChecksumLog::VerifyLatest</c> S 00415a60: with nobody expected in sync; else the latest entries must be exactly the
    /// expected number, all of the first one's tick and check. The findings are the original's text keys joined with
    /// <c>" - "</c>; a check that differs names what differs (<see cref="NetTickCheck.Difference"/>, the part by its name in
    /// <paramref name="parts"/>), where the original's names only the two checksums.
    /// </summary>
    public bool VerifyLatest(int expected, out string report, IReadOnlyList<string>? parts = null)
    {
        report = "";
        if (expected == 0) return true;
        if (latest.Count == 0) { report = "!NetworkBasics/ErrorChecksumNoInList"; return false; }
        if (expected > latest.Count) { report = $"!NetworkBasics/ErrorChecksumNotAllReceived ({latest.Count} of {expected})"; return false; }
        if (expected < latest.Count) { report = $"!NetworkBasics/ErrorChecksumTooMuchReceived ({latest.Count} for {expected})"; return false; }
        var findings = new List<string>();
        var first = latest[0];
        foreach (var e in latest.Skip(1))
        {
            if (e.Tick != first.Tick) findings.Add($"!NetworkBasics/ErrorChecksumTimeDiffers ({e.Guid} net tick {e.Tick}, {first.Guid} net tick {first.Tick})");
            if (e.Checksum != first.Checksum)
                findings.Add($"!NetworkBasics/ErrorChecksumSumDiffers ({e.Guid}, {first.Guid} at net tick {first.Tick}: {e.Checksum.Difference(first.Checksum, parts)})");
        }
        report = string.Join(" - ", findings);
        return findings.Count == 0;
    }
}
