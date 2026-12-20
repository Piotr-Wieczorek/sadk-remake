using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Net;

/// <summary>
/// The street net's streets (streets-transport.md §2.1, §3.2-§3.4): the per-player street lists, the street constructor and
/// its cells, the map registration, building and removing streets.
/// </summary>
public sealed partial class StreetNetSystem
{
    readonly List<Street>[] streetsByPlayer = Enumerable.Range(0, PlayerTable.SlotCount).Select(_ => new List<Street>()).ToArray();
    readonly IdMap<Street> allStreets = new();
    readonly PlayerStreetIds[] streetById;
    long topologyVersion;
    IStreetNetHooks[] hooks = Array.Empty<IStreetNetHooks>();
    MapSystem? map;

    /// <summary>
    /// The map the net registers on.
    /// </summary>
    public MapSystem Map => map ??= World.System<MapSystem>();

    /// <summary>
    /// +0x04, the <c>initialised</c> byte: saved and hashed.
    /// </summary>
    public bool Initialised { get; private set; }

    /// <summary>
    /// <c>cfg_setMaxWaterStreetWaterDepth</c> (<c>GameConfig+0x40</c>).
    /// </summary>
    [ModApi]
    public int MaxWaterStreetDepth => Config.MaxWaterStreetWaterDepth;

    IWaterStreetRule? waterStreet;
    StreetKindSet? streetKinds;

    /// <summary>
    /// The street kinds of the world (<see cref="StreetKindSet"/>, the pieces of <c>net.streetKind</c> and
    /// <c>net.streetSearch</c>), read at the first question: a street's type names its kind, whose flags the net reads.
    /// </summary>
    [ModApi(Since = "0.4")]
    public StreetKindSet StreetKinds => streetKinds ?? ResolveStreetKinds();

    // one set for every thread that asks first (the read is pure: two threads would make equal sets)
    StreetKindSet ResolveStreetKinds()
    {
        var resolved = StreetKindSet.Resolve(World.Named);
        return Interlocked.CompareExchange(ref streetKinds, resolved, null) ?? resolved;
    }

    /// <summary>
    /// The match's <c>net.waterStreet</c> (<see cref="IWaterStreetRule"/>).
    /// </summary>
    [ModApi]
    public IWaterStreetRule WaterStreet => waterStreet ??= World.Rules.TryGet<IWaterStreetRule>(out var r) ? r : new OriginalWaterStreet();

    /// <summary>
    /// The water cell may carry a water street of the player (<see cref="IWaterStreetRule.AllowsCell"/>; the original's
    /// <c>Map_IsShallowWaterCell</c> S 0052e550).
    /// </summary>
    [ModApi]
    public bool IsWaterStreetCell(MapPos cell, int player) =>
        WaterStreet.AllowsCell(new WaterStreetCellQuery(player, cell, Map.WaterLevel - Map.HeightAt(cell.SampleVertex), MaxWaterStreetDepth));

    /// <summary>
    /// The street net (<c>NNet::System</c>) of a world.
    /// </summary>
    public StreetNetSystem() => streetById = Enumerable.Range(0, PlayerTable.SlotCount).Select(_ => new PlayerStreetIds(allStreets)).ToArray();

    /// <summary>
    /// The stamps of the flags' search marks (<see cref="Flag.SearchMark"/>): the path search and the continent flood fill
    /// reset a player's marks through them.
    /// </summary>
    public FlagSearchStamps SearchStamps { get; } = new();

    /// <summary>
    /// The match's link answers (<c>net.routing</c>, <see cref="NetLinkCosts"/>), taken when the net starts: every search of
    /// the net and the computer players' route estimates ask them.
    /// </summary>
    [ModApi(Since = "0.4")]
    public NetLinkCosts LinkCosts { get; private set; }

    // the flag graph changed (a link, a street's length, a continent re-flood): a repeated plan is planned anew
    void TopologyChanged() => topologyVersion++;

    public override void Start(MatchSetup setup)
    {
        SetHooks(World.Systems.OfType<IStreetNetHooks>().ToArray());
        LinkCosts = NetLinkCosts.Of(World);
        finder = new FlagPathFinder<Flag, Street, NetLinkCosts>(SearchStamps.Reset, LinkCosts);
        // NNet::System::InitPathFinder S 00663d10 creates the finder, sets the initialised byte (+0x04 = 1), clears +0x1cc and
        // marks the continent index in use (NetContinentIds +4 = 1)
        Initialised = true;
        NetContinents.InUse = true;
    }

    /// <summary>
    /// Adds hooks besides the systems of the world that implement <see cref="IStreetNetHooks"/> (a mod's service object, a
    /// test); asked after them, in the order added.
    /// </summary>
    public void AddHooks(IStreetNetHooks extra) => SetHooks(hooks.Append(extra).ToArray());

    // the hooks, and those of them that answer IsCarryingPackage themselves: the others keep the interface's answer (false,
    // asking nothing), so the carrier test of every link of the goods net's search asks only the ones that can say yes
    void SetHooks(IStreetNetHooks[] all)
    {
        hooks = all;
        carryingHooks = all.Where(AnswersCarrying).ToArray();
    }

    IStreetNetHooks[] carryingHooks = Array.Empty<IStreetNetHooks>();

    // the hook's class (or a base of it) implements IsCarryingPackage, not the interface's default
    static bool AnswersCarrying(IStreetNetHooks hook)
    {
        var map = hook.GetType().GetInterfaceMap(typeof(IStreetNetHooks));
        for (int i = 0; i < map.InterfaceMethods.Length; i++)
            if (map.InterfaceMethods[i].Name == nameof(IStreetNetHooks.IsCarryingPackage))
                return map.TargetMethods[i].DeclaringType != typeof(IStreetNetHooks);
        return true;
    }

    /// <summary>
    /// A player's streets in creation order (<c>streetsByPlayer</c>, +0x08), a street under construction included.
    /// </summary>
    [ModApi]
    public IReadOnlyList<Street> Streets(int player) => streetsByPlayer[player];

    /// <summary>
    /// A street of any player by id (<c>FindStreetById</c>), or null.
    /// </summary>
    [ModApi]
    public Street? FindStreet(EntityId id) => id.IsValid ? allStreets.GetValueOrDefault(id) : null;

    // a player's streets by id, each entry mirrored into the map of every street (ids are unique over the players), so the
    // load and the removal keep writing the player's map and FindStreet asks one map instead of eight
    sealed class PlayerStreetIds(IdMap<Street> all)
    {
        readonly IdMap<Street> own = new();

        public Street this[EntityId id]
        {
            set
            {
                own[id] = value;
                all[id] = value;
            }
        }

        public bool TryGetValue(EntityId id, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out Street street) =>
            own.TryGetValue(id, out street);

        public bool Remove(EntityId id)
        {
            if (!own.Remove(id)) return false;
            all.Remove(id);
            return true;
        }

        public void Clear()
        {
            foreach (var id in own.Keys) all.Remove(id);
            own.Clear();
        }
    }

    /// <summary>
    /// <c>Carrier::IsCarryingPackage</c> S 0065a770 through the hooks (<see cref="IStreetNetHooks.IsCarryingPackage"/>): true
    /// when one of them says so, asked in their order; a hook that keeps the interface's answer is not asked (it would say no).
    /// </summary>
    [ModApi]
    public bool IsCarryingPackage(EntityId carrier)
    {
        var asked = carryingHooks;
        for (int i = 0; i < asked.Length; i++)
            if (asked[i].IsCarryingPackage(carrier)) return true;
        return false;
    }

    bool BatchEditing => hooks.Any(h => h.BatchEditing);

    // ── The street object ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNet::Street::ctor</c> S 00669cd0: owner and type, one id drawn, the first cell appended with notification,
    /// <c>usable[0]</c> = a carrier slot valid or a kind without carriers (<see cref="StreetKind.UsesCarriers"/>: the sea
    /// street), <c>usable[1]</c> = 1. Not registered, not attached.
    /// [decision: closed — a step of BuildStreet and the split, which a mod calls]
    /// </summary>
    Street NewStreet(int player, MapPos first, StreetType type)
    {
        var street = new Street(this, player, type) { Id = World.Ids.NewId() };
        AppendCell(street, first, true);
        street.Usable[0] = street.Carrier.IsValid || street.SecondCarrier.IsValid || !StreetKinds.Of(type).UsesCarriers;
        street.Usable[1] = true;
        return street;
    }

    void RegisterStreet(Street street)
    {
        streetsByPlayer[street.Owner].Add(street);
        streetById[street.Owner][street.Id] = street;
    }

    /// <summary>
    /// <c>Street::AppendCell(cell, notify)</c> S 006695a0: off the map, "removed" when notifying an attached street, the
    /// cell pushed, back on the map, the length and the middle cell, the terrain of a land street reshaped along the new
    /// segment (<see cref="StreetTerrain.SetElevationAlongStreet"/>; a kind that shapes the ground,
    /// <see cref="StreetKind.ShapesGround"/>), "added" when notifying an attached street. A ship route
    /// (<see cref="StreetKind.IsRoute"/>: the sea street) never touches the map or raises events here.
    /// [decision: closed — a step of BuildStreet, which a mod calls]
    /// </summary>
    internal void AppendCell(Street street, MapPos cell, bool notify)
    {
        var kind = street.StreetKind;
        bool sea = kind.IsRoute;
        if (!sea && street.Path.Count > 0) RemoveFromMap(street);
        if (notify && !sea && street.Attached) World.Emit(street.Removed(RemoveReason.Removed));
        street.PathList.Add(cell);
        if (!sea) AddToMap(street);
        UpdateLength(street);
        street.SetMid();
        int n = street.Path.Count;
        if (n >= 2 && kind.ShapesGround)
        {
            bool skipLast = Map.ObjectAt(cell, EntityKind.Flag).IsValid;
            StreetTerrain.SetElevationAlongStreet(Map, street.Path[n - 2], cell, n == 2, skipLast);
        }
        if (notify && !sea && street.Attached) World.Emit(street.Added(AddReason.Placed));
    }

    /// <summary>
    /// <c>Street::UpdateLength</c> S 00668f90 (<see cref="StreetLength"/>): the float32 sum over consecutive cells of
    /// <c>1 / f(a→b) + 1 / f(b→a)</c>, truncated once; the factors are the world's walking table (<c>terrain.walk</c>,
    /// <see cref="MapSystem.Walk"/>). The net measures a street when it is built or split; a mod that changes the ground under
    /// a street measures it again with this (the length is a cache of its path and the ground, saved with it).
    /// </summary>
    [ModApi(Since = "0.4")]
    public void UpdateLength(Street street)
    {
        TopologyChanged();
        var grid = Map.Grid;
        var walk = Map.Walk;
        var path = street.Path;
        float total = 0f;
        for (int i = 1; i < path.Count; i++)
        {
            var a = MapGrid.Of(path[i - 1]);
            var b = MapGrid.Of(path[i]);
            var step = new StreetStep(SlopeRules.CellSlopeClass(grid, grid, a, b), SlopeRules.CellSlopeClass(grid, grid, b, a),
                grid.IsWater(a) || grid.IsWater(b));
            total += walk.StepTerm(step);
        }
        street.Length = (int)total;
    }

    // ── Map registration (NNet::StreetMapUpdater, §3.4) ─────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>StreetMapUpdater::AddToMap</c> S 006710a0: for every path cell the street bit 0x2 where
    /// <see cref="ShouldUpdateCellGridState"/> holds and the id in object layer 2 where <see cref="ShouldOwnStreetLayerCell"/>
    /// holds.
    /// [decision: closed — a step of BuildStreet and the split, which a mod calls]
    /// </summary>
    void AddToMap(Street street)
    {
        foreach (var cell in street.Path)
        {
            if (ShouldUpdateCellGridState(street, cell)) Map.SetBits(cell, GridBits.Street);
            if (ShouldOwnStreetLayerCell(street, cell)) Map.SetObject(cell, EntityKind.Street, street.Id);
        }
    }

    /// <summary>
    /// <c>StreetMapUpdater::RemoveFromMap</c> S 00670fe0: the same cells cleared.
    /// [decision: closed — a step of RemoveStreet and the split, which a mod calls]
    /// </summary>
    void RemoveFromMap(Street street)
    {
        foreach (var cell in street.Path)
        {
            if (ShouldUpdateCellGridState(street, cell)) Map.ClearBits(cell, GridBits.Street);
            if (ShouldOwnStreetLayerCell(street, cell)) Map.ClearObject(cell, EntityKind.Street);
        }
    }

    /// <summary>
    /// <c>StreetMapUpdater::ShouldUpdateCellGridState</c> S 00670d40: on the first cell, with no start flag the cell's
    /// current bit; not when the start flag has another non-sea street or another owner; on the last cell not when the end
    /// flag has another non-sea street; never when layer 2 holds another valid street.
    /// [decision: closed — a step of the street's map writes under BuildStreet and RemoveStreet]
    /// </summary>
    bool ShouldUpdateCellGridState(Street street, MapPos cell)
    {
        if (cell == street.Path[0])
        {
            var start = MapStartFlag(street);
            if (start is null) return Map.HasBits(cell, GridBits.Street);
            if (start.HasOtherNonSeaLink(street) || start.Owner != street.Owner) return false;
        }
        else if (cell == street.LastCell && MapEndFlag(street) is { } end && end.HasOtherNonSeaLink(street)) return false;
        var id = Map.ObjectAt(cell, EntityKind.Street);
        return !id.IsValid || id == street.Id;
    }

    /// <summary>
    /// <c>StreetMapUpdater::ShouldOwnStreetLayerCell</c> S 00670e80: never the first cell, always an inner cell, the last cell
    /// only while there is no end flag and no other street holds it.
    /// [decision: closed — a step of the street's map writes under BuildStreet and RemoveStreet]
    /// </summary>
    bool ShouldOwnStreetLayerCell(Street street, MapPos cell)
    {
        if (cell == street.Path[0]) return false;
        if (cell != street.LastCell) return true;
        var id = Map.ObjectAt(cell, EntityKind.Street);
        bool other = id.IsValid && id != street.Id;
        return MapEndFlag(street) is null && !other;
    }

    /// <summary>
    /// StreetMapUpdater::GetStartFlag S 00670cb0: the reference, else the flag on path[0] whoever owns it.
    /// [decision: closed — a step of the street's map writes under BuildStreet and RemoveStreet]
    /// </summary>
    Flag? MapStartFlag(Street street) => street.Start ?? FlagAt(street.Path[0]);

    /// <summary>
    /// StreetMapUpdater::GetEndFlag S 00670d00: the reference, else the owner's flag on the last cell.
    /// [decision: closed — a step of the street's map writes under BuildStreet and RemoveStreet]
    /// </summary>
    Flag? MapEndFlag(Street street) => street.End ?? FindFlagAt(street.Owner, street.LastCell);

    // ── Building a street (§3.2) ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNet::System::CreateStreetAtFlag</c> S 00666590, the street under construction: a flag of the player on the cell,
    /// then a path-less street (one id), registered like a finished one, the cell reported to the map-update batch.
    /// </summary>
    public Street? CreateStreetAtFlag(int player, MapPos cell, StreetType type)
    {
        if (!Map.InMap(cell) || FindFlagAt(player, cell) is null) return null;
        var street = NewStreet(player, cell, type);
        RegisterStreet(street);
        ReportCell(cell);
        return street;
    }

    /// <summary>
    /// <c>StreetConstructorStreet::AddPoints</c> S 006688d0: the cells after the first appended to the street under
    /// construction without notification, inside one map-update batch, each reported to it.
    /// [decision: closed — a step of BuildStreet, which a mod calls]
    /// </summary>
    internal void AddPoints(Street street, IReadOnlyList<MapPos> points)
    {
        if (street.Attached && !street.StreetKind.IsRoute) World.Emit(street.Removed(RemoveReason.Removed));
        World.MapBatch.Begin();
        for (int i = 1; i < points.Count; i++)
        {
            AppendCell(street, points[i], false);
            ReportCell(points[i]);
        }
        if (street.Attached && !street.StreetKind.IsRoute) World.Emit(street.Added(AddReason.Placed));
        World.MapBatch.End();
    }

    /// <summary>
    /// <c>NNet::System::BuildStreet(player, path, type)</c> S 00666d00. Steps: (1) a flag of the player on <c>path[0]</c>, else
    /// null; a map-update batch from here on; (2) the street with <c>path[0]</c> (its id drawn before anything below); (3) a
    /// flag placed on the last cell when it may split a street there; (4) the last cell must hold a flag of the player other
    /// than the start flag, else the street is deleted (its id stays drawn) and null returned; (5) registered, the cells
    /// after the first appended without notification and reported to the batch; (6) attached to both flags; (7) "added"
    /// raised once.
    /// </summary>
    [ModApi]
    public Street? BuildStreet(int player, IReadOnlyList<MapPos> path, StreetType type)
    {
        if (path.Count == 0 || !Map.InMap(path[0])) return null;
        var startFlag = FindFlagAt(player, path[0]);
        if (startFlag is null) return null;
        World.MapBatch.Begin();
        var street = NewStreet(player, path[0], type);
        var last = path[^1];
        if (CanSplitStreetWithFlagAt(last, type, player)) PlaceFlag(player, last);
        var endFlag = Map.InMap(last) ? FindFlagAt(player, last) : null;
        if (endFlag is null || ReferenceEquals(endFlag, startFlag))
        {
            DestroyStreet(street);
            World.MapBatch.End();
            return null;
        }
        RegisterStreet(street);
        for (int i = 1; i < path.Count; i++)
        {
            AppendCell(street, path[i], false);
            ReportCell(path[i]);
        }
        AttachStreetToFlags(street);
        if (street.Attached && !street.StreetKind.IsRoute) World.Emit(street.Added(AddReason.Placed));
        World.MapBatch.End();
        return street;
    }

    /// <summary>
    /// <c>NNet::System::AttachStreetToFlags</c> S 006662f0: the owner's flags on the first and the last cell (a missing one
    /// made with the flag constructor and registered: no split, no harbour link), then <see cref="LinkFlags"/>.
    /// [decision: closed — one side of the street-flag link that BuildStreet and RemoveStreet set whole]
    /// </summary>
    void AttachStreetToFlags(Street street)
    {
        var start = FindFlagAt(street.Owner, street.Path[0]);
        var end = FindFlagAt(street.Owner, street.LastCell);
        if (start is null)
        {
            start = CreateFlag(street.Path[0], street.Owner);
            RegisterFlag(start);
        }
        if (end is null)
        {
            end = CreateFlag(street.LastCell, street.Owner);
            RegisterFlag(end);
        }
        LinkFlags(start, end, street);
        // [TODO] S 006662f0: under batch editing (BatchEditing) the original then calls Street::SpawnCarrier (the street gets
        //        its carrier at once); the editor is not built, so the branch is not ported
    }

    /// <summary>
    /// MapUpdateBatch::RemoveObstructedDoodadsAtCell S 00532280 and InvalidateConstructionAroundCell S 00532400.
    /// [decision: closed — a step of the street's map writes under BuildStreet]
    /// </summary>
    void ReportCell(MapPos cell)
    {
        World.MapBatch.MarkDoodads(new GridRect(cell.X, cell.Y, cell.X, cell.Y));
        World.MapBatch.InvalidateConstructionAround(cell, Map.Width, Map.Height);
    }

    // ── Removing a street (§3.3) ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NNet::System::RemoveStreet(id)</c> S 006652d0: in a map-update batch, the construction map invalidated around every
    /// path cell, the street stable-erased from its owner's list, destroyed (<see cref="DestroyStreet"/>) and erased from the
    /// id map. False when no player has it.
    /// </summary>
    [ModApi]
    public bool RemoveStreet(EntityId id)
    {
        for (int p = 0; p < streetById.Length; p++)
        {
            if (!streetById[p].TryGetValue(id, out var street)) continue;
            World.MapBatch.Begin();
            foreach (var cell in street.Path) World.MapBatch.InvalidateConstructionAround(cell, Map.Width, Map.Height);
            streetsByPlayer[p].Remove(street);
            DestroyStreet(street);
            streetById[p].Remove(id);
            World.MapBatch.End();
            return true;
        }
        return false;
    }

    /// <summary>
    /// <c>NNet::Street::dtor</c> S 00669210, in order: "removed" when attached and not a sea street; the first carrier, then
    /// the second unlinked with their packages discarded (batch editing removes the settlers instead: a <c>[TODO]</c>); both flags
    /// unlinked when the start flag reference is valid; off the map (not a sea street); every pending order removed; the
    /// ship route unlinked (<see cref="IStreetNetHooks.SeaStreetRemoved"/>).
    /// [decision: closed — the last step of RemoveStreet, which a mod calls]
    /// </summary>
    void DestroyStreet(Street street)
    {
        if (!street.StreetKind.IsRoute && street.Attached) World.Emit(street.Removed(RemoveReason.Removed));
        // [TODO] S 00669210: under batch editing (BatchEditing) the original removes both carriers from the game
        //        (NSettlers::System::RemoveSettler S 00654c20) instead of unlinking them; the editor is not built
        if (street.Carrier.IsValid) UnlinkCarrier(street, 1, discardPackage: true);
        if (street.SecondCarrier.IsValid) UnlinkCarrier(street, 2, discardPackage: true);
        if (street.Start is { } a) UnlinkFlags(a, street.End!, street);
        if (!street.StreetKind.IsRoute) RemoveFromMap(street);
        while (street.Orders.Count > 0)
        {
            var order = street.Orders[0];
            street.Orders.RemoveAt(0);
            foreach (var h in hooks) h.RemoveOrder(order);
        }
        if (street.ShipRoute.IsValid)
            foreach (var h in hooks) h.SeaStreetRemoved(street);
    }
}
