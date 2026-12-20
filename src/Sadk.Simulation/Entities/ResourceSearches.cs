using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// <c>NResources::AnimalAStar::GetStepCost</c> S 00543490 (map-resources.md §3.12, read 2026-10-16), the step cost of the
/// animals' shared path search (<c>NResources::System +0x48</c>; slot 0 <c>CanSearch</c> is the base's "true" S 0041eca0 and
/// slot 2 the empty <c>PrepareSearch</c> S 005657b0, vtable S 007e7f64): the free walkers' base cost (with <c>arg</c> 0), −1
/// stays −1; then +4 when <c>b</c> is mining ground (0x10), +2 when it has the street bit (0x2), +2 when an animal is
/// registered on it; and for a type that avoids buildings: +2 when a flag stands on <c>b</c>, else +4 more on a street; +10
/// for every in-map cell of the spiral of radius 1 around <c>b</c> (<c>b</c> itself and its six neighbours) that holds a
/// building in object layer 1. The numbers are the animal type's <see cref="AnimalLimitsSection"/> (the executable's by default),
/// read once when the search's animal is set.
/// </summary>
sealed class AnimalStepCost : IAStarStepCost
{
    readonly MapSystem map;
    readonly ResourceSystem resources;
    readonly FreeWalkStepCost baseCost;

    public AnimalStepCost(MapSystem map, ResourceSystem resources)
    {
        this.map = map;
        this.resources = resources;
        baseCost = new FreeWalkStepCost(map.Grid, map.Grid);
    }

    AnimalDef animal = new();
    AnimalLimitsSection limits = new();

    /// <summary>
    /// +0x48: the property of the animal whose path is searched (set by <c>NResources::Path::FindPath</c> S 00543b20); its
    /// step costs (<see cref="AnimalDef.Limits"/>) are read from it.
    /// </summary>
    public AnimalDef Animal
    {
        get => animal;
        set
        {
            animal = value;
            limits = value.Limits;
        }
    }

    public bool CanSearch(AStarQuery query, int arg) => true;

    public void PrepareSearch(AStarQuery query) { }

    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
    {
        int cost = baseCost.GetStepCost(query, a, b, arg);
        if (cost == -1) return -1;
        var cell = MapGrid.Of(b);
        uint bits = map.GridStateAt(cell);
        var l = limits;
        if ((bits & GridBits.Mining) != 0) cost += l.MiningStepCost;
        bool street = (bits & GridBits.Street) != 0;
        if (street) cost += l.StreetStepCost;
        if (resources.AnimalsAt(cell).Count > 0) cost += l.OccupiedStepCost;
        if (animal.AvoidBuildings)
        {
            if (map.ObjectAt(cell, EntityKind.Flag).IsValid) cost += l.FlagStepCost;
            else if (street) cost += l.BareStreetStepCost;
            foreach (var c in HexGrid.SpiralWalk(cell, l.BuildingStepRadius))
                if (map.InMap(c) && map.ObjectAt(c, EntityKind.Building).IsValid) cost += l.BuildingStepCost;
        }
        return cost;
    }
}

/// <summary>
/// <c>ai::game::AnimalRoamSearch</c> (map-resources.md §3.10, read 2026-10-16): the flood-fill predicate of an animal's roam
/// search. <c>Init</c> S 00543950 draws the countdown <c>rnd % (3d(d + 1)) + 1</c> with <c>d</c> the move distance (one draw);
/// <c>CanEnterCell</c> S 00543900: within the range of the home cell, and walkable unless it is the start cell;
/// <c>VisitCell</c> S 005439b0: a cell with the mining (0x10) or the border (0x20) bit, or with an animal on it, is skipped;
/// with <c>avoidBuildings</c> it becomes the fallback and is skipped when a building (object layer 1) stands on an in-map cell
/// of the spiral of radius 2 around it; otherwise it becomes the target and the countdown goes down; the search stops
/// when the countdown is below 1.
/// </summary>
sealed class AnimalRoamSearch(MapSystem map, ResourceSystem resources) : IFloodFillPredicate
{
    AnimalDef animal = null!;
    MapPos centre;
    int countdown;

    /// <summary>
    /// The search set up for an animal (<c>Init</c> S 00543950, one draw), its result cleared: the resource system keeps one, so
    /// a roam allocates nothing.
    /// [decision: closed — the roam's own search object, set up by ResourceSystem.Roam; a mod roams an animal through Roam or its behaviour]
    /// </summary>
    public AnimalRoamSearch Reset(AnimalDef animal, MapPos home, SimRandom random)
    {
        this.animal = animal;
        centre = home;
        int d = animal.MoveDistance;
        int n = (d + 1) * d * 3;
        uint rnd = random.Next();
        // the original divides by n with no test (a type with move distance 0 would stop the game); the remake takes 1
        countdown = n > 0 ? (int)(rnd % (uint)n) + 1 : 1;
        Target = MapPos.None;
        Fallback = MapPos.None;
        return this;
    }

    /// <summary>
    /// +0x14: the last accepted cell, or none.
    /// </summary>
    public MapPos Target { get; private set; } = MapPos.None;

    /// <summary>
    /// +0x1c: the last free cell next to a building, or none.
    /// </summary>
    public MapPos Fallback { get; private set; } = MapPos.None;

    public bool CanExpand(GridCell from, GridCell to)
    {
        if (HexGrid.Distance(centre, MapGrid.Of(to)) > animal.Range) return false;
        return from == to || map.Grid.IsWalkable(to);
    }

    public bool Visit(GridCell c)
    {
        var cell = MapGrid.Of(c);
        // the start cell may lie outside the map (an animal that stepped off it); the original reads past its grid there
        if (!map.InMap(cell)) return false;
        uint bits = map.GridStateAt(cell);
        if ((bits & (GridBits.Mining | GridBits.Border)) != 0) return false;
        if (resources.AnimalsAt(cell).Count == 0)
        {
            if (animal.AvoidBuildings)
            {
                Fallback = cell;
                foreach (var s in HexGrid.SpiralWalk(cell, animal.Limits.RoamBuildingRadius))
                    if (map.InMap(s) && map.ObjectAt(s, EntityKind.Building).IsValid) return false;
            }
            Target = cell;
            countdown--;
        }
        return countdown < 1;
    }
}

/// <summary>
/// <c>ai::game::FreeResourceSearch</c> (map-resources.md §3.9, read 2026-10-16), the predicate of
/// <c>Resources_FindNearestFreeDeposit</c> S 00540870. <c>CanExpand</c> S 00542b60: the start cell always; a deposit cell
/// without the cliff bit from a walkable cell or from the centre; else a walkable cell within the radius.
/// <c>IsTarget</c> S 00542a30: within the radius, a deposit whose good is the key, no building reserves it, available and not
/// being removed, and for a key with <see cref="Logic.GoodRulesDef.FreeDepositNeedsNoTimer"/> (the original's
/// <c>wood</c> and <c>stone</c>) without a running time-to-live.
/// </summary>
sealed class FreeDepositSearch(MapSystem map, ResourceSystem resources) : IFloodFillPredicate
{
    MapPos centre;
    RegistryEntry? key;
    int radius;
    bool needsNoTimer;

    /// <summary>
    /// The search set up for another question, its result cleared: the resource system keeps one, so a search allocates
    /// nothing.
    /// </summary>
    public FreeDepositSearch Reset(MapPos centre, RegistryEntry? key, int radius)
    {
        this.centre = centre;
        this.key = key;
        this.radius = radius;
        needsNoTimer = key is not null && Logic.GoodRulesDef.Of(key)?.FreeDepositNeedsNoTimer == true;
        Found = null;
        return this;
    }

    public Deposit? Found { get; private set; }

    public bool CanExpand(GridCell from, GridCell to)
    {
        if (from == to) return true;
        var cell = MapGrid.Of(to);
        if (map.ObjectAt(cell, EntityKind.Deposit).IsValid && !map.HasBits(cell, GridBits.Cliff)
            && (map.Grid.IsWalkable(from) || MapGrid.Of(from) == centre))
            return true;
        return map.Grid.IsWalkable(to) && HexGrid.Distance(cell, centre) <= radius;
    }

    public bool Visit(GridCell c)
    {
        var cell = MapGrid.Of(c);
        if (HexGrid.Distance(cell, centre) > radius) return false;
        if (resources.DepositAt(cell) is not { } d) return false;
        if (d.Definition?.Good?.Entry != key || d.ReservingBuilding.IsValid || !d.IsAvailable || d.DepletedTicks != 0) return false;
        // Deposit::IsDepletedGrowingOrTemporary S 0053e860
        if (needsNoTimer && d.NeedsUpdate) return false;
        Found = d;
        return true;
    }
}

/// <summary>
/// <c>ai::movie::EmptyPlaceSearch</c> (map-resources.md §3.9 "Planting", read 2026-10-16), the predicate of
/// <c>LookForEmptyPlace::Start</c> S 00779330 (run by S 00778f30). <c>CanEnterCell</c> S 0077e5c0: the start cell always,
/// else walkable and explored by the building's owner. <c>VisitCell</c> S 0077e660: a cell within the radius where the
/// planting type fits with clearance is collected; the search stops once 11 are collected or the visited cell is farther than
/// <c>radius + 4</c>.
/// </summary>
sealed class EmptyPlaceSearch(MapSystem map, ResourceSystem resources, MapPos centre, int radius, DepositDef type, int player,
    List<MapPos> candidates, GathererLimitsSection limits) : IFloodFillPredicate
{
    // the candidates S 0077e660 stops at, and how far beyond the radius it runs (GathererLimitsSection)
    readonly int maxCandidates = limits.PlantingCandidates, overreach = limits.PlantingOverreach;

    public bool CanExpand(GridCell from, GridCell to)
    {
        if (from == to) return true;
        return map.Grid.IsWalkable(to) && player >= 0 && player < PlayerTable.SlotCount && map.IsExplored(MapGrid.Of(to), player);
    }

    public bool Visit(GridCell c)
    {
        var cell = MapGrid.Of(c);
        int distance = HexGrid.Distance(cell, centre);
        if (distance <= radius && resources.CanPlaceDepositWithClearance(cell, type)) candidates.Add(cell);
        return candidates.Count >= maxCandidates || distance > radius + overreach;
    }
}

/// <summary>
/// <c>ai::movie::ScholarDiggingSearch</c> (map-resources.md §3.8 "Geologist", read 2026-10-16), the predicate of
/// <c>SearchScholarDiggingPosition::Start</c> S 007794b0 (run by S 00779130). <c>CanEnterCell</c> S 0077e6d0: the start cell
/// always, else walkable and explored by the settler's owner. <c>VisitCell</c> S 0077e730: a diggable cell
/// (<see cref="ResourceSystem.IsDiggable"/>) is collected; the search stops as soon as one is collected or the visited cell is
/// farther than the radius from the start.
/// </summary>
sealed class ScholarDiggingSearch(MapSystem map, ResourceSystem resources, MapPos centre, int radius, int player, List<MapPos> candidates)
    : IFloodFillPredicate
{
    public bool CanExpand(GridCell from, GridCell to)
    {
        if (from == to) return true;
        return map.Grid.IsWalkable(to) && player >= 0 && player < PlayerTable.SlotCount && map.IsExplored(MapGrid.Of(to), player);
    }

    public bool Visit(GridCell c)
    {
        var cell = MapGrid.Of(c);
        if (resources.IsDiggable(cell)) candidates.Add(cell);
        return candidates.Count > 0 || HexGrid.Distance(cell, centre) > radius;
    }
}

/// <summary>
/// <c>ai::game::HuntableAnimalSearch</c> (map-resources.md §3.10, read 2026-10-16), the predicate of
/// <c>Resources_FindNearestHuntableAnimal</c> S 005407a0. <c>CanExpand</c> S 005429c0: the start cell always, else walkable and
/// within the radius. <c>IsTarget</c> S 00542c40: the first animal on the cell that is alive and unreserved
/// (<c>FindHuntableAnimalAt</c> S 0053ee60), with stack goods for the hunter's tribe, whose walk target (+0x38) the hunter's
/// player has explored.
/// </summary>
sealed class HuntableAnimalSearch : IFloodFillPredicate
{
    readonly MapSystem map;
    readonly ResourceSystem resources;
    readonly MapPos centre;
    readonly int radius, player;
    readonly RegistryEntry? tribe;

    public HuntableAnimalSearch(MapSystem map, ResourceSystem resources, int player, RegistryEntry? tribe, MapPos centre, int radius)
    {
        this.map = map;
        this.resources = resources;
        this.player = player;
        this.tribe = tribe;
        this.centre = centre;
        this.radius = radius;
    }

    public Animal? Found { get; private set; }

    public bool CanExpand(GridCell from, GridCell to) =>
        from == to || (HexGrid.Distance(MapGrid.Of(to), centre) <= radius && map.Grid.IsWalkable(to));

    public bool Visit(GridCell c)
    {
        if (resources.FindHuntableAnimalAt(MapGrid.Of(c)) is not { } a) return false;
        if (ResourceSystem.StackGoodCount(a, tribe) == 0) return false;
        if (!map.InMap(a.Target) || player < 0 || player >= PlayerTable.SlotCount || !map.IsExplored(a.Target, player)) return false;
        Found = a;
        return true;
    }
}
