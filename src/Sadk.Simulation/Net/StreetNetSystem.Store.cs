using Core.Game.Map;
using Core.Game.Transport;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// The street net's save section (save-format.md §3.3 item 7, streets-transport.md §7): <c>NNet::System::Store</c> S 006640d0,
/// <c>Load</c> S 00668050 and <c>PostLoad</c> S 006654f0.
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.military")]
public sealed partial class StreetNetSystem : ISaveSection
{
    /// <summary>
    /// The tag <c>Net System</c> v3; the bool <c>initialised</c>; the u32 flag count and, players 0..7, each flag in list order
    /// with its i32 owner before its record (<see cref="Flag.Save"/>); the u32 street count and the streets the same way
    /// (<see cref="Street.Save"/>); the 16 path-cost caches (<see cref="Net.Kernels.PathCostCache.Save"/>); the net-continent index
    /// (<see cref="NetContinentIndex.Save"/>).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Net System", 3);
        w.Bool(Initialised);
        w.Count(flagsByPlayer.Sum(l => l.Count));
        foreach (var list in flagsByPlayer)
            foreach (var f in list)
            {
                w.Int32(f.Owner);
                f.Save(w);
            }
        w.Count(streetsByPlayer.Sum(l => l.Count));
        foreach (var list in streetsByPlayer)
            foreach (var s in list)
            {
                w.Int32(s.Owner);
                s.Save(w);
            }
        cache.Save(w);
        NetContinents.Save(w);
    }

    /// <summary>
    /// <c>NNet::System::Load</c> S 00668050 (version compares S 0066820b, S 00668320, S 00668447): the net emptied; the
    /// flags made for their stored owners (<see cref="Flag.LoadFrom"/>) and the streets (<see cref="Street.Load"/>) appended to
    /// their owners' lists and entered into the id maps; a street of version 1 or older carries one i32 after its owner, read
    /// and dropped; the caches from version 1 on (else empty); the net-continent index from version 3 on (else its "in use"
    /// mark set). Then each flag's links are joined in their stored order (the original resolves them in
    /// <c>Flag::PostLoad</c> S 0066a5f0; the flags and streets are this section's own, so the lookups by id work at once).
    /// No id is drawn, no event raised, the map's object layers are left to <see cref="PostLoad"/>.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        int v = r.Section("Net System", 0, 1, 2, 3);
        bool remakeFields = load.Save.RemakeOffset >= 0;
        foreach (var l in flagsByPlayer) l.Clear();
        foreach (var d in flagById) d.Clear();
        flags.Clear();
        foreach (var l in streetsByPlayer) l.Clear();
        foreach (var d in streetById) d.Clear();
        cache.ClearAll();
        Initialised = r.Bool();
        int nf = r.Count(4);
        for (int i = 0; i < nf; i++)
        {
            int owner = r.Int32();
            if (!PlayerTable.IsSlot(owner)) throw r.Fail($"a flag of player {owner}");
            var flag = new Flag { Owner = owner };
            flag.Created(this);
            flag.LoadFrom(r, remakeFields);
            if (flags.ContainsKey(flag.Id)) throw r.Fail($"the flag {flag.Id} twice");
            flagsByPlayer[owner].Add(flag);
            flagById[owner][flag.Id] = flag;
            flags[flag.Id] = flag;
        }
        int ns = r.Count(4);
        for (int i = 0; i < ns; i++)
        {
            int owner = r.Int32();
            if (!PlayerTable.IsSlot(owner)) throw r.Fail($"a street of player {owner}");
            if (v < 2) r.Int32();
            var street = Street.Load(r, this, owner, FlagById, load.Warn);
            streetsByPlayer[owner].Add(street);
            streetById[owner][street.Id] = street;
        }
        if (v >= 1) cache.LoadFrom(r);
        if (v >= 3) NetContinents.LoadFrom(r);
        else NetContinents.InUse = true;
        foreach (var list in flagsByPlayer)
            foreach (var f in list)
            {
                foreach (var (otherId, streetId) in f.LoadedLinks ?? Array.Empty<(EntityId, EntityId)>())
                {
                    var other = FlagById(otherId);
                    var street = FindStreet(streetId);
                    if (other is null || street is null) load.Warn($"flag {f.Id}: its link to flag {otherId} over street {streetId} does not resolve");
                    else f.AddLink(street, other);
                }
                f.LoadedLinks = null;
            }
    }

    /// <summary>
    /// The packages on the flags' stacks resolved through the transport's packages (<c>FlagPackageStacks::PostLoad</c>, in
    /// <c>Flag::PostLoad</c> S 0066a5f0): a package the transport does not have is left out with a warning.
    /// </summary>
    public void Relink(SaveLoad load)
    {
        World.TryGetSystem<TransportSystem>(out var transport);
        int missing = 0;
        foreach (var f in flags.Values)
        {
            if (f.LoadedStackPackages is not { } ids) continue;
            f.Stacks.Relink(ids, id => transport?.PackageById(id), _ => missing++);
            f.LoadedStackPackages = null;
        }
        if (missing > 0) load.Warn($"{missing} packages on flags are not among the transport's packages: left off their stacks");
    }

    /// <summary>
    /// <c>NNet::System::PostLoad</c> S 006654f0: every flag, players 0..7 in list order (<c>Flag::PostLoad</c> S 0066a5f0: its
    /// "added" event, then its id into object layer 0 of its cell); every street (<c>Street::PostLoad</c> S 00668d60: a street
    /// that is not a sea street writes its id into object layer 2 where <see cref="ShouldOwnStreetLayerCell"/> holds,
    /// <c>StreetMapUpdater::PostLoad</c> S 00670f40, the grid's street bits being saved with the grid; then its "added" event
    /// when attached and not a sea street); then every street without both flags (a street under construction whose planner
    /// did not cancel it) removed with <see cref="RemoveStreet"/>.
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        var map = Map;
        foreach (var list in flagsByPlayer)
            foreach (var f in list)
            {
                World.Emit(f.Added(AddReason.Loaded));
                map.SetObject(f.Cell, CellLayer.Flag, f.Id);
            }
        foreach (var list in streetsByPlayer)
            foreach (var s in list)
            {
                if (s.StreetType != StreetType.Sea)
                    foreach (var cell in s.Path)
                        if (ShouldOwnStreetLayerCell(s, cell)) map.SetObject(cell, CellLayer.Street, s.Id);
                if (s.Attached && s.StreetType != StreetType.Sea) World.Emit(s.Added(AddReason.Loaded));
            }
        foreach (var list in streetsByPlayer)
            for (int i = 0; i < list.Count;)
                if (list[i].Attached || !RemoveStreet(list[i].Id)) i++;
    }

    // ── checksum and state ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The flags in the remake's canonical form (per player in creation order, <see cref="Flag.WriteChecksumHead"/>: id, cell,
    /// the two net continents, the building), then the street net's other parts (<see cref="WriteOtherChecksum"/>). The original's net checksum order is not settled.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        // [TODO] S 00664550: NNet::System::StoreForChecksum writes the initialised byte, the flag count, per flag the owner and
        //        Flag::Store, the street count, per street the owner and Street::Store, the 16 path-cost caches and
        //        NetContinentIds::Store; this layout is the remake's own (crossplay checksums cannot match yet)
        foreach (var list in flagsByPlayer)
        {
            w.Int32(list.Count);
            foreach (var f in list) f.WriteChecksumHead(w);
        }
        WriteOtherChecksum(w);
    }

    public override void WriteState(ChecksumWriter w)
    {
        WriteChecksum(w);
        foreach (var f in flags.Values) f.WriteState(w);
        NetContinents.WriteState(w);
    }

    /// <summary>
    /// The street net's part after the flags' core: the byte <c>initialised</c>; per player and flag in list order the rest
    /// of <c>Flag::Store</c> S 0066a370 (<see cref="Flag.WriteChecksumRecord"/>); the street count and per player and street in
    /// list order the owner and <c>Street::Store</c> S 00669090 (<see cref="Street.WriteChecksum"/>); the
    /// 16 path-cost caches; the net-continent index (<c>NetContinentIds::Store</c> S 0066d8e0). The fields are the original's,
    /// in its order within each record; [TODO] S 00664550: the records are not interleaved as <c>StoreForChecksum</c> does.
    /// </summary>
    void WriteOtherChecksum(ChecksumWriter w)
    {
        w.Bool(Initialised);
        foreach (var list in flagsByPlayer)
            foreach (var f in list) f.WriteChecksumRecord(w);
        w.UInt32((uint)streetsByPlayer.Sum(l => l.Count));
        for (int p = 0; p < streetsByPlayer.Length; p++)
            foreach (var s in streetsByPlayer[p])
            {
                w.Int32(p);
                s.WriteChecksum(w);
            }
        cache.WriteChecksum(w);
        NetContinents.WriteState(w);
    }
}
