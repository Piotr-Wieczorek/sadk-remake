using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// <c>NAI::Building</c> (0x90, ctor S 005968a0; ai-player.md §2.4): one own village building. Its Unique is the village
/// building's (<c>Building::Init</c> S 00596ba0 copies it, no id is drawn).
/// </summary>
/// <remarks>
/// <para>
/// The computer player's own objects (ai-player.md §2.4): the mirror of a village building, one unit of output of a product
/// slot, a wanted producer, a harbour. Cross references are object references here; the original keeps Unique references and
/// resolves them in PostLoad (§7), and the state writers below write those Uniques (−1 for none).
/// </para>
/// </remarks>
public sealed class AiBuilding
{
    /// <summary>
    /// +0x10: the village building's id.
    /// </summary>
    public EntityId Id { get; init; }

    /// <summary>
    /// +0x20: the village building (cleared by <c>Shutdown</c>).
    /// </summary>
    public Building? Village { get; internal set; }

    /// <summary>
    /// +0x48: the AI cell it is filed in.
    /// </summary>
    public AiCell? Cell { get; internal set; }

    /// <summary>
    /// +0x68: the needs attached to it (its inputs, its planting good).
    /// </summary>
    public List<AiNeed> Needs { get; } = new();

    /// <summary>
    /// +0x7c: its productions.
    /// </summary>
    public List<AiProduction> Productions { get; } = new();

    /// <summary>
    /// +0x08.
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x40..+0x45, set once and never cleared (<c>UpdateTypeFlags</c> S 00596700): military, depot, consumer (a planter
    /// without a slot-0 product), casern, working mode 9, mine (size 8, working mode 6).
    /// </summary>
    public bool IsMilitary, IsDepot, IsConsumer, IsCasern, IsKind9, IsMine;

    public override string ToString() => $"ai building {Id.Value}";
}

/// <summary>
/// <c>NAI::Production</c> (0x80, ctor S 00597560): one unit of output of an own building's product slot; a fresh Unique.
/// </summary>
public sealed class AiProduction
{
    public EntityId Id { get; init; }

    /// <summary>
    /// +0x18: the produced good.
    /// </summary>
    public int GoodId { get; init; }

    /// <summary>
    /// +0x20.
    /// </summary>
    public AiCell? Cell { get; internal set; }

    /// <summary>
    /// +0x40.
    /// </summary>
    public AiBuilding? Building { get; internal set; }

    /// <summary>
    /// +0x60: the need it serves.
    /// </summary>
    public AiNeed? ServedNeed { get; internal set; }

    public bool Active { get; internal set; }
}

/// <summary>
/// <c>NAI::Need</c> (0xd8, <c>ctor_ForType</c> S 00597010): "one more producer of a good is wanted"; a fresh Unique.
/// </summary>
public sealed class AiNeed
{
    public EntityId Id { get; init; }

    /// <summary>
    /// +0x20: the wanted good.
    /// </summary>
    public int GoodId { get; init; }

    /// <summary>
    /// +0x28: the cell it is placed in (null: not placed).
    /// </summary>
    public AiCell? Cell { get; internal set; }

    /// <summary>
    /// +0x48: the production that satisfies it.
    /// </summary>
    public AiProduction? Production { get; internal set; }

    /// <summary>
    /// +0x68: the building it is attached to (the consumer that wants the good).
    /// </summary>
    public AiBuilding? Building { get; internal set; }

    /// <summary>
    /// +0x88: the claimed resource cell (4 x 4), (−1, −1) for none.
    /// </summary>
    public GridPos ResourcePos { get; internal set; } = GridPos.None;

    /// <summary>
    /// +0x94: queued with the ResourceSystem (§3.8).
    /// </summary>
    public bool PlacementPending { get; internal set; }

    /// <summary>
    /// +0x95 <c>GoodProperty.enableDeposits</c> and +0x96 <c>enableFields</c>, copied by the constructor and not saved.
    /// </summary>
    public bool EnableDeposits { get; init; }

    /// <inheritdoc cref="EnableDeposits"/>
    public bool EnableFields { get; init; }

    /// <summary>
    /// +0x98 / +0xb8: the member need of a group need and the group need of a member.
    /// </summary>
    public AiNeed? Child { get; internal set; }

    /// <inheritdoc cref="Child"/>
    public AiNeed? Parent { get; internal set; }

    /// <summary>
    /// +0x0c.
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// A need bound to a resource (§3.4 step 3): its good has deposits or fields.
    /// </summary>
    public bool IsResourceBound => EnableDeposits || EnableFields;

    public override string ToString() => $"need {Id.Value} for {(uint)GoodId:x8}";
}

/// <summary>
/// <c>NAI::Harbor</c> (ai-player.md §7): an own harbour flag the AI knows.
/// </summary>
public sealed class AiHarbor
{
    public EntityId Id { get; init; }

    /// <summary>
    /// The harbour flag.
    /// </summary>
    public EntityId Flag { get; init; }

    public MapPos Cell { get; init; }

    public AiCell? AiCell { get; internal set; }

    public int ExitCount { get; internal set; }

    public int ContinentId { get; internal set; } = -1;
}

/// <summary>
/// The shared state writers (ai-player.md §7, "Encodings of the shared value types"): a reference is the Unique of its target
/// or −1, a position its two ints.
/// </summary>
public static class AiState
{
    public static void Ref(ChecksumWriter w, EntityId? id) => w.Int64(id?.Value ?? -1);

    public static void Pos(ChecksumWriter w, MapPos p)
    {
        w.Int32(p.X);
        w.Int32(p.Y);
    }

    public static void Pos(ChecksumWriter w, GridPos p)
    {
        w.Int32(p.X);
        w.Int32(p.Y);
    }
}
