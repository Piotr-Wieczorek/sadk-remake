using Sadk.Engine;
using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <remarks>
/// <para>
/// Deposits (map-resources.md §3.9): growth, removal, creation, harvest, sowing, the searches the jobs call.
/// </para>
/// </remarks>
public sealed partial class ResourceSystem
{
    static readonly DepositDef DefaultDeposit = new();

    // the property lookup GetOrInsertDepositProperty gives a type without a record the defaults
    static DepositDef DefOf(Deposit d) => d.Definition ?? DefaultDeposit;

    /// <summary>
    /// <c>NResources::Deposit::Update</c> S 005431a0 (read 2026-10-16): while the growth is below 1 and at least the type's start
    /// size it grows by the type's speed (float32, <c>speed + growth</c>); then, while not depleting, a positive time-to-live
    /// counts down when no building reserves the deposit and at 0 the deposit is marked depleted; while depleting the removal
    /// counter goes up. The growth is <c>resources.depositGrowth</c>'s while a mod layers it (<see cref="IDepositGrowthRule"/>).
    /// <c>[decision: closed — the active list's update; its growth is resources.depositGrowth, its removal update data]</c>
    /// </summary>
    void UpdateDeposit(Deposit d)
    {
        var def = DefOf(d);
        var rule = GrowthRule;
        if (rule.IsBase)
        {
            if (d.Growth < 1.0f && d.Growth >= def.GrowingStartSize) d.Growth = def.GrowingSpeed + d.Growth;
        }
        else d.Growth = NextGrowth(rule, d, def);
        if (d.DepletedTicks == 0)
        {
            if (d.TtlWithoutOwner > 0 && !d.ReservingBuilding.IsValid && --d.TtlWithoutOwner == 0) MarkDepleted(d);
        }
        else d.DepletedTicks++;
    }

    RuleSlot<IDepositGrowthRule>? growthRule;

    RuleSlot<IDepositGrowthRule> GrowthRule => growthRule ??= World.Rules.Slot<IDepositGrowthRule>();

    // a layered resources.depositGrowth's answer for the deposit, checked: finite, the growth's sign kept
    static float NextGrowth(RuleSlot<IDepositGrowthRule> rule, Deposit d, DepositDef def)
    {
        float next = rule.Top.Next(new DepositGrowthQuery(d, def, d.Growth));
        if (!float.IsFinite(next) || (next < 0f) != (d.Growth < 0f))
            throw new InvalidOperationException($"resources.depositGrowth answered {next} for deposit {d.Id} at {d.Cell} (growth {d.Growth}): it must be finite and keep the growth's sign");
        return next;
    }

    /// <summary>
    /// <c>Deposit::MarkDepleted</c> S 00542de0: the removal counter starts at 1; a deposit the scene knows (growth ≥ 0) is
    /// announced as disappearing (<see cref="DepositDepleted"/>).
    /// <c>[decision: closed — the countdown's end; a mod depletes a deposit through SetDepositTtl, which puts it on the active list]</c>
    /// </summary>
    void MarkDepleted(Deposit d)
    {
        d.DepletedTicks = 1;
        if (d.Growth >= 0.0f) World.Emit(new DepositDepleted(d.Id, d.DepletedTicks));
    }

    /// <summary>
    /// <c>NResources::System::RemoveResource</c> S 0053f2a0: out of the active list (its first occurrence) and the vector, the
    /// deposit destroyed, out of the id index, the construction flags around its cell invalidated.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void RemoveDeposit(Deposit d, RemoveReason reason)
    {
        active.Remove(d);
        deposits.Remove(d);
        Destroy(d, reason);
        depositById.Remove(d.Id);
        var map = Map;
        World.MapBatch.InvalidateConstructionAround(d.Cell, map.Width, map.Height);
    }

    /// <summary>
    /// <c>Deposit::dtor</c> S 005430a0: object layer 3, grid bit 0x80 and, for a blocking type, bit 0x1 of its cell cleared; the
    /// "deposit removed" event for a deposit the scene knows (growth ≥ 0); the reserving building unlinked.
    /// <c>[decision: closed — a step of RemoveDeposit, which takes the deposit out of every list first]</c>
    /// </summary>
    void Destroy(Deposit d, RemoveReason reason)
    {
        var map = Map;
        if (map.InMap(d.Cell))
        {
            if (map.ObjectAt(d.Cell, EntityKind.Deposit) == d.Id) map.ClearObject(d.Cell, EntityKind.Deposit);
            map.ClearBits(d.Cell, GridBits.Deposit);
            if (DefOf(d).Blocking) map.ClearBits(d.Cell, GridBits.Blocked);
        }
        if (d.Growth >= 0.0f) World.Emit(d.Removed(reason));
        if (d.ReservingBuilding.IsValid)
        {
            var building = d.ReservingBuilding;
            d.ReservingBuilding = EntityId.None;
            foreach (var h in LinkHandlers) h.DepositUnlinked(building, d);
        }
    }

    /// <summary>
    /// The two constructors' common part (S 005432d0, S 00542f80): a new id, the type's time-to-live.
    /// <c>[decision: closed — a step of CreateDeposit and AddDepositFull, the operations that place a deposit]</c>
    /// </summary>
    Deposit NewDeposit(RegistryEntry type, MapPos cell)
    {
        var d = new Deposit { Type = type, TypeId = type.Id, Cell = cell };
        d.Id = World.Ids.NewId();
        d.TtlWithoutOwner = DefOf(d).LifeTime;
        return d;
    }

    void Place(Deposit d)
    {
        var map = Map;
        map.SetObject(d.Cell, EntityKind.Deposit, d.Id);
        map.SetBits(d.Cell, GridBits.Deposit);
        if (DefOf(d).Blocking) map.SetBits(d.Cell, GridBits.Blocked);
    }

    /// <summary>
    /// <c>NResources::System::CreateDeposit(type, cell, full)</c> S 00540b40 with <c>Deposit::ctor_AtCell</c> S 005432d0 (read
    /// 2026-10-16): a new id; the type's time-to-live; <b>one draw</b> <c>dir = rnd % 6</c>, and the drawing vertex is the cell's
    /// sample vertex stepped once in <c>dir</c> when that lies in the vertex grid and the type has a random offset, else the
    /// sample vertex itself; object layer 3, grid bit 0x80 and, blocking, 0x1. Growth −1 (not shown), or full (1, shown).
    /// Then into the id index and the vector, onto the active list when it needs updates; the doodads on its vertex are
    /// checked (at once, or at the batch's close) and the construction flags around the cell invalidated.
    /// </summary>
    [ModApi]
    public Deposit CreateDeposit(RegistryEntry type, MapPos cell, bool full, AddReason reason = AddReason.Placed)
    {
        var map = Map;
        var d = NewDeposit(type, cell);
        uint rnd = World.Random.Next();
        var sample = cell.SampleVertex;
        var stepped = HexGrid.Step(sample, (int)(rnd % 6));
        d.FinePos = map.InVertexGrid(stepped) && DefOf(d).RandomFinePosOffsetState ? stepped : sample;
        Place(d);
        if (full) SetAmountFull(d, reason);
        depositById.Put(d);
        deposits.Add(d);
        if (d.NeedsUpdate) active.Add(d);
        World.MapBatch.CheckDoodadsAt(d.FinePos);
        World.MapBatch.InvalidateConstructionAround(cell, map.Width, map.Height);
        return d;
    }

    /// <summary>
    /// <c>NResources::System::AddDepositFull(type, cell, finePos)</c> S 00540aa0 (a harvest's next stage): a new deposit drawn at
    /// the given vertex, no draw, full (shown); into the id index and the vector, never onto the active list here.
    /// </summary>
    public Deposit AddDepositFull(RegistryEntry type, MapPos cell, FinePos finePos, AddReason reason = AddReason.Placed)
    {
        var d = NewDeposit(type, cell);
        d.FinePos = finePos;
        Place(d);
        SetAmountFull(d, reason);
        depositById.Put(d);
        deposits.Add(d);
        return d;
    }

    /// <summary>
    /// <c>Deposit::SetAmountFull</c> S 00542dc0: growth 1 and "deposit shown".
    /// <c>[decision: closed — a step of the creation, which announces the deposit once; its growth is resources.depositGrowth]</c>
    /// </summary>
    void SetAmountFull(Deposit d, AddReason reason)
    {
        d.Growth = 1.0f;
        World.Emit(d.Added(reason));
    }

    /// <summary>
    /// <c>Deposit::ResetAmountFromProperty</c> S 00542da0: growth = the type's start size and "deposit shown".
    /// <c>[decision: closed — a step of the creation from a script and of Sow, which announce the deposit once]</c>
    /// </summary>
    void ResetAmountFromProperty(Deposit d)
    {
        d.Growth = DefOf(d).GrowingStartSize;
        World.Emit(d.Added(AddReason.Placed));
    }

    /// <summary>
    /// Lua <c>map.createDeposit(x, y, type, full)</c> S 005ad7e0: inside the map only; <see cref="CreateDeposit"/>, and a deposit
    /// that is not full starts at its type's start size (shown, growing).
    /// </summary>
    public Deposit? CreateDepositFromScript(RegistryEntry type, MapPos cell, bool full)
    {
        if (!Map.InMap(cell)) return null;
        var d = CreateDeposit(type, cell, full);
        if (!full) ResetAmountFromProperty(d);
        return d;
    }

    /// <summary>
    /// The sowing of <c>NMovie::Working::Update</c> S 0077ebf0, working mode 0 (and mode 2 on a deposit that is not available):
    /// when the type has underground patterns, <b>one draw</b> picks one (<c>rnd % count</c>) and it becomes the pattern of the
    /// deposit's cell (the original's pick is a signed <c>IDIV</c>, S 0077ec58 / S 0077ecbf; <c>LogicRandom_Next</c> never
    /// exceeds 0x7ffffffe, so the unsigned modulo here gives the same index); then the growth starts at the type's start size (<c>ResetAmountFromProperty</c>, "deposit shown").
    /// </summary>
    public void Sow(Deposit d) => Sow(d, EntityId.None);

    /// <summary>
    /// <see cref="Sow(Deposit)"/> by the worker of <paramref name="by"/> (the forester's or the farmer's building), then
    /// <see cref="DepositSown"/>, made while wanted.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void Sow(Deposit d, EntityId by)
    {
        var def = DefOf(d);
        if (def.UndergroundPatterns.Count > 0)
        {
            var pick = def.UndergroundPatterns[(int)(World.Random.Next() % (uint)def.UndergroundPatterns.Count)];
            if (pick.Entry?.Id is { } pattern) SetCellPattern(d.Cell, pattern);
        }
        ResetAmountFromProperty(d);
        if (World.Wants<DepositSown>()) World.Emit(new DepositSown(d.Id, d.Type, d.Cell, by));
    }

    /// <summary>
    /// <c>MapModifier::SetCellPattern(cell, pattern)</c> S 00674360 (map-resources.md §3.3, §3.4), not deferred: nothing when the
    /// pattern is the same; else bit 0x1 follows the new <c>blocked</c> when the two differ, the pattern is stored, and the
    /// bits 0x10 (mining: <c>forMining</c>), 0x200 (buildable: <c>forBuilding</c> and neither <c>forMining</c> nor
    /// <c>blocked</c>) and 0x20000 (ship ground: <c>forShip</c> and neither <c>forBuilding</c> nor <c>blocked</c>) are refreshed
    /// where their pattern flag differs; a bit that changes empties the cell's ground resource. Then the pattern change is
    /// announced and the construction flags around the cell invalidated. [known: <c>NMovie::Working::Update</c> S 0077ebf0 pushes
    /// deferNotify = 0 (S 0077ec6c, S 0077ecd3) to S 00674360, which then calls <c>NotifyCellRectChanged(cell, cell)</c> and
    /// <c>MapUpdateBatch::InvalidateConstructionAroundCell</c> S 00532400 (radius 4)]
    /// </summary>
    public void SetCellPattern(MapPos cell, int pattern)
    {
        if (!ApplyCellPattern(cell, pattern)) return;
        var map = Map;
        World.Emit(new MapChanged(MapLayer.Patterns, new GridRect(cell.X, cell.Y, cell.X, cell.Y)));
        World.MapBatch.InvalidateConstructionAround(cell, map.Width, map.Height);
    }

    /// <summary>
    /// <c>MapModifier::SetCellPattern(cell, pattern, deferNotify = 1)</c> S 00674360: the pattern and its bits as in
    /// <see cref="SetCellPattern(MapPos, int)"/>, but no announcement and no construction invalidation; a changed cell only grows
    /// the modifier's cell dirty rectangle (<c>MapRect::ExpandToPoint</c> S 00676550 on +0x2c), which
    /// <see cref="ExchangePatternInRect"/> flushes.
    /// <c>[decision: closed — a step of ExchangePatternInRect, which flushes the dirty rectangle]</c>
    /// </summary>
    void SetCellPatternDeferred(MapPos cell, int pattern, ref GridRect dirty)
    {
        if (ApplyCellPattern(cell, pattern)) dirty = dirty.Include(cell);
    }

    /// <summary>
    /// <c>MapModifier::ExchangePatternInRect(x0, y0, x1, y1, from, to, noFlush = 0)</c> S 00674470 (from
    /// <c>logic.map_exchangePatternType</c> S 005b00e0): x outer, y inner over the inclusive rectangle, every cell of pattern
    /// <paramref name="from"/> gets <paramref name="to"/> deferred (<see cref="SetCellPatternDeferred"/>, S 006744af pushes 1);
    /// then <c>MapModifier_FlushDirtyRects</c> S 006730e0, cell half: one pattern announcement for the unexpanded dirty
    /// rectangle (<c>NotifyCellRectChanged</c> S 00677d20), the rectangle grown by 4 cells on every side
    /// (<see cref="PatternFlushRect"/>, asked of <c>map.patternFlush</c>: <see cref="PatternFlush"/>), the construction flags of
    /// exactly that rectangle recomputed at once
    /// (<c>ConstructionMap::RecomputeRect</c> S 00675880, whatever the map-update batch's nesting), the rectangle reset. No
    /// doodad check: the deferred path never touches the map-update batch.
    /// <para>[TODO] S 006730e0: the elevation half (a pending elevation dirty rectangle +0x3c inflated by 16, announced, the cliff
    /// markers S 0067be50 and the construction flags of its cells recomputed) is not run here; the remake's elevation edits flush
    /// at the close of their map-update bracket (<see cref="MapSystem.HeightsChanged"/>).</para>
    /// </summary>
    public void ExchangePatternInRect(int x0, int y0, int x1, int y1, int from, int to)
    {
        var map = Map;
        var dirty = GridRect.Empty;
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                var c = new MapPos(x, y);
                if (map.PatternAt(c) == from) SetCellPatternDeferred(c, to, ref dirty);
            }
        if (dirty.IsEmpty) return;
        World.Emit(new MapChanged(MapLayer.Patterns, dirty));
        map.RecomputeConstruction(PatternFlush.ConstructionRect(new PatternFlushQuery(dirty, map.Width, map.Height)));
    }

    IPatternFlushRule? patternFlush;

    /// <summary>
    /// The match's <c>map.patternFlush</c> (<see cref="IPatternFlushRule"/>).
    /// </summary>
    public IPatternFlushRule PatternFlush => patternFlush ??= World.Rules.TryGet<IPatternFlushRule>(out var r) ? r : new CoreGamePatternFlush();

    /// <summary>
    /// The construction rectangle of <c>MapModifier_FlushDirtyRects</c> S 006730e0 for a cell dirty rectangle: the corners
    /// (min − 4) and (max + 4), each clamped to the map, added to the rectangle (<c>ExpandToPoint</c>), so
    /// <c>[minX − 4 .. maxX + 4] × [minY − 4 .. maxY + 4]</c> clamped (core.game's <c>map.patternFlush</c>,
    /// <see cref="CoreGamePatternFlush"/>).
    /// <para>
    /// [original-bug] S 006730e0: the original moves all four bounds by −4 (<c>SUB EAX/ECX/EBP/EBX, 4</c>, disassembly
    /// S 006732c4..00673327), so its rectangle is <c>[minX − 4 .. maxX] × [minY − 4 .. maxY]</c> and never reaches the four cells
    /// beyond the maximum (+ 4 is meant for the far corner). The remake grows it on every side.
    /// </para>
    /// </summary>
    public static GridRect PatternFlushRect(GridRect dirty, int width, int height)
    {
        if (dirty.IsEmpty) return dirty;
        int Cx(int v) => Math.Min(Math.Max(v, 0), width - 1);
        int Cy(int v) => Math.Min(Math.Max(v, 0), height - 1);
        return dirty.Include(Cx(dirty.X0 - 4), Cy(dirty.Y0 - 4)).Include(Cx(dirty.X1 + 4), Cy(dirty.Y1 + 4));
    }

    /// <summary>
    /// The common part of both <c>SetCellPattern</c> paths (S 00674360): false when the cell already has the pattern; else the
    /// bits refreshed and the pattern stored.
    /// <c>[decision: closed — a step of SetCellPattern and ExchangePatternInRect, which announce the change]</c>
    /// </summary>
    bool ApplyCellPattern(MapPos cell, int pattern)
    {
        var map = Map;
        int old = map.PatternAt(cell);
        if (old == pattern) return false;
        var o = PatternOf(old);
        var n = PatternOf(pattern);
        if (o.Blocked != n.Blocked)
        {
            if (n.Blocked) map.SetBits(cell, GridBits.Blocked);
            else map.ClearBits(cell, GridBits.Blocked);
        }
        map.SetPattern(cell, pattern);
        if (o.ForMining != n.ForMining) Refresh(map, cell, GridBits.Mining, n.ForMining);
        if (o.ForBuilding != n.ForBuilding) Refresh(map, cell, GridBits.Buildable, n.ForBuilding && !n.ForMining && !n.Blocked);
        if (o.ForShip != n.ForShip) Refresh(map, cell, GridBits.ShipGround, n.ForShip && !n.ForBuilding && !n.Blocked);
        return true;
    }

    internal PatternDef PatternOf(int id) =>
        World.Registry is { } r && r.TryGetById(BaseKinds.Pattern, id, out var e) && e.Definition is PatternDef p ? p : new PatternDef();

    void Refresh(MapSystem map, MapPos cell, uint bit, bool on)
    {
        bool was = map.HasBits(cell, bit);
        if (was == on) return;
        if (on) map.SetBits(cell, bit);
        else map.ClearBits(cell, bit);
        if (map.ResourceAt(cell) != CellResource.None)
        {
            map.SetResource(cell, CellResource.None);
            World.Emit(new MapChanged(MapLayer.GroundResources, new GridRect(cell.X, cell.Y, cell.X, cell.Y)));
        }
    }

    /// <summary>
    /// <c>NResources::System::HarvestDepositAt(cell)</c> S 00540c40 (read 2026-10-16), the deposit of the cell's layer 3: a type
    /// without a next stage is marked depleted and put on the active list (removed 19 updates later) and leaves its
    /// <c>doodadAfterDestruction</c> at its vertex; a type with one is removed at once (out of the active list, the id index and
    /// the vector, destroyed) and, inside a map-update batch, the next stage is added full at the same cell and vertex and
    /// the construction flags around the cell invalidated. Returns the next stage, or null.
    /// </summary>
    [ModApi]
    public Deposit? HarvestDepositAt(MapPos cell) => HarvestDepositAt(cell, EntityId.None);

    /// <summary>
    /// <see cref="HarvestDepositAt(MapPos)"/> by the worker of <paramref name="by"/> (the gatherer's building), then
    /// <see cref="DepositHarvested"/>, made while wanted.
    /// </summary>
    [ModApi(Since = "0.4")]
    public Deposit? HarvestDepositAt(MapPos cell, EntityId by)
    {
        var d = DepositAt(cell) ?? throw new InvalidOperationException($"no deposit at {cell} to harvest");
        var def = DefOf(d);
        bool listed = active.Contains(d);
        if (def.NextDeposit?.Entry is not { } next)
        {
            MarkDepleted(d);
            if (!listed) active.Add(d);
            if (def.DoodadAfterDestruction?.Entry is { } doodad) World.System<DoodadSystem>().Add(doodad, d.FinePos);
            if (World.Wants<DepositHarvested>()) World.Emit(new DepositHarvested(d.Id, d.Type, d.Cell, EntityId.None, by));
            return null;
        }
        active.Remove(d);
        depositById.Remove(d.Id);
        deposits.Remove(d);
        Destroy(d, RemoveReason.Removed);
        var map = Map;
        World.MapBatch.Begin();
        var stage = AddDepositFull(next, d.Cell, d.FinePos);
        World.MapBatch.InvalidateConstructionAround(d.Cell, map.Width, map.Height);
        World.MapBatch.End();
        if (World.Wants<DepositHarvested>()) World.Emit(new DepositHarvested(d.Id, d.Type, d.Cell, stage.Id, by));
        return stage;
    }

    /// <summary>
    /// <c>NResources::System::KillDepositAt(cell)</c> S 00540e60 (Lua <c>map.killDeposits</c>): the cell's deposit is marked
    /// depleted and put on the active list when it is not on it.
    /// </summary>
    [ModApi]
    public void KillDepositAt(MapPos cell)
    {
        var d = DepositAt(cell) ?? throw new InvalidOperationException($"no deposit at {cell}");
        bool listed = active.Contains(d);
        MarkDepleted(d);
        if (!listed) active.Add(d);
    }

    /// <summary>
    /// <c>NResources::System::SetDepositTtl</c> S 00540740 (a woodcutter's <c>Working::Start</c>: <c>workDuration + 5</c>): the
    /// time-to-live is set; a deposit that is not depleting, grown and had none goes onto the active list first.
    /// </summary>
    public void SetDepositTtl(Deposit d, int ttl)
    {
        if (d.DepletedTicks == 0 && d.Growth >= 1.0f && d.TtlWithoutOwner < 0) active.Add(d);
        d.TtlWithoutOwner = ttl;
    }

    /// <summary>
    /// A building reserves a deposit (the deposit side of <c>VillageLink_LinkDeposit</c>: <c>reservingBuilding</c> +0x30).
    /// </summary>
    public void Reserve(Deposit d, EntityId building) => d.ReservingBuilding = building;

    /// <summary>
    /// A building gives a deposit up (the deposit side of <c>VillageLink_UnlinkDeposit</c>; a harvest unlinks before
    /// <see cref="HarvestDepositAt"/>).
    /// </summary>
    public void Release(Deposit d) => d.ReservingBuilding = EntityId.None;

    /// <summary>
    /// <c>Resources_FindNearestFreeDeposit(pos, good, radius)</c> S 00540870 (map-resources.md §3.9): breadth-first from the
    /// building's anchor (<see cref="FreeDepositSearch"/>) for a deposit whose good is the wanted good's mining good
    /// (<c>GoodDef.MiningGood</c>, good property +0xbc); null when none.
    /// </summary>
    [ModApi]
    public Deposit? FindNearestFreeDeposit(MapPos start, RegistryEntry good, int radius)
    {
        var key = (good.Definition as GoodDef)?.MiningGood?.Entry;
        var search = (freeDepositSearch ??= new FreeDepositSearch(Map, this)).Reset(start, key, radius);
        return Flood.Run(MapGrid.Of(start), search) ? search.Found : null;
    }

    // the one free-deposit search, set up again per question (the searches run one at a time)
    FreeDepositSearch? freeDepositSearch;

    /// <summary>
    /// <c>NResources::System::RemoveResourceAt(cell)</c> S 0053f790: the deposit of the cell's object layer 3 removed at once
    /// (<c>RemoveResource</c> S 0053f2a0; a forester whose walk to his new sapling cannot start, S 0077bc50); nothing without one.
    /// </summary>
    [ModApi]
    public void RemoveDepositAt(MapPos cell)
    {
        if (DepositAt(cell) is { } d) RemoveDeposit(d, RemoveReason.Removed);
    }

    /// <summary>
    /// The flood fill of <c>NMovie::LookForEmptyPlace::Start</c> S 00779330 (<see cref="EmptyPlaceSearch"/>, map-resources.md
    /// §3.9 "Planting"): breadth-first from the building's anchor through walkable cells the player explored, collecting the
    /// cells within <paramref name="radius"/> where <see cref="CanPlaceDepositWithClearance"/> holds for <paramref name="type"/>,
    /// into <paramref name="candidates"/> in visiting order. True only when the search was stopped (11 candidates, or a
    /// visited cell farther than <c>radius + 4</c>: <see cref="GathererLimitsSection.PlantingCandidates"/>,
    /// <see cref="GathererLimitsSection.PlantingOverreach"/>); an exhausted area gives false whatever it collected.
    /// </summary>
    public bool FindEmptyPlaces(MapPos anchor, int radius, DepositDef type, int player, List<MapPos> candidates)
    {
        var search = new EmptyPlaceSearch(Map, this, anchor, radius, type, player, candidates, Config.Gatherers);
        return Flood.Run(MapGrid.Of(anchor), search);
    }

    /// <summary>
    /// <c>GameQuery::IsCellDiggableByScholar</c> S 0052dfa0 (map-resources.md §3.8 "Geologist"): the mining bit (0x10) set; none
    /// of blocked (0x1), deposit (0x80) and logic object (0x400); no flag (layer 0) and no dig reservation (layer 4) on the cell;
    /// no temporary sign doodad on its sample vertex (<see cref="DoodadSystem.FindAtCell"/> with type 1).
    /// </summary>
    [ModApi]
    public bool IsDiggable(MapPos cell)
    {
        var map = Map;
        if (!map.InMap(cell)) return false;
        bool sign = World.System<DoodadSystem>().FindAtCell(cell, DoodadType.Sign) is not null;
        uint bits = map.GridStateAt(cell);
        return !sign && (bits & GridBits.Blocked) == 0 && (bits & GridBits.Deposit) == 0 && (bits & GridBits.LogicObject) == 0
               && (bits & GridBits.Mining) != 0 && !map.ObjectAt(cell, EntityKind.Flag).IsValid
               && !map.ObjectAt(cell, CellLayer.DigReservation).IsValid;
    }

    /// <summary>
    /// The flood fill of <c>SearchScholarDiggingPosition::Start</c> S 007794b0 (<see cref="ScholarDiggingSearch"/>): breadth-first
    /// from <paramref name="start"/> through walkable cells the player explored; the first diggable cell visited is collected
    /// into <paramref name="candidates"/>. True when the search was stopped (a candidate, or a visited cell farther than
    /// <paramref name="radius"/>).
    /// </summary>
    public bool FindDigPlace(MapPos start, int radius, int player, List<MapPos> candidates)
    {
        if (!Map.InMap(start)) return false;
        var search = new ScholarDiggingSearch(Map, this, start, radius, player, candidates);
        return Flood.Run(MapGrid.Of(start), search);
    }

    /// <summary>
    /// <c>Afforest_PickRandomDepositForCell</c> S 0077bb30 with <c>PropertiesDb::PickRandomDepositForPattern</c> S 005477e0:
    /// <b>one draw</b>; among all deposit types in ascending signed id order whose tree types contain both the cell pattern's
    /// <c>treeType</c> and the map's tree set, the <c>rnd % count</c>-th; null when none.
    /// </summary>
    public RegistryEntry? PickRandomDepositTypeForCell(MapPos cell)
    {
        var pattern = PatternOf(Map.PatternAt(cell));
        uint rnd = World.Random.Next();
        if (World.Registry is not { } registry) return null;
        var fits = registry.EntriesById(BaseKinds.Deposit)
            .Where(e => e.Definition is DepositDef d && d.TreeTypes.Contains(pattern.TreeType) && d.TreeTypes.Contains(MapTreeType)).ToList();
        return fits.Count == 0 ? null : fits[(int)(rnd % (uint)fits.Count)];
    }

    /// <summary>
    /// <c>GameQuery::CanPlaceDepositAt(cell, type)</c> S 0052eb10, S 0052e150 (map-resources.md §3.9): no flag on the cell; none
    /// of the bits street, water, shore, cliff, deposit, building footprint, logic object, harbour; the pattern neither
    /// blocked, for mining nor for ships; a type with tree types needs a pattern with a tree type, one that needs a
    /// plantable pattern a pattern for planting.
    /// </summary>
    [ModApi]
    public bool CanPlaceDepositAt(MapPos cell, DepositDef type)
    {
        var map = Map;
        if (!map.InMap(cell) || map.ObjectAt(cell, EntityKind.Flag).IsValid) return false;
        uint forbidden = GridBits.Street | GridBits.Water | GridBits.Shore | GridBits.Cliff | GridBits.Deposit | GridBits.Building
                         | GridBits.LogicObject | GridBits.Harbour;
        if ((map.GridStateAt(cell) & forbidden) != 0) return false;
        var p = PatternOf(map.PatternAt(cell));
        if (p.Blocked || p.ForMining || p.ForShip) return false;
        if (type.TreeTypes.Count > 0 && p.TreeType == -1) return false;
        return !type.NeedForPlantablePattern || p.ForPlanting;
    }

    /// <summary>
    /// <c>GameQuery::CanPlaceDepositWithClearance</c> S 0052ef40: <see cref="CanPlaceDepositAt"/>, and neither the cell nor one of
    /// its in-map neighbours is blocked (0x1).
    /// </summary>
    [ModApi]
    public bool CanPlaceDepositWithClearance(MapPos cell, DepositDef type)
    {
        if (!CanPlaceDepositAt(cell, type)) return false;
        var map = Map;
        foreach (var c in HexGrid.SpiralWalk(cell, 1))
            if (map.InMap(c) && map.HasBits(c, GridBits.Blocked)) return false;
        return true;
    }
}
