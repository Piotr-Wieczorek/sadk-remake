namespace Sadk.Engine.Simulation;

/// <summary>
/// The lockstep's check of one net tick (docs/remake/multiplayer.md §6): what every peer sends at each net tick and the command
/// log keeps, so peers and a replay find where two worlds part. It carries the simulation's random generator's state and the
/// unique id counter, which nearly every divergence moves at once, and the state hash of one part of the world
/// (<see cref="World.CheckParts"/>: the world's own values, then every system), the parts in turn by the net tick, so a whole
/// table of the parts' hashes passes every <c>N</c> net ticks for <c>N</c> parts (<see cref="World.ComputeNetTickCheck"/>).
/// <para>
/// It replaces the original's checksum (<c>nGame::System::ComputeChecksum</c> S 00784080: the generator, nine systems' records and
/// the id counter, written whole every net tick): the remake plays only with remakes (the maintainer, 2026-12-10), so it needs
/// neither the original's coverage nor its form, and the nine records were the largest cost of a tick on a late save.
/// </para>
/// </summary>
/// <param name="Random">the random generator's state (<see cref="SimRandom.State"/>)</param>
/// <param name="Ids">the unique id counter (<see cref="UniqueIds.Next"/>)</param>
/// <param name="Part">the part whose hash this is: its index in <see cref="World.CheckParts"/></param>
/// <param name="Hash">the part's state hash (<see cref="World.ComputePartHash"/>)</param>
[ModApi(Since = "0.3")]
public readonly record struct NetTickCheck(uint Random, ulong Ids, int Part, uint Hash)
{
    /// <summary>
    /// The check's bytes in the simulation's binary form: the generator's state, the counter, the part and the hash.
    /// </summary>
    public void Write(SimBinaryWriter w)
    {
        w.UInt32(Random);
        w.VarUInt(Ids);
        w.VarUInt((ulong)Part);
        w.UInt32(Hash);
    }

    /// <summary>
    /// A check as <see cref="Write"/> wrote it.
    /// </summary>
    public static NetTickCheck Read(SimBinaryReader r)
    {
        uint random = r.UInt32();
        ulong ids = r.VarUInt();
        ulong part = r.VarUInt();
        if (part > int.MaxValue) throw new InvalidDataException($"a check of part {part}");
        return new NetTickCheck(random, ids, (int)part, r.UInt32());
    }

    /// <summary>
    /// What differs between this check and <paramref name="other"/>, named (the part by its name in <paramref name="parts"/> when
    /// given, else by its number); null when they are equal. The generator and the counter come first: they move with nearly every
    /// divergence, while a part's hash shows only on its turn.
    /// </summary>
    public string? Difference(NetTickCheck other, IReadOnlyList<string>? parts = null)
    {
        if (this == other) return null;
        var found = new List<string>(3);
        if (Random != other.Random) found.Add($"the random generator ({Random:x8}, {other.Random:x8})");
        if (Ids != other.Ids) found.Add($"the unique id counter ({Ids}, {other.Ids})");
        if (Part != other.Part) found.Add($"the part in turn ({PartName(Part, parts)}, {PartName(other.Part, parts)})");
        else if (Hash != other.Hash) found.Add($"{PartName(Part, parts)} ({Hash:x8}, {other.Hash:x8})");
        return string.Join(", ", found);
    }

    /// <summary>
    /// What differs first between this check and <paramref name="other"/>, short, for a message: <c>random generator</c>,
    /// <c>unique id counter</c>, or the name of the part whose hash differs (by its name in <paramref name="parts"/> when given);
    /// null when they are equal.
    /// </summary>
    public string? FirstDifference(NetTickCheck other, IReadOnlyList<string>? parts = null)
    {
        if (Random != other.Random) return "random generator";
        if (Ids != other.Ids) return "unique id counter";
        if (Part != other.Part || Hash != other.Hash) return PartName(Part, parts);
        return null;
    }

    /// <summary>
    /// The name of a part: its entry in <paramref name="parts"/> when there is one, else <c>part n</c>.
    /// </summary>
    public static string PartName(int part, IReadOnlyList<string>? parts) =>
        parts is not null && part >= 0 && part < parts.Count ? parts[part] : $"part {part}";

    public override string ToString() => $"random {Random:x8}, ids {Ids}, part {Part} {Hash:x8}";
}
