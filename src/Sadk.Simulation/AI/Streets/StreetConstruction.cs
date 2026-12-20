using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Streets;

/// <summary>
/// <c>NAI::StreetConstruction</c> (ctor S 005a33e4, <c>Store</c> S 005a2280; ai-player.md §3.7): every 7 ticks one step of the
/// search that connects the player's flags to each other. A cursor walks the player's flags (the street net's list, creation
/// order); from a source flag that stands at a building or a harbour, a flood fill finds the nearest own flag in another
/// walking net (<see cref="SearchFromFlag"/>), and seven strategy steps (<see cref="EvaluateStrategy"/>) plan and build the
/// cheapest connection.
/// </summary>
public sealed class StreetConstruction
{
    readonly AiPlayer player;
    readonly List<MapPos> tried = new();
    // the one plan the strategies run, restarted before each (Plan), and a copy of a plan's path
    AiStreetPlan? plan;
    readonly List<MapPos> pathCells = new();

    internal StreetConstruction(AiPlayer player) => this.player = player;

    ComputerPlayerSystem System => player.System;

    StreetNetSystem Net => player.World.System<StreetNetSystem>();

    int Owner => player.GamePlayer.Index;

    /// <summary>
    /// +0x08.
    /// </summary>
    public bool Active { get; private set; }

    /// <summary>
    /// +0x0c: the cursor into the player's flag list (u32).
    /// </summary>
    public uint Step { get; private set; }

    /// <summary>
    /// +0x10: the 64-bit Unique of the current source flag, −1 for none.
    /// </summary>
    public long SourceId { get; private set; } = -1;

    /// <summary>
    /// +0x18: the source flag's cell (not saved by the original).
    /// </summary>
    public MapPos SourceCell { get; private set; } = MapPos.None;

    /// <summary>
    /// +0x20.
    /// </summary>
    public int RetryCount { get; private set; }

    /// <summary>
    /// +0x24: the cells of the flags the search must not find (the source's first).
    /// </summary>
    public IReadOnlyList<MapPos> TriedTargets => tried;

    /// <summary>
    /// +0x40: the street cell (strategy 2) or plan path cell (strategy 5) the best connection ends on.
    /// </summary>
    public MapPos Via { get; private set; } = MapPos.None;

    /// <summary>
    /// +0x48 / +0x4c.
    /// </summary>
    public int BestCost { get; private set; } = 1000;

    public int BestCost2 { get; private set; } = 1000;

    /// <summary>
    /// The street plans of <see cref="StrategyStep"/> and <see cref="BestStrategy"/> (<c>BuildStreetTo</c> S 005a3050,
    /// ai-player.md §3.7; the original names none): none (after a retry), a direct plan, a plan to a flag-capable cell of the
    /// target's street, a plan between the flags then from the target's flag or from the source's flag, a plan between the flags
    /// then to a flag-capable cell of the path, a direct plan with water streets, and the last step that builds the best variant.
    /// </summary>
    public static class Strategies
    {
        public const int None = 0, Direct = 1, ToTargetStreet = 2, ViaTargetFlag = 3, ViaSourceFlag = 4, ViaPathCell = 5,
            WaterStreet = 6, Build = 7;
    }

    /// <summary>
    /// +0x50 / +0x54: the constructor leaves both at 7, so the first target found after activation is put on the tried list
    /// once before it is evaluated.
    /// </summary>
    public int BestStrategy { get; private set; } = Strategies.Build;

    public int StrategyStep { get; private set; } = Strategies.Build;

    /// <summary>
    /// +0x58: the target found by the previous search.
    /// </summary>
    public MapPos LastTarget { get; private set; } = MapPos.None;

    /// <summary>
    /// <c>StreetConstruction::Activate</c> (the folded body S 005a1f10): cursor 0, source −1, active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        Step = 0;
        SourceId = -1;
        Active = true;
    }

    /// <summary>
    /// <c>StreetConstruction::Update</c> S 005a3ed0 (read 2026-10-16). Nothing without own flags. A cursor at or past the end
    /// wraps to 0, clears the map at +0x34 and resets the search. The flag at the cursor: with the current source's id and an
    /// empty tried list its cell goes on the list; with a lower id the update ends; with a higher id it becomes the source
    /// (after the cursor moved on and the search was reset, when retries or tried targets were pending) and its cell goes on
    /// the list. Then the search from the flag.
    /// </summary>
    public void Update()
    {
        var flags = Net.FlagsOf(Owner);
        if (flags.Count == 0) return;
        if ((uint)flags.Count <= Step)
        {
            Step = 0;
            ResetSearch();
        }
        var flag = flags[(int)Step];
        long id = flag.Id.Value;
        if (id == SourceId)
        {
            if (tried.Count == 0)
            {
                SourceCell = flag.Cell;
                tried.Add(SourceCell);
            }
        }
        else
        {
            if (id < SourceId) return;
            if (RetryCount != 0 || tried.Count != 0)
            {
                Step++;
                ResetSearch();
            }
            SourceId = id;
            SourceCell = flag.Cell;
            tried.Add(SourceCell);
        }
        SearchFromFlag(flag);
    }

    /// <summary>
    /// <c>StreetConstruction::SearchFromFlag</c> S 005a3d00 (read 2026-10-16). A flag with neither a building (+0x1c) nor a
    /// harbour (+0x17c) moves the cursor on. Otherwise the flood fill (<see cref="AiFlagSearch"/>, shallow water allowed) from
    /// the flag's cell for an own flag in another walking net that is not on the tried list; none: the cursor moves on.
    /// Found: when the source has streets and the found flag has none, the found flag goes on the tried list and a retry is
    /// counted. Found again (the same cell as last time): the next strategy step, until step 7; a build in step 7 moves the
    /// cursor on; with the steps used up the target goes on the tried list and a retry is counted. Found first: only
    /// remembered.
    /// </summary>
    public void SearchFromFlag(Flag flag)
    {
        if (!flag.Building.IsValid && !flag.Harbour.IsValid)
        {
            Step++;
            ResetSearch();
            return;
        }
        int sourceLinks = flag.Links.Count;
        var query = System.FlagSearch(flag.Cell, Owner, tried, flag.NetContinent(1), true, player.Limits.FlagSearchRadius);
        if (System.FindStreetFlag(query) is not { } found)
        {
            Step++;
            ResetSearch();
            return;
        }
        if (sourceLinks != 0 && found.Links.Count == 0)
        {
            tried.Add(found.Cell);
            RetryOrAdvanceStep();
            return;
        }
        if (found.Cell == LastTarget)
        {
            if (StrategyStep != Strategies.Build)
            {
                StrategyStep++;
                if (EvaluateStrategy(flag, found))
                {
                    Step++;
                    ResetSearch();
                }
                return;
            }
            tried.Add(found.Cell);
            RetryOrAdvanceStep();
            return;
        }
        LastTarget = found.Cell;
    }

    /// <summary>
    /// <c>StreetConstruction::RetryOrAdvanceStep</c> S 005a2950: one more retry; past 5
    /// (<see cref="Sadk.Engine.Content.AiLimitsSection.StreetRetries"/>) the cursor moves on and the search is
    /// reset, else only the strategy state (costs 1000, steps 0, via and last target −1).
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    void RetryOrAdvanceStep()
    {
        RetryCount++;
        if (RetryCount > player.Limits.StreetRetries)
        {
            Step++;
            ResetSearch();
            return;
        }
        ResetStrategy();
    }

    /// <summary>
    /// <c>StreetConstruction::ResetSearch</c> S 005a2400: no retries, the tried list emptied, no source, the strategy state reset.
    /// </summary>
    public void ResetSearch()
    {
        RetryCount = 0;
        tried.Clear();
        SourceId = -1;
        SourceCell = MapPos.None;
        ResetStrategy();
    }

    void ResetStrategy()
    {
        BestStrategy = Strategies.None;
        StrategyStep = Strategies.None;
        BestCost = 1000;
        BestCost2 = 1000;
        Via = MapPos.None;
        LastTarget = MapPos.None;
    }

    /// <summary>
    /// <c>StreetConstruction::EvaluateStrategy(source, target)</c> S 005a34a0 (read 2026-10-16), the strategy step of
    /// <see cref="StrategyStep"/>; steps 1..6 remember the cheapest variant and answer false, step 7 builds it.
    /// <list type="number">
    /// <item>A direct plan source → target (<see cref="AiStreetPlan.PlanPath"/>), kept when valid and shorter than the best.</item>
    /// <item>For each street of the target flag (its links in order) of type 0 or 1, each inner cell where a flag of the street's
    /// owner may stand: a plan source → cell, kept with the cell.</item>
    /// <item>(3, 4) <see cref="AiStreetPlan.PlanBetweenFlags"/>(source, target), length ≤ best, then a plan from the target (3)
    /// or the source (4) to the far end of the latched street, kept when shorter than the second best (both costs set).</item>
    /// <item>(5) the same first plan; then for every cell of its path where a flag may stand a plan from the far end cell to
    /// it, kept with the cell when shorter than the second best.</item>
    /// <item>(6) a direct plan with the player's <c>waterStreets</c> switch (+0x99).</item>
    /// <item>(7) builds the best (<see cref="ComputerPlayerSystem.BuildStreetTo"/>, land streets): 1 to the target, 2 to the via
    /// cell; 3 / 4 plan again, remove the latched street, build source → target, then target (3) or source (4) → far end; 5
    /// plan again, remove the latched street, build source → target, then from the removed street's flag that is not the
    /// target to the via cell; 6 plan the water path again and build it in segments (<see cref="BuildPathInSegments"/>).
    /// The best variant is cleared after step 7.</item>
    /// </list>
    /// The plans of steps 1..6 draw logic random numbers when they find a path (§8); step 7 plans again and draws again.
    /// </summary>
    public bool EvaluateStrategy(Flag from, Flag to)
    {
        switch (StrategyStep)
        {
            case Strategies.Direct:
            {
                var plan = Plan(to);
                if (plan.Valid)
                {
                    plan.PlanPath(from.Cell, to.Cell, false);
                    if (plan.Valid && plan.PathLength < BestCost)
                    {
                        BestCost = plan.PathLength;
                        BestStrategy = StrategyStep;
                    }
                }
                return false;
            }
            case Strategies.ToTargetStreet:
            {
                var plan = Plan(to);
                if (plan.Valid)
                {
                    var q = player.Map.Query;
                    var links = to.Links;
                    for (int li = 0; li < links.Count; li++)
                    {
                        var street = links[li].Street;
                        if (!street.StreetKind.TakesFlags) continue;
                        int last = street.Path.Count - 1;
                        for (int i = 1; i < last; i++)
                        {
                            var cell = street.Path[i];
                            if (!q.CanPlaceFlagAt(cell, street.Owner, false)) continue;
                            plan.PlanPath(from.Cell, cell, false);
                            if (plan.Valid && plan.PathLength < BestCost)
                            {
                                BestCost = plan.PathLength;
                                Via = cell;
                                BestStrategy = StrategyStep;
                            }
                        }
                    }
                }
                return false;
            }
            case Strategies.ViaTargetFlag:
            case Strategies.ViaSourceFlag:
            {
                var plan = Plan(null);
                var second = StrategyStep == Strategies.ViaTargetFlag ? to : from;
                plan.PlanBetweenFlags(from, to);
                int length = plan.PathLength;
                if (plan.Valid && length <= BestCost)
                {
                    plan.PlanPath(second.Cell, plan.EndCell, false);
                    if (plan.Valid && plan.PathLength < BestCost2)
                    {
                        BestCost = length;
                        BestCost2 = plan.PathLength;
                        BestStrategy = StrategyStep;
                    }
                }
                return false;
            }
            case Strategies.ViaPathCell:
            {
                var plan = Plan(null);
                plan.PlanBetweenFlags(from, to);
                int length = plan.PathLength;
                if (plan.Valid && length <= BestCost)
                {
                    var q = player.Map.Query;
                    // a copy: every plan below overwrites the plan's path
                    plan.CopyPathTo(pathCells);
                    var end = plan.EndCell;
                    foreach (var cell in pathCells)
                    {
                        if (!q.CanPlaceFlagAt(cell, from.Owner, false)) continue;
                        plan.PlanPath(end, cell, false);
                        if (plan.Valid && plan.PathLength < BestCost2)
                        {
                            BestCost = length;
                            BestCost2 = plan.PathLength;
                            BestStrategy = StrategyStep;
                            Via = cell;
                        }
                    }
                }
                return false;
            }
            case Strategies.WaterStreet:
            {
                var plan = Plan(to);
                if (plan.Valid)
                {
                    plan.PlanPath(from.Cell, to.Cell, player.WaterStreets);
                    if (plan.Valid && plan.PathLength < BestCost)
                    {
                        BestCost = plan.PathLength;
                        BestStrategy = StrategyStep;
                    }
                }
                return false;
            }
            case Strategies.Build:
            {
                bool built = BuildBest(from, to);
                BestStrategy = 0;
                return built;
            }
            default:
                return false;
        }
    }

    // the plan as a new one bound to the flag (valid and active), or unbound and not valid with null (AiStreetPlan.Restart)
    AiStreetPlan Plan(Flag? to)
    {
        var p = plan ??= new AiStreetPlan(System);
        p.Restart(to);
        return p;
    }

    public bool BuildBest(Flag from, Flag to)
    {
        var sys = System;
        switch (BestStrategy)
        {
            case Strategies.Direct:
                return sys.BuildStreetTo(from, to.Cell, StreetType.Land);
            case Strategies.ToTargetStreet:
                return sys.BuildStreetTo(from, Via, StreetType.Land);
            case Strategies.ViaTargetFlag:
            case Strategies.ViaSourceFlag:
            {
                var plan = Plan(null);
                plan.PlanBetweenFlags(from, to);
                bool built = false;
                if (plan.Valid)
                {
                    Net.RemoveStreet(plan.Street!.Id);
                    sys.BuildStreetTo(from, to.Cell, StreetType.Land);
                    built = sys.BuildStreetTo(BestStrategy == Strategies.ViaTargetFlag ? to : from, plan.EndCell, StreetType.Land);
                }
                return built;
            }
            case Strategies.ViaPathCell:
            {
                var plan = Plan(null);
                plan.PlanBetweenFlags(from, to);
                bool built = false;
                if (plan.Valid)
                {
                    var street = plan.Street!;
                    // the street's flag that is not the target, resolved before the street goes
                    var other = street.Start == to ? street.End : street.Start;
                    Net.RemoveStreet(street.Id);
                    sys.BuildStreetTo(from, to.Cell, StreetType.Land);
                    // [deviation: crash] S 005a34a0: the original builds from the resolved reference unguarded
                    if (other is not null) built = sys.BuildStreetTo(other, Via, StreetType.Land);
                }
                return built;
            }
            case Strategies.WaterStreet:
            {
                var plan = Plan(to);
                bool built = false;
                if (plan.Valid)
                {
                    plan.PlanPath(from.Cell, to.Cell, true);
                    // the original segments the path even when the plan is too long; without any path (an empty vector) it
                    // would read before its start, so nothing is built then
                    var path = plan.Path;
                    if (path.Count > 0) built = BuildPathInSegments(from, path);
                }
                return built;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// <c>StreetConstruction::BuildPathInSegments(source, plan)</c> S 005a3170 (read 2026-10-16): along the path, wherever the
    /// water bit 0x4 changes, a flag is wanted on the land cell next to the change (the cell itself for water → land, the cell
    /// before for land → water), unless that is the source flag's cell: placed when a flag may stand there, else an own flag
    /// there, else a spot next to the water cell of the change (<see cref="FindFlagSpotNearCell"/>); none: false. The segment
    /// up to it is built from the previous segment's flag (type 2 when it ran over water, else 0; a failed build answers
    /// false), and the flag starts the next segment; reaching the path's last cell answers true. After the walk the last
    /// segment is built to the last cell.
    /// </summary>
    public bool BuildPathInSegments(Flag from, IReadOnlyList<MapPos> path)
    {
        var sys = System;
        var map = player.Map;
        var q = map.Query;
        bool previous = false;
        Flag segmentStart = from;
        for (int i = 0; i < path.Count; i++)
        {
            bool water = map.HasBits(path[i], GridBits.Water);
            if (water != previous)
            {
                // a water start cell would make the original read before the path
                if (water && i == 0) return false;
                var flagCell = water ? path[i - 1] : path[i];
                if (flagCell != from.Cell)
                {
                    Flag? flag = q.CanPlaceFlagAt(flagCell, Owner, false) ? Net.LogicPlaceFlag(Owner, flagCell) : Net.FindFlagAt(Owner, flagCell);
                    flag ??= FindFlagSpotNearCell(water ? path[i] : path[i - 1], ref flagCell);
                    if (flag is null) return false;
                    if (!sys.BuildStreetTo(segmentStart, flagCell, previous ? StreetType.Water : StreetType.Land)) return false;
                    segmentStart = flag;
                    if (flagCell == path[^1]) return true;
                }
            }
            previous = water;
        }
        return sys.BuildStreetTo(segmentStart, path[^1], previous ? StreetType.Water : StreetType.Land);
    }

    /// <summary>
    /// <c>StreetConstruction::FindFlagSpotNearCell</c> S 005a2090: over the six neighbours of the centre (from its direction-4
    /// neighbour, then one step in each of the directions 0..4) in the map and strictly nearer to <paramref name="pos"/> than the
    /// best so far: a cell where a flag may stand moves <paramref name="pos"/> there; an own flag moves it there and is
    /// remembered (a later free cell may still move the position, the remembered flag stays). Without a remembered flag:
    /// <c>PlaceOrFindFlagAt</c> S 005a2030 at the final position (placed when allowed, else the own flag there, else null).
    /// </summary>
    public Flag? FindFlagSpotNearCell(MapPos centre, ref MapPos pos)
    {
        var map = player.Map;
        var q = map.Query;
        Flag? found = null;
        int best = int.MaxValue;
        var c = HexGrid.Step(centre, 4);
        for (int dir = 0; dir < 6; dir++)
        {
            if (map.InMap(c))
            {
                int d = HexGrid.Distance(c, pos);
                if (d < best)
                {
                    if (q.CanPlaceFlagAt(c, Owner, false))
                    {
                        pos = c;
                        best = d;
                    }
                    else if (Net.FindFlagAt(Owner, c) is { } f)
                    {
                        found = f;
                        pos = c;
                        best = d;
                    }
                }
            }
            c = HexGrid.Step(c, dir);
        }
        if (found is not null) return found;
        return q.CanPlaceFlagAt(pos, Owner, false) ? Net.LogicPlaceFlag(Owner, pos) : Net.FindFlagAt(Owner, pos);
    }

    /// <summary>
    /// <c>StreetConstruction::Store</c> S 005a2280: the tag <c>AI StreetConstruction</c> v2; active; the cursor (u32); the source id
    /// (one 64-bit write); retries; the tried cells; the map at +0x34 (count, then {int, Unique} per entry; [known] only
    /// <c>StreetConstruction::Load</c> S 005a3bd0, through <c>StdMap_IntUnique_Subscript</c> S 005a2ce0, inserts into it; the ctor
    /// S 005a33b0 creates it empty and <c>Update</c> S 005a3ed0 clears it, so every save the original writes has count 0); via; the two
    /// costs; best variant; strategy step; last target. The source flag's cell is the remake's own and goes to its extension
    /// (<see cref="AiRemakeStateSystem"/>).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI StreetConstruction", 2);
        w.Bool(Active);
        w.UInt32(Step);
        w.Int64(SourceId);
        w.Int32(RetryCount);
        w.Cells(tried);
        w.Count(0);
        w.Cell(Via);
        w.Int32(BestCost);
        w.Int32(BestCost2);
        w.Int32(BestStrategy);
        w.Int32(StrategyStep);
        w.Cell(LastTarget);
    }

    /// <summary>
    /// <c>StreetConstruction::Load</c> S 005a3bd0: version 0 holds a 64-bit value in place of the cursor (read and dropped, cursor
    /// 0); the source id only from version 2 (else the constructor's −1); the entries of the map at +0x34 are read and dropped
    /// (the next update clears that map, and nothing reads it); the source's cell stays unknown until the remake's extension or
    /// the next update sets it.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        int v = r.Section("AI StreetConstruction", 0, 1, 2);
        Active = r.Bool();
        if (v < 1)
        {
            r.Int64();
            Step = 0;
        }
        else Step = r.UInt32();
        SourceId = v > 1 ? r.Int64() : -1;
        RetryCount = r.Int32();
        tried.Clear();
        tried.AddRange(r.Cells());
        int entries = r.Count(24);
        for (int i = 0; i < entries; i++)
        {
            r.Int32();
            r.Unique();
        }
        Via = r.Cell();
        BestCost = r.Int32();
        BestCost2 = r.Int32();
        BestStrategy = r.Int32();
        StrategyStep = r.Int32();
        LastTarget = r.Cell();
        SourceCell = MapPos.None;
    }

    /// <summary>
    /// The remake's extension: the source flag's cell (+0x18), which the original does not save.
    /// </summary>
    public void SetSourceCell(MapPos cell) => SourceCell = cell;
}
