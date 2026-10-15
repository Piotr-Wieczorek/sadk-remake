using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Logic;

/// <summary>
/// The order of every good-keyed map of the simulation: ascending good id compared as a <b>signed</b> 32-bit int, as
/// the original's tree lookups compare the keys (<c>Stock::GetCount</c> S 005399b0 through the find S 00546c70, the
/// good-flag map's find S 00562dd0, both with signed jumps; village-buildings.md §2.5). A good whose hash id has the top
/// bit set (<c>plank</c> 0xc5c945a3) therefore comes before <c>stone</c> (0x55e952d3).
/// <para>
/// The registry keeps that order at the freeze as <c>RegistryEntry.OriginalIdIndex</c> (goods without an original id,
/// which only mods define, follow all others in definition order), so the comparer reads only that index: it needs a
/// frozen registry.
/// </para>
/// </summary>
public sealed class GoodOrder : IComparer<RegistryEntry>
{
    /// <summary>
    /// The one instance; the comparer holds no state.
    /// </summary>
    public static GoodOrder Instance { get; } = new();

    GoodOrder() { }

    /// <summary>
    /// Compares two goods by their place in the signed-id order; null sorts first.
    /// </summary>
    public int Compare(RegistryEntry? x, RegistryEntry? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        return Position(x).CompareTo(Position(y));
    }

    /// <summary>
    /// The good's place in the signed-id order of its kind (<c>OriginalIdIndex</c>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The registry is not frozen, or the kind is not ordered by id.</exception>
    public static int Position(RegistryEntry good) =>
        good.OriginalIdIndex >= 0
            ? good.OriginalIdIndex
            : throw new InvalidOperationException(
                $"{good} has no place in the signed-id order: the registry is not frozen or its kind is not ordered by original id");

    /// <summary>
    /// How a good is hashed into the checksum: its original id as the original's stream writes it (a u32 good id,
    /// <c>Stock::StoreContents</c> S 00539910); a good a mod defined without an id writes -1 and then its key.
    /// </summary>
    public static void WriteId(ChecksumWriter w, RegistryEntry good)
    {
        if (good.OriginalId is int id) w.Int32(id);
        else
        {
            w.Int32(-1);
            w.String(good.Key);
        }
    }
}
