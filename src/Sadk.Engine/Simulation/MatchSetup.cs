namespace Sadk.Engine.Simulation;

/// <summary>
/// What a world is built from besides the mod set: the seed of the simulation generator, the net tick length to start
/// with and the active player slots. Every machine of a match, and every replay of it, builds the same world from the
/// same setup (docs/remake/sim-boundary.md §2: the simulation is a function of initial state and command stream). The
/// map and the players' tribes, colours and teams come here with the world build.
/// </summary>
public sealed record MatchSetup
{
    /// <summary>
    /// The seed of <see cref="SimRandom"/>; the original's every new game uses <see cref="SimRandom.DefaultSeed"/>.
    /// </summary>
    public uint RandomSeed { get; init; } = SimRandom.DefaultSeed;

    /// <summary>
    /// Base logic ticks per net tick at the start: 1 offline, 4 in a network match (<c>StartUpNetwork</c> S 0040a9a0).
    /// </summary>
    public int NetTickLength { get; init; } = 1;

    /// <summary>
    /// The player indices that take part, ascending.
    /// </summary>
    public IReadOnlyList<int> Players { get; init; } = Array.Empty<int>();

    public void Write(SimBinaryWriter w)
    {
        w.UInt32(RandomSeed);
        w.VarInt(NetTickLength);
        w.VarUInt((ulong)Players.Count);
        foreach (var p in Players) w.VarInt(p);
    }

    public static MatchSetup Read(SimBinaryReader r)
    {
        uint seed = r.UInt32();
        int length = (int)r.VarInt();
        var players = new int[r.Count()];
        for (int i = 0; i < players.Length; i++) players[i] = (int)r.VarInt();
        return new MatchSetup { RandomSeed = seed, NetTickLength = length, Players = players };
    }

    public bool Equals(MatchSetup? other) =>
        other is not null && RandomSeed == other.RandomSeed && NetTickLength == other.NetTickLength && Players.SequenceEqual(other.Players);

    public override int GetHashCode() => HashCode.Combine(RandomSeed, NetTickLength, Players.Count);
}
