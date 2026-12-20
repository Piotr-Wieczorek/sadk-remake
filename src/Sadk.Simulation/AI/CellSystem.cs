using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// <c>MinMaxCellIterator</c> (ai-player.md §7; ctor S 005a7ec0): a row-major cursor over the AI cells of the map, from
/// (0, 0) to the cell of <c>(width + 15, height + 15)</c> (exclusive). <c>AICellIterator_Advance</c> S 005a7d90 steps x,
/// wraps to the next row, and to (0, 0) after the last (answering true for the wrap).
/// </summary>
public sealed class MinMaxCellIterator
{
    public int X { get; internal set; }
    public int Y { get; internal set; }
    public int LimitX { get; private set; }
    public int LimitY { get; private set; }

    public GridPos Pos => new(X, Y);

    internal void Init(int width, int height)
    {
        X = Y = 0;
        LimitX = (width + 15) / 16;
        LimitY = (height + 15) / 16;
    }

    /// <summary>
    /// The limit as a save holds it (<c>MinMaxCellIterator::Load</c> S 005a7e30).
    /// </summary>
    public void Set(int limitX, int limitY)
    {
        LimitX = limitX;
        LimitY = limitY;
    }

    /// <summary>
    /// S 005a7d90.
    /// </summary>
    public bool Advance()
    {
        X++;
        if (X < LimitX) return false;
        Y++;
        X = 0;
        if (Y < LimitY) return false;
        Y = 0;
        return true;
    }

    /// <summary>
    /// <c>MinMaxCellIterator::IsInterior</c> S 005a7dc0: <c>0 &lt; x &lt; limitX</c> and <c>0 &lt; y &lt; limitY</c> (row and
    /// column 0 excluded, as the original tests).
    /// </summary>
    public bool IsInterior(GridPos p) => p.X > 0 && p.Y > 0 && p.X < LimitX && p.Y < LimitY;
}

/// <summary>
/// <c>NAI::CellSystem</c> (ai-player.md §3.2): the player's cells in creation order (the vector) and by Unique (the map), and
/// the five periodic sub-steps (<c>CellSystem::Update</c> S 0058aac0): CellFull expiry (37), CellExpansion (19),
/// CellDepotCreation (1423), CellValidator (5), CellClearing (53). The expansion and depot/clearing steps are built in
/// <c>Expansion/</c> and <c>Economy/</c>.
/// </summary>
public sealed partial class CellSystem
{
    readonly List<AiCell> cells = new();
    readonly Dictionary<GridPos, AiCell> byPos = new();

    internal CellSystem(AiPlayer player) => Player = player;

    public AiPlayer Player { get; }

    public bool Active { get; private set; }

    /// <summary>
    /// The cells in creation order (+0x0c).
    /// </summary>
    public IReadOnlyList<AiCell> All => cells;

    /// <summary>
    /// <c>CellValidator</c>'s cursor (+0x88).
    /// </summary>
    public MinMaxCellIterator Validator { get; } = new();

    internal void Activate()
    {
        Active = true;
        Validator.Init(Player.Map.Width, Player.Map.Height);
        ActivateExpansionStep();
        ActivateEconomySteps();
    }

    internal void Clear()
    {
        foreach (var c in cells.ToList()) RemoveCell(c);
        Active = false;
    }

    /// <summary>
    /// <c>CellSystem::GetCellAtPosition</c> S 0058aeb0.
    /// </summary>
    public AiCell? At(GridPos pos) => byPos.GetValueOrDefault(pos);

    public AiCell? ById(EntityId id) => cells.FirstOrDefault(c => c.Id == id);

    /// <summary>
    /// <c>CellSystem::AddCell</c> S 0058b2b0: a new cell initialised at the position (<c>Cell::Init</c> S 005949e0: the no-depot
    /// trigger armed, one Unique drawn), filed by Unique and appended to the vector, then announced to the territory map.
    /// </summary>
    public AiCell AddCell(GridPos pos)
    {
        var c = new AiCell(Player);
        c.Init(pos, Player.Now, Player.World.Ids.NewId());
        cells.Add(c);
        byPos[pos] = c;
        CellAdded(c);
        return c;
    }

    /// <summary>
    /// <c>CellSystem::RemoveCell</c> S 0058af60: the cell out of the map and the vector, its low-res grid entries cleared
    /// (<c>TerritoryMap::OnCellRemoved</c>), then <see cref="Shutdown"/>; the original deletes it. The validator removes only
    /// empty cells, and the player's deactivation (<c>CellSystem::Deactivate</c> S 0058b040, <see cref="Clear"/>) runs after its
    /// buildings and needs were shut down, so the shutdown mostly finds its lists empty.
    /// </summary>
    public void RemoveCell(AiCell c)
    {
        byPos.Remove(c.Pos);
        cells.Remove(c);
        CellRemoved(c);
        Shutdown(c);
    }

    /// <summary>
    /// <c>NAI::Cell::Shutdown</c> S 005959a0, in its order: the depots unassigned (<c>NAI_Cell_UnassignBuilding</c>
    /// S 00597930, <see cref="AiCell.RemoveBuilding"/>), each need's resource claim released when it has one
    /// (<c>NAI_UnlinkNeedResourceCell</c> S 00597ac0) and the need unlinked, the productions unlinked
    /// (<c>NAI_UnlinkProductionCell</c> S 00597a60), the default and military buildings unassigned, the no-depot trigger
    /// stopped, <c>CellFull::Shutdown</c> S 005a65e0 (the marks emptied), the demolition trigger stopped when armed, the last
    /// consumer building unassigned, the hunters' buildings from the last, the threat trigger stopped when armed, the barracks,
    /// the harbours unlinked (<c>NAI_UnlinkHarborCell</c> S 00597b90), the working-mode-9 buildings; the cell no longer
    /// initialised.
    /// <para>
    /// [original-bug] S 005959a0: the consumer list is unassigned once, not in a loop (no jump back after the call at
    /// S 00595b72), so only its last building leaves the cell; the others keep the removed cell as theirs (in the original a
    /// reference to freed memory). No caller reaches it with consumers left (see <see cref="RemoveCell"/>).
    /// </para>
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void Shutdown(AiCell c)
    {
        float now = Player.Now;
        while (c.Depots.Count > 0) c.RemoveBuilding(c.Depots[0], now);
        while (c.Needs.Count > 0)
        {
            var n = c.Needs[0];
            if (n.ResourcePos.X >= 0) Player.ReleaseResourceClaim(n);
            AiPlayer.UnlinkNeedCell(n, c);
        }
        while (c.Productions.Count > 0)
        {
            var p = c.Productions[0];
            p.Cell = null;
            c.RemoveProduction(p);
        }
        while (c.Default.Count > 0) c.RemoveBuilding(c.Default[0], now);
        while (c.Military.Count > 0) c.RemoveBuilding(c.Military[0], now);
        c.NoDepotTrigger.Stop();
        c.Full.Clear();
        if (c.DemolishTrigger.Active) c.DemolishTrigger.Stop();
        if (c.Consumers.Count > 0) c.RemoveBuilding(c.Consumers[^1], now);
        while (c.Kind7.Count > 0) c.RemoveBuilding(c.Kind7[^1], now);
        if (c.ThreatTrigger.Active) c.ThreatTrigger.Stop();
        while (c.Caserns.Count > 0) c.RemoveBuilding(c.Caserns[0], now);
        while (c.Harbors.Count > 0)
        {
            var h = c.Harbors[0];
            h.AiCell = null;
            c.RemoveHarbor(h);
        }
        while (c.Kind9.Count > 0) c.RemoveBuilding(c.Kind9[0], now);
        c.Initialized = false;
    }

    /// <summary>
    /// The full marks of every cell expired (<see cref="AiCell.ExpireFullMarks"/>) at the game time, a step of
    /// <c>CellSystem::Update(t)</c> S 0058aac0 (<see cref="AiTaskNames.CellFullMarks"/>); the update's other steps are
    /// <see cref="UpdateExpansion"/>, <see cref="Economy.CellDepotCreation.Update"/>, <see cref="UpdateValidator"/> and
    /// <see cref="Economy.CellClearing.Update"/>.
    /// </summary>
    public void ExpireFullMarks()
    {
        foreach (var c in cells) c.ExpireFullMarks(Player.Now, Player.Limits.FullMarkSeconds);
    }

    /// <summary>
    /// <c>CellValidator::Update</c> S 0059df90 (read 2026-10-16): the cursor advanced; no cell there and a corner owned
    /// (<see cref="AnyCornerOwned"/>): a connected perimeter position (<see cref="FindConnectedPos"/>) makes a new cell with that
    /// centre; an empty cell whose corners are no longer owned is removed (<see cref="AiTaskNames.CellValidator"/>).
    /// </summary>
    public void UpdateValidator()
    {
        Validator.Advance();
        var pos = Validator.Pos;
        var cell = At(pos);
        if (cell is null)
        {
            if (!AnyCornerOwned(pos)) return;
            var found = FindConnectedPos(pos);
            if (found.X == -1) return;
            var c = AddCell(pos);
            c.Centre = found;
            c.EnsureContinentId();
        }
        else if (cell.IsEmpty && !AnyCornerOwned(pos)) RemoveCell(cell);
    }

    /// <summary>
    /// <c>NAI_CellPosition_AnyCornerHasGridValue(pos, player)</c> S 00596000: one of the map cells <c>(x0, y0)</c>,
    /// <c>(x0 + 16, y0 + 16)</c>, <c>(x0, y0 + 16)</c>, <c>(x0 + 16, y0)</c> (in that order) is owned by the player
    /// (<c>x0 = 16x</c>, <c>y0 = 16y</c>). [deviation: crash] S 00596000: the original reads the first corner unchecked; outside
    /// the map it counts as not owned.
    /// </summary>
    public bool AnyCornerOwned(GridPos pos)
    {
        var map = Player.Map;
        int x0 = pos.X * 16, y0 = pos.Y * 16, x1 = x0 + 16, y1 = y0 + 16, me = Player.GamePlayer.Index;
        bool Owned(int x, int y) => map.InMap(new MapPos(x, y)) && map.TerritoryAt(new MapPos(x, y)) == me;
        return Owned(x0, y0) || Owned(x1, y1) || Owned(x0, y1) || Owned(x1, y0);
    }

    /// <summary>
    /// <c>CellValidator::FindConnectedPosNearCell</c> S 0059de60: over the neighbours and the position itself (x outer,
    /// y inner, −1..+1) that are interior to the cursor's range and hold a cell, the first perimeter position of the block in
    /// the region of that cell's centre (<see cref="FindPerimeterPos"/>); (−1, −1) when none.
    /// </summary>
    public MapPos FindConnectedPos(GridPos pos)
    {
        for (int nx = pos.X - 1; nx <= pos.X + 1; nx++)
            for (int ny = pos.Y - 1; ny <= pos.Y + 1; ny++)
            {
                var n = new GridPos(nx, ny);
                if (!Validator.IsInterior(n) || At(n) is not { } neighbour) continue;
                var found = FindPerimeterPos(pos, neighbour.Centre);
                if (found.X != -1) return found;
            }
        return MapPos.None;
    }

    /// <summary>
    /// <c>CellValidator::FindPerimeterPosInRegion</c> S 0059d950: the block <c>[16x, 16x + 16) x [16y, 16y + 16)</c> with both
    /// ends clamped to <c>[0, size − 1]</c> (so the clamped end row and column are never tested, as in the original); the top
    /// row, the bottom row (<c>y1 − 1</c>), the left column and the right column (<c>x1 − 1</c>), in that order; the first cell
    /// owned by the player on the continent of <c>reference</c>.
    /// </summary>
    public MapPos FindPerimeterPos(GridPos pos, MapPos reference)
    {
        var map = Player.Map;
        if (!map.InMap(reference)) return MapPos.None;
        int region = map.ContinentAt(reference), me = Player.GamePlayer.Index, w = map.Width, h = map.Height;
        int x0 = Math.Clamp(pos.X * 16, 0, w - 1), y0 = Math.Clamp(pos.Y * 16, 0, h - 1);
        int x1 = Math.Clamp(pos.X * 16 + 16, 0, w - 1), y1 = Math.Clamp(pos.Y * 16 + 16, 0, h - 1);
        bool Hit(int x, int y)
        {
            var c = new MapPos(x, y);
            return map.InMap(c) && map.TerritoryAt(c) == me && map.ContinentAt(c) == region;
        }
        for (int x = x0; x < x1; x++) if (Hit(x, y0)) return new MapPos(x, y0);
        for (int x = x0; x < x1; x++) if (Hit(x, y1 - 1)) return new MapPos(x, y1 - 1);
        for (int y = y0; y < y1; y++) if (Hit(x0, y)) return new MapPos(x0, y);
        for (int y = y0; y < y1; y++) if (Hit(x1 - 1, y)) return new MapPos(x1 - 1, y);
        return MapPos.None;
    }
}
