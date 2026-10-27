using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The remains' serialisation (village-buildings.md §7): the savegame record (<c>Remains::Store</c> S 005640e0, its load
/// S 00563fc0) and the checksum part. The village writes the remains type and the building type before each (their property
/// ids in the save, their ids in the checksum).
/// </para>
/// </remarks>
public sealed partial class Remains
{
    /// <summary>
    /// <c>Remains::Store</c> S 005640e0 (<c>VillageRemains</c> v0): unique, the anchor, the burning ticks, the blocking
    /// (<c>Blocking</c> v1: set, the anchor, the size), <c>variantKey</c>.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("VillageRemains", 0);
        w.Unique(Id);
        w.Cell(Cell);
        w.Int32(BurnTicks);
        w.Section("Blocking", 1);
        w.Bool(true);
        w.Cell(Cell);
        w.Int32(Size);
        w.Int32(VariantKey);
    }

    /// <summary>
    /// The record of <see cref="Save"/> (S 00563fc0) into new remains of the stored types: <c>Blocking</c> v0 has the old size
    /// codes; the tribe from <c>variantKey</c>.
    /// </summary>
    internal static Remains Load(SaveReader r, RegistryEntry type, RegistryEntry? buildingType, Sadk.Engine.Registry.Registry registry)
    {
        r.Section("VillageRemains", 0);
        var rem = new Remains { Type = type, TypeId = type.Id, Owner = -1, BuildingType = buildingType };
        rem.Id = r.Unique();
        rem.Cell = r.Cell();
        rem.FinePos = rem.Cell.SampleVertex;
        rem.BurnTicks = r.Int32();
        int blocking = r.Section("Blocking", 0, 1);
        r.Bool();
        r.Cell();
        int size = r.Int32();
        rem.Size = blocking == 0 ? size switch { 0 => 7, 1 => 6, 2 => 4, 3 => 8, 4 => 16, _ => size } : size;
        rem.VariantKey = r.Int32();
        rem.Tribe = rem.VariantKey == -1 ? null : registry.TryGetById(BaseKinds.Tribe, rem.VariantKey, out var tribe) ? tribe : null;
        return rem;
    }

    /// <summary>
    /// The checksum part after the two type ids: id, anchor, burning ticks, size, <c>variantKey</c>.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w)
    {
        w.Int64(Id.Value);
        w.Int32(Cell.X);
        w.Int32(Cell.Y);
        w.Int32(BurnTicks);
        w.Int32(Size);
        w.Int32(VariantKey);
    }
}
