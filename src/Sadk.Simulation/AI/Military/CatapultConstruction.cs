using Core.Game.AI.Construction;
using Core.Game.AI.Expansion;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Military;

/// <summary>
/// <c>NAI::CatapultConstruction</c> (<c>MilitarySystem+0x154</c>; ai-player.md §3.14): where the computer player builds its
/// catapult building, and when that building works. An order owner of the construction system.
/// </summary>
public sealed class CatapultConstruction
{
    readonly AiPlayer player;

    internal CatapultConstruction(AiPlayer player) => this.player = player;

    /// <summary>
    /// +0x10: active.
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// The sweep's position on the low-res grid (the territory map's).
    /// </summary>
    public GridPos ScanPos { get; internal set; } = GridPos.None;

    /// <summary>
    /// The best score of the running sweep.
    /// </summary>
    public float BestScore { get; internal set; }

    /// <summary>
    /// The low-res cell of the best score, (−1, −1) for none.
    /// </summary>
    public GridPos BestPos { get; internal set; } = GridPos.None;

    /// <summary>
    /// The low-res cells scored per call.
    /// </summary>
    public uint CellsPerStep { get; internal set; }

    /// <summary>
    /// +0x34: the pending construction order.
    /// </summary>
    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x60: the tribe's catapult building (<c>AiTribe_FindCatapultBuilding</c> S 0059f770), −1 for none.
    /// </summary>
    public int BuildingType { get; internal set; } = -1;

    /// <summary>
    /// +0x64: the first good of the recipe of the catapult building's slot-0 product (the catapult's ammunition input).
    /// </summary>
    public int ProductGood { get; internal set; } = -1;

    /// <summary>
    /// The owner's id (<c>GetOwnerKind</c> S 00598de0, slot 3 of the order face 007ea384).
    /// </summary>

    public ConstructionOrder Request => Order;

    /// <summary>
    /// <c>NAI::CatapultConstruction::Activate</c> S 005991a0: the sweep at the grid's size (so the first step wraps at once), the
    /// best score <c>FLT_MAX</c>, the cells per call <c>max(1, w · h / (catapultConstructionTime / 5))</c>, no best cell, active,
    /// the building type resolved.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        var grid = player.TerritoryMap;
        ScanPos = new GridPos(grid.Width, grid.Height);
        BestScore = float.MaxValue;
        // [deviation: crash] S 005991a0: the original divides by the profile's time / 5 unguarded (a time below 5, or no
        // profile, faults there); 1 here
        int sweep = (player.Profile?.Catapult.ConstructionTime ?? 0) / 5;
        int perStep = sweep == 0 ? 1 : grid.Width * grid.Height / sweep;
        CellsPerStep = (uint)Math.Max(1, perStep);
        BestPos = GridPos.None;
        Active = true;
        Resolve();
    }

    /// <summary>
    /// <c>NAI::CatapultConstruction::Deactivate</c> S 00598c90: a pending order invalidated, not active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate()
    {
        if (Order.IsValid) Order.Invalidate();
        Active = false;
    }

    /// <summary>
    /// <c>NAI::CatapultConstruction::ResolveBuildingType</c> S 00599110: the first of the tribe's buildings with the catapult flag
    /// (<c>AiTribe_FindCatapultBuilding</c> S 0059f770) and the first good of its slot-0 product's recipe.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Resolve()
    {
        BuildingType = -1;
        if (player.Tribe is not { } tribe) return;
        foreach (var b in AiData.BuildingsOf(tribe))
            if (b.Military.Catapult)
            {
                BuildingType = AiData.IdOf(b);
                // [deviation: crash] S 00599110: an empty recipe faults in the original; no ammunition good here
                ProductGood = player.Data.Good(AiData.Product(b, 0).Good) is { Costs.Count: > 0 } product ? AiData.IdOf(product.Costs[0].Good) : -1;
                return;
            }
    }

    /// <summary>
    /// <c>NAI::CatapultConstruction::Update</c> S 00599220 (every 5 ticks): with the profile's catapults, a catapult building, the
    /// local switch, the ammunition input not short (<see cref="AiPlayer.IsGoodStockBelowMargin"/>, margin 0), a tool stock of at
    /// least 10 and no order pending, <see cref="CellsPerStep"/> low-res cells of the sweep are scored
    /// (<see cref="ScoreSite"/>), the best kept; when the sweep wraps, the best cell (if any) gets the order at its map position
    /// (cell · 8, radius 8, priority 20: the profile's <see cref="Sadk.Engine.Content.AiOrdersSection.CatapultRadius"/> and
    /// <see cref="Sadk.Engine.Content.AiOrdersSection.CatapultPriority"/>), and the best is reset to the profile's
    /// <c>constructCatapultRating</c>; the tool stock is the profile's <see cref="Sadk.Engine.Content.AiLimitsSection.ToolStock"/>.
    /// </summary>
    public void Update()
    {
        if (player.Profile is not { } profile || !profile.Catapult.Enabled || BuildingType == -1 || !player.CatapultsLocalEnabled) return;
        // pure tests, the cheap ones first
        if (player.Stock(player.ToolGood) < player.Limits.ToolStock || Order.IsValid || player.IsGoodStockBelowMargin(ProductGood, 0)) return;
        var grid = player.TerritoryMap;
        for (uint step = 0; step < CellsPerStep; step++)
        {
            int x = ScanPos.X + 1, y = ScanPos.Y;
            if (grid.Width <= x)
            {
                y++;
                x = 0;
                if (grid.Height <= y)
                {
                    y = 0;
                    if (BestPos.X >= 0) Order.SetRing(BuildingType, new MapPos(BestPos.X * 8, BestPos.Y * 8), player.Orders.CatapultRadius, player.Orders.CatapultPriority, player.Now);
                    BestPos = GridPos.None;
                    BestScore = profile.Catapult.ConstructRating;
                }
            }
            ScanPos = new GridPos(x, y);
            float score = ScoreSite(ScanPos);
            if (BestScore < score)
            {
                BestPos = ScanPos;
                BestScore = score;
            }
        }
    }

    /// <summary>
    /// <c>NAI::CatapultConstruction::ScoreSite</c> S 00598e60, every operation in single precision:
    /// <code><![CDATA[
    /// base = (own3x3(score) - own3x3(scoreCatapult)) - buildCatapultDecreaseFactor * own3x3(scoreCatapult)   -- ≤ 0: -1
    /// v = (enemyThreatFactor * enemy3x3(value 0) - friendThreatFactor * (allied3x3(value 0) - own3x3(value 2))) + base
    /// allocation:  v = (1 / max(near factor, 0.01)) * v
    /// score = (failedFactor * around(counter 1) + (failedFactor * around(counter 5) + v)) / (counters[2] + 1)²
    /// ]]></code>
    /// with the 3 × 3 sums of the player's own military map (<c>MilitaryMap::SumCellValue3x3</c> S 005860a0, its values 4 and 3),
    /// of the enemies and allies (S 00584ff0, S 00584e90) and of the territory counters (<c>TerritoryMap::SumCounterAround</c>
    /// S 005913f0), all weighted 0.5 but 1.0 at offset (+1, +1).
    /// </summary>
    public float ScoreSite(GridPos pos)
    {
        var profile = player.Profile!.Catapult;
        var military = player.Military;
        float score = military.SumOwnGridValue3x3(4, pos);
        float catapults = military.SumOwnGridValue3x3(3, pos);
        float baseValue = score - catapults - profile.BuildDecreaseFactor * catapults;
        if (!(0f < baseValue)) return -1f;
        float enemy = military.SumGridValue3x3(0, pos, enemies: true);
        float allied = military.SumGridValue3x3(0, pos, enemies: false);
        float friends = allied - military.SumOwnGridValue3x3(2, pos);
        float threat = profile.EnemyThreatFactor * enemy - profile.FriendThreatFactor * friends;
        float v = threat + baseValue;
        if (player.Profile.Allocation)
        {
            float near = player.GamePlayer.Military.NearFactor;
            float divisor = 0.01f > near ? 0.01f : near;
            v = 1f / divisor * v;
        }
        var grid = player.TerritoryMap;
        float failed = profile.AttackFailedFactor;
        float u = SumCounterAround(grid, TerritoryMapElement.AttacksNotStarted, pos) * failed + v;
        float w = SumCounterAround(grid, TerritoryMapElement.AttacksWithoutCapture, pos) * failed + u;
        uint n = grid.At(pos).Counters[TerritoryMapElement.FailedCatapultOrders] + 1;
        return w / (float)(n * n);
    }

    // TerritoryMap::SumCounterAround S 005913f0: the counter (u32) over the 3 x 3 low-res cells around the position inside the
    // grid (dx outer, dy inner), weight 0.5 but 1.0 at (+1, +1)
    public static float SumCounterAround(TerritoryMap grid, int counter, GridPos p)
    {
        float sum = 0f;
        for (int dx = -1; dx < 2; dx++)
            for (int dy = -1; dy < 2; dy++)
            {
                float weight = dx == 1 && dy == 1 ? 1.0f : 0.5f;
                var c = new GridPos(p.X + dx, p.Y + dy);
                if (grid.Contains(c)) sum = grid.At(c).Counters[counter] * weight + sum;
            }
        return sum;
    }

    /// <summary>
    /// <c>NAI::CatapultConstruction::UpdateProductionEnabled</c> S 005993c0 (every 141 ticks): the ammunition input short or not
    /// (<see cref="AiPlayer.IsGoodStockBelowMargin"/>, margin 0, once); over the village's catapult buildings in order, the
    /// player's finished ones: a working one stops when no enemy is in range (<see cref="IsEnemyInRange"/>) or the input is
    /// short; a stopped one works again when the input is not short and an enemy is in range (<c>Production::SetEnabled</c>
    /// S 00565ff0).
    /// </summary>
    public void UpdateProductionEnabled()
    {
        bool short_ = player.IsGoodStockBelowMargin(ProductGood, 0);
        var village = player.Village;
        foreach (var b in village.CatapultBuildings.ToList())
        {
            if (b.Owner != player.GamePlayer.Index || !b.Finished) continue;
            if (b.ProductionEnabled)
            {
                if (!IsEnemyInRange(b) || short_) village.SetProductionEnabled(b, false);
            }
            else if (!short_ && IsEnemyInRange(b)) village.SetProductionEnabled(b, true);
        }
    }

    /// <summary>
    /// <c>NAI::CatapultConstruction::IsEnemyInRange</c> S 005990a0: from the AI cell nearest to the building
    /// (<c>CellSystem::FindNearestCell</c> S 0058abe0), the smaller of the distances to the nearest enemy catapult building
    /// (<c>Cell::GetMinDistanceToEnemyUnit</c> S 005947a0) and to the nearest enemy military
    /// (<see cref="AiPlayer.MinDistanceToEnemyMilitary(AiCell)"/>) lies in <c>0 .. 2 · workingRadius</c>.
    /// </summary>
    public bool IsEnemyInRange(Building building)
    {
        // [deviation: crash] S 005990a0: a player without cells dereferences no cell in the original; none in range here
        if (NearestCell(building.Cell) is not { } cell) return false;
        int unit = MinDistanceToEnemyCatapult(cell.Centre);
        int military = player.MinDistanceToEnemyMilitary(cell);
        int d = military <= unit ? military : unit;
        return d >= 0 && d <= building.Definition.Production.WorkingRadius * 2;
    }

    // CellSystem::FindNearestCell S 0058abe0: the cell whose centre is nearest (strictly, from 1000000), the first on a tie
    public AiCell? NearestCell(MapPos pos)
    {
        AiCell? best = null;
        int bestDistance = 1000000;
        foreach (var c in player.Cells.All)
        {
            int d = HexGrid.Distance(c.Centre, pos);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = c;
            }
        }
        return best;
    }

    // GameQueryHelper::MinDistanceToEnemyUnit S 00533f60 with includeBusy: the hex distance (cap 1000) to the nearest building of
    // the village's catapult list (+0x58) whose owner is an enemy of the player
    public int MinDistanceToEnemyCatapult(MapPos pos)
    {
        int best = 1000;
        var players = player.System.Players;
        var me = players[player.GamePlayer.Index];
        foreach (var b in player.Village.CatapultBuildings)
            if (PlayerTable.IsSlot(b.Owner) && players[b.Owner].IsEnemyOf(me) && HexGrid.Distance(b.Cell, pos) is var d && d < best) best = d;
        return best;
    }

    /// <summary>
    /// Slot +4 (<c>ResetOrder</c> S 00598cb0): the order invalidated.
    /// </summary>
    public void OnPlaced(MapPos pos) => Order.Invalidate();

    /// <summary>
    /// <c>NAI::CatapultConstruction::OnOrderFinished</c> S 00599020: an order that found no place raises the failed catapult
    /// orders (<c>counters[2]</c>) of the territory element at the order's map position; the order invalidated.
    /// </summary>
    public void OnOrderFinished(bool couldNotAfford)
    {
        if (!couldNotAfford) player.TerritoryMap.At(GridPos.LowResOf(Order.Pos)).Counters[TerritoryMapElement.FailedCatapultOrders]++;
        Order.Invalidate();
    }
}
