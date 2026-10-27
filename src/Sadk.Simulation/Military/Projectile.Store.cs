using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <remarks>
/// <para>
/// The projectile's serialisation (military.md §7), in one place: the save record (<c>MilitaryProjectile::Store</c>
/// S 00572e50), its load and the checksum part (<c>StoreUntagged</c> S 00572f40), in the same field order.
/// </para>
/// </remarks>
public sealed partial class Projectile
{
    /// <summary>
    /// <c>MilitaryProjectile::Store</c> S 00572e50: tag <c>Military Projectile</c> v1, unique, i32 type, u32 flight ticks, u32
    /// elapsed ticks, the target (<c>StoreAsTarget</c> S 005730a0: the tag <c>Military Projectile Target</c> v0 before the owner
    /// record), the source, i32 damage.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Military Projectile", 1);
        w.Unique(Id);
        w.Int32(Type);
        w.UInt32(unchecked((uint)FlightTicks));
        w.UInt32(unchecked((uint)ElapsedTicks));
        w.Section("Military Projectile Target", 0);
        Target.Save(w);
        Source.Save(w);
        w.Int32(Damage);
    }

    /// <summary>
    /// The load of <see cref="Save"/>: a projectile with the stored id and fields.
    /// </summary>
    internal static Projectile Load(SaveReader r)
    {
        r.Section("Military Projectile", 1);
        var p = new Projectile(r.Unique())
        {
            Type = r.Int32(),
            FlightTicks = unchecked((int)r.UInt32()),
            ElapsedTicks = unchecked((int)r.UInt32()),
        };
        r.Section("Military Projectile Target", 0);
        p.Target.Load(r);
        p.Source.Load(r);
        p.Damage = r.Int32();
        return p;
    }

    /// <summary>
    /// <c>MilitaryProjectile::StoreUntagged</c> S 00572f40: the global id counter, type, flight, elapsed, target, source, damage.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w, ulong next)
    {
        w.UInt64(next);
        w.Int32(Type);
        w.UInt32((uint)FlightTicks);
        w.UInt32((uint)ElapsedTicks);
        Target.WriteChecksum(w);
        Source.WriteChecksum(w);
        w.Int32(Damage);
    }
}

/// <remarks>
/// <para>
/// The projectile owner's serialisation: the save record, its load and the checksum part.
/// </para>
/// </remarks>
public sealed partial class ProjectileOwner
{
    /// <summary>
    /// <c>ProjectileOwner::Store</c> S 00570560: tag <c>Military Projectile Owner</c> v0, i32 kind, the building reference, the
    /// settler reference, the cell, i32 player.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Military Projectile Owner", 0);
        w.Int32(Kind);
        w.Unique(Building);
        w.Unique(Settler);
        w.Cell(Cell);
        w.Int32(Player);
    }

    /// <summary>
    /// The load of <see cref="Save"/>.
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Military Projectile Owner", 0);
        Kind = r.Int32();
        Building = r.Unique();
        Settler = r.Unique();
        Cell = r.Cell();
        Player = r.Int32();
    }

    /// <summary>
    /// <c>ProjectileOwner</c> in the checksum: the fields of <see cref="Save"/>.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Kind);
        w.Int64(Building.Value);
        w.Int64(Settler.Value);
        w.Int32(Cell.X); w.Int32(Cell.Y);
        w.Int32(Player);
    }
}
