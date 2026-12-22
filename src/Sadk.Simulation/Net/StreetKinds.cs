using System.Runtime.CompilerServices;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// The names of the street kinds (<see cref="IStreetKind"/>) and of the street searches (<see cref="IStreetSearchRule"/>): the
/// registries and the base game's entries, the original's four street types (<c>NNet::Street +0xe4</c>, streets-transport.md
/// §2.3) and the three searches of <c>NLogic::AStarStreet</c> (S 00776180, S 00776500, S 00776330, S 007761f0).
/// </summary>
[ModApi(Since = "0.4")]
public static class StreetKindNames
{
    /// <summary>
    /// The registry of the street kinds.
    /// </summary>
    public const string Registry = "net.streetKind";

    /// <summary>
    /// 0, the land street with one carrier.
    /// </summary>
    public const string Land = "net.streetKind.land";

    /// <summary>
    /// 1, the upgraded (paved) land street with a second carrier.
    /// </summary>
    public const string Upgraded = "net.streetKind.upgraded";

    /// <summary>
    /// 2, the water street over shallow water, rowed by its carrier.
    /// </summary>
    public const string Water = "net.streetKind.water";

    /// <summary>
    /// 3, the sea street, the street graph's image of a ship route between two harbour flags.
    /// </summary>
    public const string Sea = "net.streetKind.sea";

    /// <summary>
    /// The registry of the street searches.
    /// </summary>
    public const string SearchRegistry = "net.streetSearch";

    /// <summary>
    /// The land streets' search (<c>CanSearch</c> S 00776180 of types 0 and 1, <c>GetStepCost</c> S 00776500).
    /// </summary>
    public const string LandSearch = "net.streetSearch.land";

    /// <summary>
    /// The water streets' search (<c>CanSearch</c> S 00776180 of type 2, <c>GetStepCostMode2</c> S 00776330).
    /// </summary>
    public const string WaterSearch = "net.streetSearch.water";

    /// <summary>
    /// The sea streets' search (<c>CanSearch</c> S 00776180 of type 3, <c>PrepareSearch</c> S 00776260,
    /// <c>GetStepCostMode3</c> S 007761f0).
    /// </summary>
    public const string SeaSearch = "net.streetSearch.sea";
}

/// <summary>
/// A street kind, a kind of the street net (docs/remake/mods.md §14.6): what a street of the kind is (carried, rowed, a ship
/// route), what becomes of it (upgraded, split by a flag) and how its path is searched, the values the net, the transport and
/// the settlers read for every street. A street stores its kind's number (<see cref="Id"/>, the original's type
/// <c>NNet::Street +0xe4</c> as a <see cref="StreetType"/>; saved as that int), and a world reads the kinds once into a
/// <see cref="StreetKindSet"/>: the code reads a kind's flags, never its number.
/// <para>
/// A kind is a piece, not a definition: its values are the executable's (the original keeps them as code: the street's
/// constructor S 00669cd0, <c>AppendCell</c> S 006695a0, <c>Update</c> S 00668e10, the split test S 0052f980, the searches),
/// not converted data, and as pieces the base game's four enter neither the registry checksum nor the match identity.
/// </para>
/// A mod adds a kind under a name of its own with an id of 4 to 255 and builds its streets with that type
/// (<see cref="StreetNetSystem.BuildStreet"/>, <see cref="StreetPlanner.BuildStreet"/>):
/// <code><![CDATA[
/// [SlotImplementation("causeways.streetKind.causeway")]
/// public sealed class Causeway : StreetKindPiece
/// {
///     public override int Id => 4;                                // (StreetType)4
///     public override float SpeedFactor => 1.25f;                 // its carriers walk a quarter faster on it
///     public override string? UpgradesTo => StreetKindNames.Upgraded;
/// }
/// ]]></code>
/// A kind with a parameterless constructor under a base name replaces that kind (its id must stay the same).
/// </summary>
[ModApi(Since = "0.4")]
[Slot(StreetKindNames.Registry, Pieces = true)]
public interface IStreetKind
{
    /// <summary>
    /// The kind's number, the <see cref="StreetType"/> a street of it stores and saves: the original's 0 land, 1 upgraded,
    /// 2 water, 3 sea; 4 to 255 for a mod's. Unique in the mod set.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// A street of the kind orders a carrier (<c>Update</c> S 00668e10); one without counts as usable without one (the
    /// constructor S 00669cd0: <c>usable[0]</c> for a sea street). The sea street has none.
    /// </summary>
    bool UsesCarriers { get; }

    /// <summary>
    /// A street of the kind orders a second carrier once its first slot is filled (the upgraded street, S 00668e10, and the
    /// tribe's second carrier, <c>tp_setSecondCarrierId</c> S 0054ad40).
    /// </summary>
    bool SecondCarrier { get; }

    /// <summary>
    /// A street of the kind runs over water: a flag must take a water street to start one (<c>CanConnectWaterStreet</c>), its
    /// path may hold water cells (<see cref="StreetRules.IsOwnedCellFreeAllowWater"/>), its crossing is the match's
    /// <c>net.waterStreet</c> to allow, and its carriers swap only with carriers of streets over water. The water street.
    /// </summary>
    bool OnWater { get; }

    /// <summary>
    /// A street of the kind is a ship route: it is not on the map (no street bits, no cells in layer 2), raises no entity
    /// events, keeps its route's id in a save, and links its flags' continents (the sea street, S 006695a0).
    /// </summary>
    bool IsRoute { get; }

    /// <summary>
    /// The kind a busy street of this kind becomes when the match's <c>net.streetUpgrade</c> says so, null for none
    /// (S 00668e10: the land street becomes the upgraded one).
    /// </summary>
    string? UpgradesTo { get; }

    /// <summary>
    /// The ground is levelled along each new segment of a street of the kind (<c>AppendCell</c> S 006695a0,
    /// <see cref="StreetTerrain.SetElevationAlongStreet"/>: the land street's).
    /// </summary>
    bool ShapesGround { get; }

    /// <summary>
    /// A flag placed on a street of the kind splits it (<c>GameQuery_CanSplitStreetWithFlagAt</c> S 0052f980: the land and
    /// the upgraded street); the halves' kind is the match's <c>net.streetSplit</c>.
    /// </summary>
    bool TakesFlags { get; }

    /// <summary>
    /// The factor on a street carrier's speed while he walks on a cell of his own street of the kind, float32 (1 for the base
    /// game's four: the original has none), before the match's <c>movement.stepSpeed</c> is asked.
    /// </summary>
    float SpeedFactor { get; }

    /// <summary>
    /// The name of the search a street of the kind is built with (<see cref="StreetKindNames.SearchRegistry"/>: the land, the
    /// water or the sea search, or a mod's).
    /// </summary>
    string Search { get; }
}

/// <summary>
/// An <see cref="IStreetKind"/> with the defaults of a carried land street: a carrier, no second, on land, no route, no
/// upgrade, the ground left as it is, split by a flag, the speed as it is, the land search. A mod's kind names its
/// <see cref="Id"/> and overrides what differs.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class StreetKindPiece : IStreetKind
{
    /// <inheritdoc/>
    public abstract int Id { get; }

    /// <inheritdoc/>
    public virtual bool UsesCarriers => true;

    /// <inheritdoc/>
    public virtual bool SecondCarrier => false;

    /// <inheritdoc/>
    public virtual bool OnWater => false;

    /// <inheritdoc/>
    public virtual bool IsRoute => false;

    /// <inheritdoc/>
    public virtual string? UpgradesTo => null;

    /// <inheritdoc/>
    public virtual bool ShapesGround => false;

    /// <inheritdoc/>
    public virtual bool TakesFlags => true;

    /// <inheritdoc/>
    public virtual float SpeedFactor => 1f;

    /// <inheritdoc/>
    public virtual string Search => StreetKindNames.LandSearch;
}

/// <summary>
/// 0, the land street: one carrier, upgraded when busy (S 00668e10), the ground levelled along it (S 006695a0), split by a
/// flag (S 0052f980).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(StreetKindNames.Land)]
public sealed class CoreGameLandStreet : StreetKindPiece
{
    /// <inheritdoc/>
    public override int Id => 0;

    /// <inheritdoc/>
    public override string? UpgradesTo => StreetKindNames.Upgraded;

    /// <inheritdoc/>
    public override bool ShapesGround => true;
}

/// <summary>
/// 1, the upgraded street: a first and a second carrier (S 00668e10), split by a flag (S 0052f980); the ground is not
/// levelled again along a half of it a split appends.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(StreetKindNames.Upgraded)]
public sealed class CoreGameUpgradedStreet : StreetKindPiece
{
    /// <inheritdoc/>
    public override int Id => 1;

    /// <inheritdoc/>
    public override bool SecondCarrier => true;
}

/// <summary>
/// 2, the water street: one carrier who rows, over water, not split by a flag, the water search (S 00776330).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(StreetKindNames.Water)]
public sealed class CoreGameWaterStreet : StreetKindPiece
{
    /// <inheritdoc/>
    public override int Id => 2;

    /// <inheritdoc/>
    public override bool OnWater => true;

    /// <inheritdoc/>
    public override bool TakesFlags => false;

    /// <inheritdoc/>
    public override string Search => StreetKindNames.WaterSearch;
}

/// <summary>
/// 3, the sea street: a ship route without carrier, not on the map (S 006695a0), usable at once (S 00669cd0), not split by a
/// flag, the sea search (S 007761f0).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(StreetKindNames.Sea)]
public sealed class CoreGameSeaStreet : StreetKindPiece
{
    /// <inheritdoc/>
    public override int Id => 3;

    /// <inheritdoc/>
    public override bool UsesCarriers => false;

    /// <inheritdoc/>
    public override bool IsRoute => true;

    /// <inheritdoc/>
    public override bool TakesFlags => false;

    /// <inheritdoc/>
    public override string Search => StreetKindNames.SeaSearch;
}

/// <summary>
/// A street kind as a world reads it (<see cref="StreetKindSet"/>): the values of its <see cref="IStreetKind"/> under its name,
/// its upgrade and its search resolved.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class StreetKind
{
    internal StreetKind(string name, IStreetKind k)
    {
        Name = name;
        Type = (StreetType)k.Id;
        UsesCarriers = k.UsesCarriers;
        SecondCarrier = k.SecondCarrier;
        OnWater = k.OnWater;
        IsRoute = k.IsRoute;
        UpgradesToName = k.UpgradesTo;
        ShapesGround = k.ShapesGround;
        TakesFlags = k.TakesFlags;
        SpeedFactor = k.SpeedFactor;
        SearchName = k.Search;
        Search = null!;
    }

    /// <summary>
    /// The kind's name (<see cref="StreetKindNames"/>, a mod's own).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The type a street of the kind stores (<see cref="IStreetKind.Id"/>).
    /// </summary>
    public StreetType Type { get; }

    /// <summary>
    /// <see cref="IStreetKind.UsesCarriers"/>.
    /// </summary>
    public bool UsesCarriers { get; }

    /// <summary>
    /// <see cref="IStreetKind.SecondCarrier"/>.
    /// </summary>
    public bool SecondCarrier { get; }

    /// <summary>
    /// <see cref="IStreetKind.OnWater"/>.
    /// </summary>
    public bool OnWater { get; }

    /// <summary>
    /// <see cref="IStreetKind.IsRoute"/>.
    /// </summary>
    public bool IsRoute { get; }

    /// <summary>
    /// The kind a busy street of this kind becomes (<see cref="IStreetKind.UpgradesTo"/>), null for none.
    /// </summary>
    public StreetKind? UpgradesTo { get; internal set; }

    /// <summary>
    /// <see cref="IStreetKind.UpgradesTo"/> as named.
    /// </summary>
    public string? UpgradesToName { get; }

    /// <summary>
    /// <see cref="IStreetKind.ShapesGround"/>.
    /// </summary>
    public bool ShapesGround { get; }

    /// <summary>
    /// <see cref="IStreetKind.TakesFlags"/>.
    /// </summary>
    public bool TakesFlags { get; }

    /// <summary>
    /// <see cref="IStreetKind.SpeedFactor"/>.
    /// </summary>
    public float SpeedFactor { get; }

    /// <summary>
    /// The search a street of the kind is built with (<see cref="IStreetKind.Search"/>).
    /// </summary>
    public IStreetSearchRule Search { get; internal set; }

    /// <summary>
    /// <see cref="IStreetKind.Search"/> as named.
    /// </summary>
    public string SearchName { get; }

    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({(int)Type})";
}

/// <summary>
/// The street kinds of a world (<see cref="StreetNetSystem.StreetKinds"/>), read once from the mod set's pieces: the base game's
/// four under their numbers 0..3 and a mod's from 4 on.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class StreetKindSet
{
    /// <summary>
    /// The lowest id of a mod's kind.
    /// </summary>
    public const int FirstModId = 4;

    /// <summary>
    /// The highest id of a kind.
    /// </summary>
    public const int LastId = 255;

    readonly StreetKind[] all;
    readonly StreetKind?[] byId;

    StreetKindSet(StreetKind[] all)
    {
        this.all = all;
        byId = new StreetKind?[(int)all[^1].Type + 1];
        foreach (var k in all)
        {
            byId[(int)k.Type] = k;
            if (k.SpeedFactor != 1f) ChangesSpeed = true;
        }
    }

    /// <summary>
    /// Every kind, by id.
    /// </summary>
    public IReadOnlyList<StreetKind> All => all;

    /// <summary>
    /// A kind has a <see cref="StreetKind.SpeedFactor"/> other than 1, so a street carrier's step asks for his street.
    /// </summary>
    public bool ChangesSpeed { get; }

    /// <summary>
    /// The kind of a street type; a type no kind has is an error (a save of a mod that is not loaded).
    /// </summary>
    public StreetKind Of(StreetType type) => Find(type) ?? throw NoKind(type);

    // the error of Of, made out of line so that Of (asked for every street in every update) is inlined
    [MethodImpl(MethodImplOptions.NoInlining)]
    static InvalidOperationException NoKind(StreetType type) =>
        new($"no street kind has the number {(int)type} (a mod's kind that is not loaded?)");

    /// <summary>
    /// The kind of a street type, null when none has it.
    /// </summary>
    public StreetKind? Find(StreetType type) => (uint)type < (uint)byId.Length ? byId[(int)type] : null;

    /// <summary>
    /// The kind of a name, null when none has it.
    /// </summary>
    public StreetKind? Named(string name) => Array.Find(all, k => k.Name == name);

    /// <summary>
    /// The kinds and searches of a mod set: every piece of the registries <see cref="StreetKindNames.Registry"/> and
    /// <see cref="StreetKindNames.SearchRegistry"/>. The base game's four must keep their names and ids, a mod's kind takes an
    /// id of 4 to 255 that no other has, and a kind's upgrade and search must be there.
    /// </summary>
    public static StreetKindSet Resolve(NamedImplementations named)
    {
        var kinds = new List<StreetKind>();
        if (named.Registry(StreetKindNames.Registry) is { } registry)
            foreach (var e in registry.Entries)
                if (named.TryGet<IStreetKind>(StreetKindNames.Registry, e.Name, out var kind)) kinds.Add(new StreetKind(e.Name, kind));
        var searches = new Dictionary<string, IStreetSearchRule>(StringComparer.Ordinal);
        if (named.Registry(StreetKindNames.SearchRegistry) is { } searchRegistry)
            foreach (var e in searchRegistry.Entries)
                if (named.TryGet<IStreetSearchRule>(StreetKindNames.SearchRegistry, e.Name, out var search)) searches[e.Name] = search;
        return Of(kinds, searches);
    }

    // the checks of Resolve over kinds read from their pieces
    static StreetKindSet Of(List<StreetKind> kinds, IReadOnlyDictionary<string, IStreetSearchRule> searches)
    {
        kinds.Sort((a, b) => a.Type != b.Type ? ((int)a.Type).CompareTo((int)b.Type) : string.CompareOrdinal(a.Name, b.Name));
        for (int i = 1; i < kinds.Count; i++)
            if (kinds[i].Type == kinds[i - 1].Type)
                throw new InvalidOperationException($"the street kinds {kinds[i - 1].Name} and {kinds[i].Name} share the id {(int)kinds[i].Type}");
        string[] baseNames = { StreetKindNames.Land, StreetKindNames.Upgraded, StreetKindNames.Water, StreetKindNames.Sea };
        for (int id = 0; id < baseNames.Length; id++)
            if (id >= kinds.Count || (int)kinds[id].Type != id || kinds[id].Name != baseNames[id])
                throw new InvalidOperationException($"the street kind {baseNames[id]} (id {id}) of the base game is missing or has another id (a mod's kind needs an id of {FirstModId} to {LastId})");
        foreach (var k in kinds)
        {
            if ((int)k.Type is < 0 or > LastId || (int)k.Type >= baseNames.Length && (int)k.Type < FirstModId)
                throw new InvalidOperationException($"the street kind {k.Name} has the id {(int)k.Type}: a mod's kind needs an id of {FirstModId} to {LastId}");
            if (!float.IsFinite(k.SpeedFactor) || k.SpeedFactor <= 0f)
                throw new InvalidOperationException($"the street kind {k.Name} has the speed factor {k.SpeedFactor}: it must be above 0");
            if (k.UpgradesToName is { } up)
            {
                k.UpgradesTo = kinds.Find(o => o.Name == up)
                    ?? throw new InvalidOperationException($"the street kind {k.Name} upgrades to {up}, which is no street kind");
                if (ReferenceEquals(k.UpgradesTo, k)) throw new InvalidOperationException($"the street kind {k.Name} upgrades to itself");
            }
            k.Search = searches.TryGetValue(k.SearchName, out var s) ? s
                : throw new InvalidOperationException($"the street kind {k.Name} is searched by {k.SearchName}, which is no street search");
        }
        return new StreetKindSet(kinds.ToArray());
    }

    /// <summary>
    /// The base game's four kinds and three searches alone, for a tool or a test without a world.
    /// </summary>
    public static StreetKindSet Base { get; } = Of([
            new(StreetKindNames.Land, new CoreGameLandStreet()), new(StreetKindNames.Upgraded, new CoreGameUpgradedStreet()),
            new(StreetKindNames.Water, new CoreGameWaterStreet()), new(StreetKindNames.Sea, new CoreGameSeaStreet())],
        new Dictionary<string, IStreetSearchRule>
        {
            [StreetKindNames.LandSearch] = new CoreGameLandStreetSearch(),
            [StreetKindNames.WaterSearch] = new CoreGameWaterStreetSearch(),
            [StreetKindNames.SeaSearch] = new CoreGameSeaStreetSearch(),
        });
}

/// <summary>
/// A street search, the three virtual slots of <c>NLogic::AStarStreet</c> (vtable S 007f89c8, streets-transport.md §3.2) for
/// the kinds that name it (<see cref="IStreetKind.Search"/>): the endpoint test, the preparation and the step cost of the map's
/// <see cref="AStar"/>, over the parameters of the street under construction that <see cref="StreetSearch"/> holds (the player,
/// the type, the path so far, the street whose cells may be entered, the search's own state). One instance serves every
/// search of the world, so what a search remembers between its questions lives in <see cref="StreetSearch.State"/>.
/// </summary>
[ModApi(Since = "0.4")]
[Slot(StreetKindNames.SearchRegistry, Pieces = true)]
public interface IStreetSearchRule
{
    /// <summary>
    /// Slot 0, <c>CanSearch</c>: false ends the search without a path.
    /// </summary>
    bool CanSearch(StreetSearch search, AStarQuery query);

    /// <summary>
    /// Slot 1, <c>PrepareSearch</c>, once before the first step.
    /// </summary>
    void PrepareSearch(StreetSearch search, AStarQuery query);

    /// <summary>
    /// Slot 2, <c>GetStepCost</c>: the cost of the step from <paramref name="a"/> to <paramref name="b"/>, −1 when it is not
    /// taken.
    /// </summary>
    int StepCost(StreetSearch search, AStarQuery query, GridCell a, GridCell b, int arg);
}

/// <summary>
/// core.game's land search (the land and the upgraded street): <c>CanSearch</c> S 00776180 asks
/// <see cref="StreetNetSystem.CanStreetPassCell"/> of the target; <c>GetStepCost</c> S 00776500: <c>b</c> a free owned cell;
/// unless <c>b</c> is the search's <c>from</c>, a street bit on <c>b</c> needs the allowed street in layer 2 and <c>b</c> must
/// not be in the path so far; no flag in layer 0 on <c>b</c> unless it is <c>from</c>; the cost <c>base(a→b) + base(b→a)</c>
/// with the free walkers' base cost (<see cref="FreeWalkStepCost"/>, S 00676840), −1 when the first term is −1.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(StreetKindNames.LandSearch)]
public sealed class CoreGameLandStreetSearch : IStreetSearchRule
{
    /// <inheritdoc/>
    public bool CanSearch(StreetSearch search, AStarQuery query) =>
        search.Net.CanStreetPassCell(MapGrid.Of(query.To), search.Player, search.Mode, search.AllowedStreet);

    /// <inheritdoc/>
    public void PrepareSearch(StreetSearch search, AStarQuery query) { }

    /// <inheritdoc/>
    public int StepCost(StreetSearch search, AStarQuery query, GridCell a, GridCell b, int arg)
    {
        var map = search.Net.Map;
        var cell = MapGrid.Of(b);
        if (!map.Query.IsOwnedCellFree(cell, search.Player, false)) return -1;
        bool isFrom = b == query.From;
        if (!isFrom)
        {
            if (map.HasBits(cell, GridBits.Street))
            {
                var id = map.ObjectAt(cell, EntityKind.Street);
                if (!id.IsValid || id != search.AllowedStreet) return -1;
            }
            if (search.InPath(cell)) return -1;
        }
        if (map.ObjectAt(cell, EntityKind.Flag).IsValid && !isFrom) return -1;
        int cost = search.FreeWalkCost(query, a, b, arg);
        if (cost != -1) cost += search.FreeWalkCost(query, b, a, arg);
        return cost;
    }
}

/// <summary>
/// core.game's water search: <c>CanSearch</c> S 00776180 asks <see cref="StreetNetSystem.CanStreetStepTo"/>;
/// <c>GetStepCostMode2</c> S 00776330: the street bit, path and flag tests of the land search; then a step from a water cell or
/// the search's <c>from</c> into water (or out of it onto the target), never between two land cells; no border, logic object
/// or ship tile on <c>b</c>, which must be the player's; 2 onto the shore, 1 onto shallow water as the match's
/// <c>net.waterStreet</c> asks it (<see cref="StreetNetSystem.IsWaterStreetCell"/>, <c>Map_IsShallowWaterCell</c>
/// S 0052e550), −1 otherwise.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(StreetKindNames.WaterSearch)]
public sealed class CoreGameWaterStreetSearch : IStreetSearchRule
{
    /// <inheritdoc/>
    public bool CanSearch(StreetSearch search, AStarQuery query) =>
        search.Net.CanStreetStepTo(MapGrid.Of(query.From), MapGrid.Of(query.To), search.Player, search.PathSoFar, search.AllowedStreet);

    /// <inheritdoc/>
    public void PrepareSearch(StreetSearch search, AStarQuery query) { }

    /// <inheritdoc/>
    public int StepCost(StreetSearch search, AStarQuery query, GridCell a, GridCell b, int arg)
    {
        var map = search.Net.Map;
        var to = MapGrid.Of(b);
        var from = MapGrid.Of(a);
        uint bits = map.GridStateAt(to);
        bool isFrom = b == query.From;
        if (!isFrom)
        {
            if ((bits & GridBits.Street) != 0)
            {
                var id = map.ObjectAt(to, EntityKind.Street);
                if (!id.IsValid || id != search.AllowedStreet) return -1;
            }
            if (search.InPath(to)) return -1;
        }
        if (map.ObjectAt(to, EntityKind.Flag).IsValid && !isFrom) return -1;
        uint fromBits = map.GridStateAt(from);
        bool toWater = (bits & GridBits.Water) != 0, fromWater = (fromBits & GridBits.Water) != 0;
        if (!(isFrom || (toWater && (a == query.To || fromWater)))) return -1;
        if (!toWater && !fromWater) return -1;
        if ((bits & (GridBits.Border | GridBits.LogicObject | GridBits.ShipTile)) != 0) return -1;
        if (map.TerritoryAt(to) != search.Player) return -1;
        if ((bits & GridBits.Shore) != 0) return 2;
        return search.Net.IsWaterStreetCell(to, search.Player) ? 1 : -1;
    }
}

/// <summary>
/// core.game's sea search: <c>CanSearch</c> S 00776180 asks <see cref="StreetRules.IsHarborExitTransition"/>;
/// <c>PrepareSearch</c> S 00776260 sets the search's state (<see cref="StreetSearch.State"/>) from the target: a harbour exit,
/// 1 when the start is one too, else 0; a harbour, 2; <c>GetStepCostMode3</c> S 007761f0: in state 0 or 2 every step costs 1,
/// otherwise only a step onto a ship route cell (1, else −1).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(StreetKindNames.SeaSearch)]
public sealed class CoreGameSeaStreetSearch : IStreetSearchRule
{
    /// <inheritdoc/>
    public bool CanSearch(StreetSearch search, AStarQuery query) =>
        StreetRules.IsHarborExitTransition(search.Net.Map, MapGrid.Of(query.From), MapGrid.Of(query.To));

    /// <inheritdoc/>
    public void PrepareSearch(StreetSearch search, AStarQuery query)
    {
        var map = search.Net.Map;
        uint to = map.GridStateAt(MapGrid.Of(query.To));
        if ((to & GridBits.HarbourExit) != 0) search.State = (map.GridStateAt(MapGrid.Of(query.From)) & GridBits.HarbourExit) != 0 ? 1 : 0;
        else if ((to & GridBits.Harbour) != 0) search.State = 2;
    }

    /// <inheritdoc/>
    public int StepCost(StreetSearch search, AStarQuery query, GridCell a, GridCell b, int arg)
    {
        if (search.State != 0 && search.State != 2) return search.Net.Map.HasBits(MapGrid.Of(b), GridBits.ShipRoute) ? 1 : -1;
        return 1;
    }
}
