using Core.Game.Logic;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The transport's save section (save-format.md §3.3 item 5, streets-transport.md §7): <c>NTransport::System::Store</c>
/// S 0064cdd0 with its three parts, the load, the relink and the post-load (save-format.md §3.6 step 6); its checksum part,
/// the same record without the section tags (which add nothing to the checksum stream, §8), and the state hash.
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.settlers")]
public sealed partial class TransportSystem : ISaveSection
{
    readonly List<EntityId> loadedNeedBuildings = new();
    readonly List<EntityId> loadedReturnBuildings = new();

    /// <summary>
    /// The tag <c>Transport System</c> v0 and the bool <c>initialised</c>, then in member order:
    /// <list type="number">
    /// <item><c>PackageSystem::Store</c> S 0064f640: the tag <c>Package System</c> v0, its bool, the u32 count, per package in
    /// creation order the i32 owner and <see cref="Package.Save"/>;</item>
    /// <item><c>PackageNeedSystem::Store</c> S 00650080: the tag <c>Transport PackageNeedSystem</c> v0, its bool, the u32
    /// count, per free package in registration order <c>PackageNeedTarget::Store</c> S 00652610 (tag
    /// <c>Transport PackageNeedTarget</c> v0, the package and the return building references);</item>
    /// <item><c>NeedSystem::Store</c> S 00651840: the tag <c>Transport BuildingNeedSystem</c> v0, its bool, the u32 count, per
    /// need in creation order <c>NeedGood::Store</c> S 00652900 (tag <c>Transport NeedGood</c> v0, the serving package
    /// reference, <c>NLogic::Need::Store</c> S 00775740: tag <c>Logic Need</c> v0, the building and ship references, the i32
    /// good id, the u32 stamp).</item>
    /// </list>
    /// The remake has one <c>initialised</c> for the system and its three parts (each set by the same <c>Init</c>). After the
    /// needs, the remake's own record: the open-need index as it stands (<see cref="Transport.Kernels.NeedIndex{TNeed}.Save"/>),
    /// which the original rebuilds instead (see <see cref="PostLoad"/>).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Transport System", 0);
        w.Bool(Initialised);
        w.Section("Package System", 0);
        w.Bool(Initialised);
        w.Count(packages.Count);
        foreach (var p in packages)
        {
            w.Int32(p.Owner);
            p.Save(w);
        }
        w.Section("Transport PackageNeedSystem", 0);
        w.Bool(Initialised);
        w.Count(free.Count);
        foreach (var e in free)
        {
            w.Section("Transport PackageNeedTarget", 0);
            w.Unique(e.Package.Id);
            w.Unique(e.ReturnBuilding?.Id ?? EntityId.None);
        }
        w.Section("Transport BuildingNeedSystem", 0);
        w.Bool(Initialised);
        w.Count(needs.Count);
        var index = new Dictionary<NeedGood, int>(needs.Count, ReferenceEqualityComparer.Instance);
        foreach (var n in needs)
        {
            index[n] = index.Count;
            w.Section("Transport NeedGood", 0);
            w.Unique(n.Serving?.Id ?? EntityId.None);
            w.Section("Logic Need", 0);
            w.Unique(n.Building?.Id ?? EntityId.None);
            w.Unique(n.Ship);
            w.Entry(n.Good);
            w.UInt32(unchecked((uint)n.Stamp));
        }
        openNeeds.Save(w, n => index[n]);
    }

    /// <summary>
    /// The load (<c>NTransport::System::Load</c> and its parts): the packages made with their stored ids and owners and
    /// entered into the lists and the lookup by id; the free packages and the needs with their packages resolved (this
    /// section's own) and the buildings kept as ids for <see cref="Relink"/>; the lists the original recomputes rebuilt here
    /// (<c>packagesByPlayer</c>, the free packages by good as <c>RebuildGoodIndex</c> S 00651220 does, the needs by building,
    /// the packages' needs). The carriers' job movies are the settlers' records and are not touched.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        bool remakeFields = load.Save.RemakeOffset >= 0;
        packages.Clear();
        foreach (var l in packagesByPlayer) l.Clear();
        packageById.Clear();
        free.Clear();
        freeByGood.Clear();
        freeOf.Clear();
        needs.Clear();
        openNeeds.Clear();
        needsOf.Clear();
        servedBy.Clear();
        loadedNeedBuildings.Clear();
        loadedReturnBuildings.Clear();

        r.Section("Transport System", 0);
        Initialised = r.Bool();
        r.Section("Package System", 0);
        r.Bool();
        int np = r.Count(4);
        for (int i = 0; i < np; i++)
        {
            int owner = r.Int32();
            if (!PlayerTable.IsSlot(owner)) throw r.Fail($"a package of player {owner}");
            var p = Package.Load(r, this, owner);
            if (packageById.ContainsKey(p.Id)) throw r.Fail($"the package {p.Id} twice");
            packages.Add(p);
            packagesByPlayer[owner].Add(p);
            packageById[p.Id] = p;
        }

        r.Section("Transport PackageNeedSystem", 0);
        r.Bool();
        int nf = r.Count(52);
        for (int i = 0; i < nf; i++)
        {
            r.Section("Transport PackageNeedTarget", 0);
            var id = r.Unique();
            var building = r.Unique();
            if (PackageById(id) is not { } p)
            {
                load.Warn($"the free package {id} is not among the packages: dropped");
                continue;
            }
            var e = new FreePackage(p);
            free.Add(e);
            if (!freeByGood.TryGetValue(p.Good, out var list)) freeByGood[p.Good] = list = new();
            list.Add(e);
            freeOf[p] = e;
            loadedReturnBuildings.Add(building);
        }

        r.Section("Transport BuildingNeedSystem", 0);
        r.Bool();
        int nn = r.Count(76);
        for (int i = 0; i < nn; i++)
        {
            r.Section("Transport NeedGood", 0);
            var serving = r.Unique();
            r.Section("Logic Need", 0);
            var building = r.Unique();
            var ship = r.Unique();
            var good = r.Entry(BaseKinds.Good) ?? throw r.Fail("a need without a good");
            int stamp = unchecked((int)r.UInt32());
            var n = new NeedGood(null, ship, good, stamp);
            if (serving.IsValid)
            {
                if (PackageById(serving) is { } p)
                {
                    n.Serving = p;
                    servedBy[p] = n;
                }
                else load.Warn($"a need's serving package {serving} is not among the packages");
            }
            needs.Add(n);
            loadedNeedBuildings.Add(building);
            // filed under the building, or under the ship of an expedition's request (TransportSystem.Cargo)
            var owner = building.IsValid ? building : ship;
            if (owner.IsValid)
            {
                if (!needsOf.TryGetValue(owner, out var list)) needsOf[owner] = list = new();
                list.Add(n);
            }
        }
        if (remakeFields) openNeeds.LoadFrom(r, i => i >= 0 && i < needs.Count ? needs[i] : throw r.Fail($"need {i} of {needs.Count}"), (n, c) => n.IndexedCategory = c);
    }

    /// <summary>
    /// The references into the street net and the village (<c>ResolveReferences</c> of the packages S 006513e0, of the free
    /// packages S 0064f920 and of the needs S 00651dd0): a package's flag and target building, a free package's return
    /// building, a need's building. A reference that does not resolve is left empty and counted in a warning. The village pairs
    /// each building's ware requests with its needs (<see cref="NeedsOf(Building)"/>, both in filing order) in its post-load.
    /// </summary>
    public void Relink(SaveLoad load)
    {
        var village = World.Systems.OfType<ITransportVillage>().FirstOrDefault();
        int flagsMissing = 0, buildingsMissing = 0;
        Building? BuildingOf(EntityId id)
        {
            if (!id.IsValid) return null;
            if (village?.BuildingById(id) is { } b) return b;
            buildingsMissing++;
            return null;
        }
        foreach (var p in packages)
        {
            if (p.LoadedFlag.IsValid)
            {
                p.FlagRef = Net.FlagById(p.LoadedFlag);
                if (p.FlagRef is null) flagsMissing++;
            }
            p.TargetBuilding = BuildingOf(p.LoadedTargetBuilding);
            p.LoadedFlag = EntityId.None;
            p.LoadedTargetBuilding = EntityId.None;
        }
        for (int i = 0; i < free.Count && i < loadedReturnBuildings.Count; i++) free[i].ReturnBuilding = BuildingOf(loadedReturnBuildings[i]);
        for (int i = 0; i < needs.Count && i < loadedNeedBuildings.Count; i++) needs[i].Building = BuildingOf(loadedNeedBuildings[i]);
        loadedReturnBuildings.Clear();
        loadedNeedBuildings.Clear();
        if (flagsMissing > 0) load.Warn($"{flagsMissing} packages name a flag the street net does not have (a flag removed under a package on no stack): their flag reference is left empty");
        if (buildingsMissing > 0) load.Warn($"{buildingsMissing} transport references name a building the village does not have: left empty");
    }

    /// <summary>
    /// <c>NTransport::System::PostLoad</c> (save-format.md §3.6 step 6): a save of the original rebuilds the open-need index
    /// from the needs without a serving package in need order (<c>NeedSystem::ResolveReferences</c> S 00651dd0; a remake save
    /// restored it in <see cref="Load"/>). Then every package's "added" event in creation order and, per flag (players 0..7 in
    /// list order, stacks 0..5 in push order), the "attached" event of each package on it; a package registered on a flag
    /// without a stack last.
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        if (load.Save.RemakeOffset < 0)
        {
            openNeeds.Clear();
            foreach (var n in needs)
            {
                n.IndexedCategory = -1;
                if (n.Serving is null) Open(n);
            }
        }
        foreach (var p in packages)
        {
            p.RefreshCell();
            World.Emit(p.Added(AddReason.Loaded));
        }
        // the overflow places (remake addition, not saved): a package on a flag with one but on none of its stacks goes back into it
        foreach (var p in packages)
            if (p.FlagRef is { Stacks.OverflowCapacity: > 0 } of && p.PlacedOnFlag && of.Stacks.FindStackOf(p) is null) of.Stacks.RestoreOverflow(p);
        var piled = new HashSet<Package>(ReferenceEqualityComparer.Instance);
        for (int player = 0; player < PlayerTable.SlotCount; player++)
            foreach (var f in Net.FlagsOf(player))
                foreach (var p in f.Stacks.Packages)
                {
                    piled.Add(p);
                    World.Emit(new PackagePile(p.Id, f.Id, true));
                }
        foreach (var p in packages)
            if (p.FlagRef is { } f && !piled.Contains(p)) World.Emit(new PackagePile(p.Id, f.Id, true));
    }

    /// <summary>
    /// The carrier's job movies when it has them (made at first use, <see cref="MoviesOf"/>), for the carrier's save record
    /// (<c>Carrier::Store</c> S 0065a840 writes them as the carrier's members).
    /// </summary>
    internal CarrierMovies? ExistingMoviesOf(Carrier c) => movies.GetValueOrDefault(c.Id);

    /// <summary>
    /// A loaded carrier's movies, read before its id was known (the id comes with the base record after them).
    /// </summary>
    internal void AdoptLoadedMovies(Carrier c, CarrierMovies m) => movies[c.Id] = m;

    // ── checksum and state ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The byte <c>initialised</c>, then the three parts in member order: <c>PackageSystem::Store</c> S 0064f640 (its byte, the
    /// count, per package in creation order the owner and <c>Package::Store</c> S 00651530, <see cref="Package.WriteChecksum"/>);
    /// <c>PackageNeedSystem::Store</c> S 00650080 (its byte, the count, per free package the package and the return building);
    /// <c>NeedSystem::Store</c> S 00651840 (its byte, the count, per need in creation order the serving package and
    /// <c>NLogic::Need::Store</c> S 00775740: building, ship, good, stamp).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Initialised);
        w.Bool(Initialised);
        w.UInt32((uint)packages.Count);
        foreach (var p in packages)
        {
            w.Int32(p.Owner);
            p.WriteChecksum(w);
        }
        w.Bool(Initialised);
        w.UInt32((uint)free.Count);
        foreach (var e in free)
        {
            w.Int64(e.Package.Id.Value);
            w.Int64(e.ReturnBuilding?.Id.Value ?? EntityId.None.Value);
        }
        w.Bool(Initialised);
        w.UInt32((uint)needs.Count);
        foreach (var n in needs)
        {
            w.Int64(n.Serving?.Id.Value ?? EntityId.None.Value);
            w.Int64(n.Building?.Id.Value ?? EntityId.None.Value);
            w.Int64(n.Ship.Value);
            GoodOrder.WriteId(w, n.Good);
            w.UInt32(unchecked((uint)n.Stamp));
        }
    }

    /// <summary>
    /// The checksum data, then what it leaves out: the open-need index (per player and category the entries in creation
    /// order with their good and need count, and the visiting order).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        WriteChecksum(w);
        for (int p = 0; p < PlayerTable.SlotCount; p++)
            for (int c = 0; c < 3; c++)
            {
                var entries = openNeeds.Entries(p, c);
                w.Int32(entries.Count);
                foreach (var e in entries)
                {
                    GoodOrder.WriteId(w, e.Good);
                    w.Int32(e.Needs.Count);
                }
                foreach (var e in openNeeds.VisitOrder(p, c)) GoodOrder.WriteId(w, e.Good);
            }
    }
}
