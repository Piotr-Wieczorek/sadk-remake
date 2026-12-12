namespace Sadk.Engine.Simulation;

/// <summary>
/// The simulation's random generator (docs/remake/sim-boundary.md §8; logic-core.md §2.2, §3.3): the original's one
/// global <c>ai::math::RandomGenerator</c> of the logic, Park-Miller "minimal standard" (multiplier 16807, modulus 2^31 − 1)
/// in Carta's overflow-free form (<c>Rng_ParkMillerNext</c> S 006ec350). Every simulation draw comes from it, in the
/// original's order; presentation code never draws from it (it reaches the world only through <c>IWorldView</c>, which does
/// not offer it), and has random streams of its own.
/// <para>
/// <see cref="Draws"/> counts the draws for the random fence (sim-boundary.md §10): the count at the end of a tick must
/// equal the count at the start of the next, unless a command ran in between.
/// </para>
/// </summary>
[ModApi]
public sealed class SimRandom
{
    /// <summary>
    /// The seed of every new game: the logic generator's static initialiser (S 007c07d0) constructs it with 0x5432ACE0,
    /// which the bit balancing of <see cref="BalanceSeed"/> leaves as it is; the lobby's <c>GameSeed</c> does not seed it
    /// (logic-core.md §3.3).
    /// </summary>
    public static uint DefaultSeed => 0x5432ACE0;

    // ai::math::RandomGenerator::SetSeed S 006ec2a0, bit-order table S 007fd528
    static readonly int[] SeedBitOrder =
        { 12, 23, 10, 25, 8, 27, 6, 29, 4, 30, 1, 22, 9, 13, 21, 0, 17, 26, 5, 15, 18, 28, 11, 2, 14, 3, 24, 7, 19, 16, 20, 31 };

    /// <summary>
    /// The current state, 1..0x7fffffff.
    /// </summary>
    public uint State { get; private set; }

    /// <summary>
    /// The (balanced) seed, kept beside the state as the original saves and hashes both.
    /// </summary>
    public uint Seed { get; private set; }

    /// <summary>
    /// Values drawn since the generator was made or loaded.
    /// </summary>
    public long Draws { get; private set; }

    /// <summary>
    /// A generator constructed with <c>seed</c> (balanced as <c>SetSeed</c> does) and set up for a new world as
    /// <c>LogicRandom_SetUp</c> S 00538980 does: the state is the seed's low 31 bits, or 1 when they are 0.
    /// </summary>
    public SimRandom(uint seed)
    {
        Seed = BalanceSeed(seed);
        State = (Seed & 0x7FFFFFFF) != 0 ? Seed & 0x7FFFFFFF : 1;
    }

    /// <summary>
    /// <c>SetSeed</c> S 006ec2a0: the low 31 bits, with bits set from the bit-order table while fewer than 8 are set and
    /// cleared while more than 24 are.
    /// </summary>
    public static uint BalanceSeed(uint seed)
    {
        uint s = seed & 0x7FFFFFFF;
        int bits = System.Numerics.BitOperations.PopCount(s);
        if (bits < 8) for (int i = 0; i < 8 - bits; i++) s |= 1u << SeedBitOrder[i];
        if (bits > 24) for (int i = 0; i < 32 - bits; i++) s &= ~(1u << SeedBitOrder[i]);
        return s & 0x7FFFFFFF;
    }

    /// <summary>
    /// The next value, 1..0x7ffffffe (<c>LogicRandom_Next</c> S 005389b0).
    /// </summary>
    public uint Next()
    {
        uint st = State;
        uint hi = (st >> 16) * 16807;
        uint lo = (st & 0xFFFF) * 16807 + ((hi & 0x7FFF) << 16);
        if (lo > 0x7FFFFFFF) lo = (lo & 0x7FFFFFFF) + 1;
        lo += hi >> 15;
        if (lo > 0x7FFFFFFF) lo = (lo & 0x7FFFFFFF) + 1;
        State = lo;
        Draws++;
        return lo;
    }

    /// <summary>
    /// <c>Next() % n</c> with an unsigned modulo and no rejection step, as the original's callers reduce the value
    /// (logic-core.md §3.3: the modulo bias is part of the behaviour).
    /// </summary>
    public uint Next(uint n) => n == 0 ? throw new ArgumentOutOfRangeException(nameof(n), "a range of 0 values") : Next() % n;

    /// <summary>
    /// What the original hashes (<c>LogicRandom_Checksum</c> S 00538a00): the state, then the seed.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.UInt32(State);
        w.UInt32(Seed);
    }

    public void Write(SimBinaryWriter w)
    {
        w.UInt32(State);
        w.UInt32(Seed);
    }

    /// <summary>
    /// Restores state and seed, so a loaded game continues the exact sequence (<c>LogicRandom_Load</c> S 00538a20).
    /// </summary>
    public void Read(SimBinaryReader r)
    {
        State = r.UInt32();
        Seed = r.UInt32();
        Draws = 0;
    }
}

/// <summary>
/// The 64-bit counter of the simulation's unique ids (<c>NLogic::Unique::AssignNew</c> S 005386c0; logic-core.md §2.3): every
/// object that gets an id takes the counter's value, and the counter goes up by one. It is 0 for an empty world and a
/// world built from a map takes the map's stored counter (<c>LogicId_LoadGlobal</c> from <c>NLogic::System::Load</c>
/// S 00527d60; the global S 00889ad0 has no other writers than <c>AssignNew</c> and the reset at <c>Shutdown</c>). It is saved
/// and part of the checksum; the order of the draws is simulation state. Presentation code never takes an id (the id
/// fence, sim-boundary.md §10).
/// </summary>
[ModApi]
public sealed class UniqueIds
{
    /// <summary>
    /// The id the next object gets.
    /// </summary>
    public ulong Next { get; private set; }

    /// <summary>
    /// A new id.
    /// </summary>
    public ulong Assign() => Next++;

    /// <summary>
    /// A new id as an entity's identity.
    /// </summary>
    public EntityId NewId() => new(unchecked((long)Assign()));

    // the counter of the ids taken inside ForSetUp, and whether one runs
    ulong setUp = 1UL << 62;
    bool inSetUp;

    /// <summary>
    /// Runs <paramref name="make"/> with ids of a range of their own (from 2^62 on) and leaves the counter as it was: for what the
    /// map editor shows on a map but the map's <c>.s2m</c> does not hold, the objects of its sections
    /// (docs/remake/map-editor.md §6), so the counter it stores and the ids of everything else are as without them. A match that
    /// makes these objects takes ids as for any other.
    /// </summary>
    [ModApi(Since = "0.3")]
    public T ForSetUp<T>(Func<T> make)
    {
        if (inSetUp) return make();
        inSetUp = true;
        (Next, setUp) = (setUp, Next);
        try { return make(); }
        finally
        {
            (Next, setUp) = (setUp, Next);
            inSetUp = false;
        }
    }

    /// <summary>
    /// Sets the counter as a loaded world part does (<c>LogicId_LoadGlobal</c>).
    /// </summary>
    internal void Load(ulong next) => Next = next;

    /// <summary>
    /// <c>LogicId_StoreGlobal</c> S 00538760: the counter as 8 bytes.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w) => w.UInt64(Next);

    public void Write(SimBinaryWriter w) => w.UInt64(Next);

    public void Read(SimBinaryReader r) => Next = r.UInt64();
}

/// <summary>
/// The identity of a simulation object (docs/remake/sim-boundary.md §5.1): the original's 64-bit unique id
/// (<c>NLogic::Unique</c>, logic-core.md §2.3), taken from <see cref="UniqueIds"/> or, for objects stored in a map, the id the
/// map stores. The invalid id is all ones (the default constructor S 005370f0); an id whose high dword is negative counts
/// as none (object layers, map-resources.md §2.3). Ids compare as signed 64-bit numbers, as <c>NLogic::Unique::Less</c>
/// S 005370b0 orders the original's containers (high dword signed, low dword unsigned).
/// </summary>
[ModApi]
public readonly record struct EntityId(long Value) : IComparable<EntityId>
{
    /// <summary>
    /// No entity: all bits set.
    /// </summary>
    public static EntityId None => new(-1);

    /// <summary>
    /// The id names an entity: its high dword is not negative.
    /// </summary>
    public bool IsValid => Value >= 0;

    public int CompareTo(EntityId other) => Value.CompareTo(other.Value);

    public static bool operator <(EntityId a, EntityId b) => a.Value < b.Value;
    public static bool operator >(EntityId a, EntityId b) => a.Value > b.Value;
    public static bool operator <=(EntityId a, EntityId b) => a.Value <= b.Value;
    public static bool operator >=(EntityId a, EntityId b) => a.Value >= b.Value;

    public override string ToString() => IsValid ? Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none";
}
