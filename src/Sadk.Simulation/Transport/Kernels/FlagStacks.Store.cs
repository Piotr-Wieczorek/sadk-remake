using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport.Kernels;

public sealed partial class FlagStacks<TPackage>
{
    /// <summary>
    /// <c>FlagPackageStacks::Store</c> S 0066b870 (streets-transport.md §7): the tag <c>Net Package Stock</c> v0, the bool
    /// <c>active</c>, then the six stacks in order (<see cref="PackageStack{TPackage}.Save"/>). The packages are written by
    /// their ids (<paramref name="idOf"/>). <see cref="LastServedTicket"/> belongs to the flag's record.
    /// </summary>
    public void Save(SaveWriter w, Func<TPackage, EntityId> idOf)
    {
        w.Section("Net Package Stock", 0);
        w.Bool(Active);
        foreach (var s in stacks) s.Save(w, idOf);
    }

    /// <summary>
    /// <c>FlagPackageStacks::Load</c>: <c>active</c> and each stack's capacity and filter; the stacks stay empty and the
    /// package ids of each stack are returned for <see cref="Relink"/>.
    /// </summary>
    public EntityId[][] LoadFrom(SaveReader r)
    {
        r.Section("Net Package Stock", 0);
        Active = r.Bool();
        var ids = new EntityId[stacks.Length][];
        for (int i = 0; i < stacks.Length; i++) ids[i] = stacks[i].LoadFrom(r);
        return ids;
    }

    /// <summary>
    /// The stacks' package references resolved (<c>FlagPackageStacks::PostLoad</c>, called by <c>NNet::Flag::PostLoad</c>
    /// S 0066a5f0), in the stored order; an id <paramref name="resolve"/> does not know is left out and reported to
    /// <paramref name="missing"/>.
    /// </summary>
    public void Relink(EntityId[][] ids, Func<EntityId, TPackage?> resolve, Action<EntityId> missing)
    {
        for (int i = 0; i < stacks.Length && i < ids.Length; i++) stacks[i].Relink(ids[i], resolve, missing);
    }

    /// <summary>
    /// <c>FlagPackageStacks::Store</c> without its tags: the byte <c>active</c>, then per stack the capacity, the filter and
    /// the package ids (<c>packageId</c>); on a flag with an overflow place (a remake addition) its capacity, count and package
    /// ids after them. <see cref="LastServedTicket"/> belongs to the flag's own record and is not written here.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w, Func<TPackage, ulong> packageId)
    {
        w.Bool(Active);
        foreach (var s in stacks)
        {
            w.UInt32((uint)s.Capacity);
            if (s.GoodFilter is null) w.Int32(-1);
            else GoodOrder.WriteId(w, s.GoodFilter);
            w.Int32(s.Count);
            foreach (var p in s.Packages) w.UInt64(packageId(p));
        }
        // the overflow place (remake addition): only on a flag that has one, so the original's flag checksums as the original's
        if (OverflowCapacity <= 0) return;
        w.Int32(OverflowCapacity);
        w.Int32(overflow.Count);
        foreach (var p in overflow) w.UInt64(packageId(p));
    }
}

public sealed partial class PackageStack<TPackage>
{
    /// <summary>
    /// <c>PackageStack::Store</c> S 00671430: the tag <c>Net Package Stack</c> v0, the u32 capacity, the i32 good filter (−1
    /// none), then the package container (<c>NTransport::PackageContainer::Store</c> S 0064dd40: the tag
    /// <c>Package Container</c> v0, the bool <c>active</c>, the i32 count, each package reference). The container's
    /// <c>active</c> is always 1 on a flag (<c>PackageStack::Activate</c> S 00671360 from <c>FlagPackageStacks::Init</c>
    /// S 0066b640; the container's constructor S 0064df40 leaves it 0): the remake does not keep it.
    /// </summary>
    internal void Save(SaveWriter w, Func<TPackage, EntityId> idOf)
    {
        w.Section("Net Package Stack", 0);
        w.UInt32(unchecked((uint)Capacity));
        w.Entry(GoodFilter);
        w.Section("Package Container", 0);
        w.Bool(true);
        w.Int32(packages.Count);
        foreach (var p in packages) w.Unique(idOf(p));
    }

    internal EntityId[] LoadFrom(SaveReader r)
    {
        r.Section("Net Package Stack", 0);
        Capacity = unchecked((int)r.UInt32());
        GoodFilter = r.Entry(BaseKinds.Good);
        r.Section("Package Container", 0);
        r.Bool();
        int n = r.Int32();
        if (n < 0 || (long)n * 20 > r.Remaining) throw r.Fail($"a package container of {n} packages");
        var ids = new EntityId[n];
        for (int i = 0; i < n; i++) ids[i] = r.Unique();
        packages.Clear();
        return ids;
    }

    internal void Relink(EntityId[] ids, Func<EntityId, TPackage?> resolve, Action<EntityId> missing)
    {
        packages.Clear();
        foreach (var id in ids)
            if (resolve(id) is { } p) packages.Add(p);
            else missing(id);
    }
}
