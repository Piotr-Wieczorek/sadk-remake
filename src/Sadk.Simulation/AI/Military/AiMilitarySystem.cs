using Core.Game.AI.Expansion;
using Core.Game.AI.Military;
using Core.Game.AI.Needs;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Military;

/// <summary>
/// The computer player's <c>NAI::MilitarySystem</c> (ai-player.md §3.12, §3.13, §4 row 6, §7), owned by <see cref="AiPlayer"/>
/// like its construction, cell and destruction systems: its active byte, MilitaryBuildingCreation, the attack system (target
/// choice and execution with the strength estimate and the two fraction scores) and its limiter, the attack watches with the
/// retreat and the self-destruction rolls, the fight history, and the threat sums over the military maps. Every random draw is
/// the logic generator's (World.Random, <c>LogicRandom_Next</c> S 005389b0), in the original's order and count. The float
/// arithmetic is float32 in the original's order (the x87 runs at 24-bit precision).
/// </summary>
/// <remarks>
/// <code><![CDATA[
/// Completeness of the military half here (the rest of MilitarySystem::Update S 00585380 is listed at Update):
///   MilitaryLimiter::Update S 00597c80                       complete
///   AttackSystem::Update S 00599a90                          complete
///   AttackTargetSelection::ChooseNewTarget S 005a8750        complete
///   MilitaryMap::HasNeighborOwnHarborCandidate S 00586160    complete
///   AttackTargetSelection::ReportTargetResult S 005a8550     complete
///   AttackTargetSelection::ReleaseTarget S 005a8510          complete
///   AttackExecution::Update S 005a0dd0                       complete
///   AttackExecution::ReleaseSlot S 005a07f0                  complete
///   AttackExecution::ShouldAttackWeakestCandidate S 005a0910 complete
///   AiAttack_ScoreAttackersVsFightHistory S 0059e930         complete
///   AiAttack_ScoreDefendersVsFightHistory S 0059e810         complete
///   AiAttack_EstimateStrengthRatio S 0059f290                complete (StrengthCounter::CountBuilding S 0059ec60)
///   AiMilitary_ComputeSoldierStrength S 0059e6c0             complete
///   GameStats_ComputePlayerMilitaryStrength S 00533960       complete
///   MilitarySystem::AddAttackWatch S 00585cd0                complete (AiAttackWatch_InitFromAttack S 0059b3f0)
///   AiAttackWatch_ScoreDefenceVsFightHistory S 0059ea50      complete
///   AiMilitary_RollChanceMinusMarkedCells S 0059eb70         complete
///   AiLowResGrid_CompareNeighbourhood S 0059ee80             complete
///   MilitarySystem::RemoveAttackWatch S 00585810             complete
///   AiAttackWatch_Evaluate S 0059b2f0                        complete
///   AiFight_ComputeStrengthRatioForPlayer S 0059f100         complete
///   MilitarySystem::RecordFightStart S 005855e0              complete (AiFightHistory::AddOrUpdate S 0059be60)
///   AiFightHistory::FindNearest S 0059b800                   complete
/// ]]></code>
/// </remarks>
public sealed partial class AiMilitarySystem
{
    internal AiMilitarySystem(AiPlayer player)
    {
        Player = player;
        MilitaryCreation = new MilitaryBuildingCreation(player);
        Upgrade = new MilitaryUpgrade(player);
        Allocation = new MilitaryAllocation(player);
        Weapons = new WeaponProduction(player);
        Coins = new CoinProduction(player);
        Soldiers = new SoldierCreation(player);
        Catapults = new CatapultConstruction(player);
        Casern = new CasernPlacement(player);
    }

    /// <summary>
    /// The computer player the system belongs to.
    /// </summary>
    public AiPlayer Player { get; }

    /// <summary>
    /// The indices of the profile's battle factors (<c>ai_setFactor(battleMode, valueOf, f)</c>, index <c>valueOf + 2 ·
    /// battleMode</c>, read by S 00555d10; ai-player.md §6.1): the attack's own (0), the defence's own (2) and the defence's enemy
    /// (3); the attack's enemy (1) is read by no rule.
    /// </summary>
    public const int AttackOwnFactor = 0, DefenseOwnFactor = 2, DefenseEnemyFactor = 3;

    /// <summary>
    /// The enemy distance above which an unexplored candidate building of the attack execution is passed over
    /// (<c>CMP [EDX+0x5c],0xc; JG</c> at S 005a1096).
    /// </summary>
    public const int UnexploredCandidateDistance = 12;

    /// <summary>
    /// <c>MilitarySystem+0x0c</c>.
    /// </summary>
    public MilitaryBuildingCreation MilitaryCreation { get; }

    /// <summary>
    /// <c>MilitarySystem+0x08</c>: its active byte (<c>MilitarySystem::Activate</c> S 00584d00 sets it after its modules).
    /// </summary>
    public bool Active { get; private set; }

    /// <summary>
    /// <c>AttackExecution+0x40</c>, source 4 of the expansion (§3.8): the request the attack execution posts when an enemy building
    /// is too strong (<see cref="UpdateAttackExecution"/>); the expansion system reads and clears it
    /// (<c>AttackExecution::ClearExpansionTarget</c> S 005a0610).
    /// </summary>
    public ExpansionTarget AttackExpansionTarget { get; } = new();

    /// <summary>
    /// <c>MilitarySystem::SumOwnGridValue3x3(k, p)</c> S 00584d80: the player's own military map, <c>value[k]</c> over the 3 x 3
    /// cells around <c>p</c> inside the grid (dx outer, dy inner), weight 0.5, except 1.0 at offset (+1, +1)
    /// ([original-bug] S 00584d80: the original's quirk, §3.11, which the remake keeps: a fix candidate).
    /// </summary>
    public float SumOwnGridValue3x3(int k, GridPos p)
    {
        float sum = 0f;
        var map = Player.System.MilitaryMaps[Player.GamePlayer.Index];
        for (int dx = -1; dx < 2; dx++)
            for (int dy = -1; dy < 2; dy++)
            {
                float weight = dx == 1 && dy == 1 ? 1.0f : 0.5f;
                var c = new GridPos(p.X + dx, p.Y + dy);
                if (map.Contains(c)) sum = map.At(c).Value(k) * weight + sum;
            }
        return sum;
    }

    /// <summary>
    /// <c>SumAlliedGridValue3x3</c> S 00584e90 (<c>enemies</c> false: every active game player that is not an enemy, the AI
    /// itself included) and <c>SumEnemyGridValue3x3</c> S 00584ff0 (<c>enemies</c> true): per 3 x 3 cell (dx outer, dy inner,
    /// weights as <see cref="SumOwnGridValue3x3"/>), per slot 0..7, <c>value[k]</c> of the slot's military map.
    /// </summary>
    public float SumGridValue3x3(int k, GridPos p, bool enemies)
    {
        SlotMasks(out int active, out int enemy);
        SumGridValues3x3(k, p, active, enemy, out float enemySum, out float alliedSum);
        return enemies ? enemySum : alliedSum;
    }

    /// <summary>
    /// <c>MilitarySystem::GetEnemyMinusAlliedGridValue(k, p)</c> S 00585240: the enemy sum minus the allied sum.
    /// </summary>
    public float EnemyMinusAllied(int k, GridPos p)
    {
        SlotMasks(out int active, out int enemy);
        return EnemyMinusAllied(k, p, active, enemy);
    }

    /// <summary>
    /// <see cref="EnemyMinusAllied(int, GridPos)"/> with the slots' masks of <see cref="SlotMasks"/> taken once by a caller that
    /// asks many cells.
    /// </summary>
    public float EnemyMinusAllied(int k, GridPos p, int active, int enemy)
    {
        SumGridValues3x3(k, p, active, enemy, out float enemySum, out float alliedSum);
        return enemySum - alliedSum;
    }

    /// <summary>
    /// Per slot 0..7 (and within the military maps): bit <c>i</c> of <paramref name="active"/> when the game player is
    /// active, of <paramref name="enemy"/> when it is an enemy of the AI (<see cref="AiPlayer.IsEnemy"/>). Both are pure, so a
    /// caller may take them once for its whole question.
    /// </summary>
    public void SlotMasks(out int active, out int enemy)
    {
        var players = Player.System.Players;
        int slots = Math.Min(PlayerTable.SlotCount, Player.System.MilitaryMaps.Count);
        active = enemy = 0;
        for (int i = 0; i < slots; i++)
        {
            if (players[i].Active) active |= 1 << i;
            if (Player.IsEnemy(i)) enemy |= 1 << i;
        }
    }

    // SumEnemyGridValue3x3 and SumAlliedGridValue3x3 in one pass: each sum gets its terms in the original's order (dx outer,
    // dy inner, slot 0..7), so both are the floats the two walks give
    void SumGridValues3x3(int k, GridPos p, int active, int enemy, out float enemySum, out float alliedSum)
    {
        var maps = Player.System.MilitaryMaps;
        int slots = Math.Min(PlayerTable.SlotCount, maps.Count);
        enemySum = 0f;
        alliedSum = 0f;
        for (int dx = -1; dx < 2; dx++)
            for (int dy = -1; dy < 2; dy++)
            {
                float weight = dx == 1 && dy == 1 ? 1.0f : 0.5f;
                var c = new GridPos(p.X + dx, p.Y + dy);
                for (int i = 0; i < slots; i++)
                {
                    if ((active & (1 << i)) == 0 || !maps[i].Contains(c)) continue;
                    float term = maps[i].At(c).Value(k) * weight;
                    if ((enemy & (1 << i)) != 0) enemySum = term + enemySum;
                    else alliedSum = term + alliedSum;
                }
            }
    }

    /// <summary>
    /// <c>MilitarySystem+0x84</c>.
    /// </summary>
    public AttackSystem Attack { get; } = new();

    /// <summary>
    /// <c>MilitarySystem+0x1e4</c>: the upgrades of the territory buildings and their soldier kinds.
    /// </summary>
    public MilitaryUpgrade Upgrade { get; }

    /// <summary>
    /// <c>MilitarySystem</c>'s <c>MilitarySettings</c>: the garrison allocation over the distance zones.
    /// </summary>
    public MilitaryAllocation Allocation { get; }

    /// <summary>
    /// <c>MilitarySystem</c>'s <c>WeaponProduction</c>: the smithies.
    /// </summary>
    public WeaponProduction Weapons { get; }

    /// <summary>
    /// <c>MilitarySystem</c>'s <c>CoinProduction</c>: the mints.
    /// </summary>
    public CoinProduction Coins { get; }

    /// <summary>
    /// <c>MilitarySystem</c>'s <c>SoldierCreation</c>: which casern trains.
    /// </summary>
    public SoldierCreation Soldiers { get; }

    /// <summary>
    /// <c>MilitarySystem+0x154</c>: the catapult building's site and its production.
    /// </summary>
    public CatapultConstruction Catapults { get; }

    /// <summary>
    /// <c>MilitarySystem+0x204</c>: where a casern is built.
    /// </summary>
    public CasernPlacement Casern { get; }

    /// <summary>
    /// <c>MilitarySystem+0x28c</c>.
    /// </summary>
    public MilitaryLimiter Limiter { get; } = new();

    /// <summary>
    /// <c>MilitarySystem+0x26c</c>: the attack watches by the fight's Unique.
    /// </summary>
    public SortedList<EntityId, AttackWatch> AttackWatches { get; } = new();

    /// <summary>
    /// <c>MilitarySystem+0x278</c> <c>AiFightHistory</c>: the records in adding order, unbounded.
    /// </summary>
    public List<AiFightRecord> FightHistory { get; } = new();

    MilitarySystem? MilitarySys => Player.World.TryGetSystem<MilitarySystem>(out var m) ? m : null;

    IAiAttackRule? attackRule;
    IAiStrengthRule? strengthRule;

    /// <summary>
    /// The world's <c>ai.attack</c> rule (<see cref="IAiAttackRule"/>).
    /// </summary>
    [Sadk.Engine.ModApi]
    public IAiAttackRule AttackRule => attackRule ??= Player.World.Rules.TryGet<IAiAttackRule>(out var r) ? r : OriginalAiAttack.Instance;

    /// <summary>
    /// The world's <c>ai.strength</c> rule (<see cref="IAiStrengthRule"/>).
    /// </summary>
    [Sadk.Engine.ModApi]
    public IAiStrengthRule StrengthRule => strengthRule ??= Player.World.Rules.TryGet<IAiStrengthRule>(out var r) ? r : OriginalAiStrength.Instance;

    SimRandom Rng => Player.World.Random;

    /// <summary>
    /// <c>MilitarySystem::Activate</c> S 00584d00 (from <c>Player::Activate</c> S 00582870): MilitaryBuildingCreation (S 00599f80:
    /// the ranking built), MilitarySettings, the AttackSystem and the limiter (<see cref="ActivateAttacks"/>), SoldierCreation,
    /// CatapultConstruction (S 005991a0), WeaponProduction and CoinProduction (S 00598880), MilitaryUpgrade (S 005981b0), the
    /// Casern (S 00597cf0), then its byte.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        MilitaryCreation.Activate();
        Allocation.Activate();
        ActivateAttacks();
        Soldiers.Activate();
        Catapults.Activate();
        Weapons.Activate();
        Coins.Activate();
        Upgrade.Activate();
        Casern.Activate();
        Active = true;
    }

    /// <summary>
    /// <c>MilitarySystem::Deactivate</c> S 00585970 (from <c>Player::Deactivate</c> S 005839a0): MilitaryBuildingCreation, the attack
    /// modules (<see cref="DeactivateAttacks"/>), MilitaryUpgrade (S 005981d0), then its byte.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate()
    {
        MilitaryCreation.Deactivate();
        Allocation.Deactivate();
        DeactivateAttacks();
        Soldiers.Deactivate();
        Catapults.Deactivate();
        Weapons.Deactivate();
        Coins.Deactivate();
        Upgrade.Deactivate();
        Casern.Deactivate();
        Active = false;
    }

    /// <summary>
    /// The attack modules' part of <c>MilitarySystem::Activate</c> S 00584d00: <c>AttackSystem::Activate</c> S 00599a40 and the
    /// limiter (<c>StreetOptimizer::Activate</c> S 005a43e0 by identical code folding: next tick 0, active).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ActivateAttacks()
    {
        Attack.Activate();
        Limiter.NextTick = 0;
        Limiter.Active = true;
    }

    /// <summary>
    /// The attack modules' part of <c>MilitarySystem::Deactivate</c> S 00585970: <c>AttackSystem::Deactivate</c> S 00599a70 (the
    /// selection's set positions reset, <c>AttackExecution::Reset</c> S 005a0770: an open expansion request's kind cleared, every
    /// target position (−1, −1), inactive), every attack watch removed, the limiter inactive.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void DeactivateAttacks()
    {
        Attack.Selection.Reset();
        if (AttackExpansionTarget.Kind != 0) AttackExpansionTarget.Kind = 0;
        for (int i = 0; i < 3; i++)
        {
            Attack.Execution.Primary[i] = MapPos.None;
            Attack.Execution.Secondary[i] = MapPos.None;
        }
        Attack.Execution.Active = false;
        Attack.Active = false;
        AttackWatches.Clear();
        Limiter.Active = false;
    }

    // ── limiter and attack system ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>MilitaryLimiter::Update(tick)</c> S 00597c80 [known: disassembly]: with a limiter delay in the profile and
    /// <c>nextTick &lt; t</c> (unsigned): the budget = <c>attackCount + rand % attackCountRandom</c> (the draw only when that range
    /// is above 0, signed), then <c>nextTick += delay + rand % delayRandom</c> (the draw only when that range is not 0, unsigned).
    /// The last step of <c>MilitarySystem::Update</c> S 00585380 (<see cref="AiTaskNames.MilitaryLimiter"/>; row 6 of
    /// <c>Player::Update</c> runs the military as the steps of <see cref="AiTaskNames.StepsOf"/>).
    /// </summary>
    public void UpdateLimiter(uint t)
    {
        if (Player.Profile is not { } p || p.AttackLimiter.Delay == 0 || !(Limiter.NextTick < t)) return;
        int count = p.AttackLimiter.AttackCount;
        if (p.AttackLimiter.AttackCountRandom > 0) count += (int)(Rng.Next() % (uint)p.AttackLimiter.AttackCountRandom);
        Attack.Budget = count;
        int delay = p.AttackLimiter.Delay;
        uint range = unchecked((uint)p.AttackLimiter.DelayRandom);
        if (range != 0) delay = unchecked(delay + (int)(Rng.Next() % range));
        Limiter.NextTick = unchecked(Limiter.NextTick + (uint)delay);
    }

    /// <summary>
    /// <c>AttackSystem::Update</c> S 00599a90: nothing without <see cref="AiPlayer.AttackAllowed"/> (+0x9c); a budget of 0 or more
    /// returns at 0 and is lowered by one otherwise (−1 is unlimited); then the target choice and the execution
    /// (<see cref="AiTaskNames.MilitaryAttack"/>).
    /// </summary>
    public void UpdateAttackSystem()
    {
        if (!Player.AttackAllowed) return;
        if (Attack.Budget > -1)
        {
            if (Attack.Budget < 1) return;
            Attack.Budget--;
        }
        ChooseNewAttackTarget();
        UpdateAttackExecution();
    }

    // ── target choice ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>AttackTargetSelection::ChooseNewTarget</c> S 005a8750 [known: disassembly S 005a8750..005a8ac7]: the last free slot (x &lt;
    /// 0) of the three; over the low-res grid (x outer, y inner), skipping the cells a slot already holds, and per player 0..7
    /// that is active and an enemy (<see cref="AiPlayer.IsEnemy"/>): its military map's score at the cell is not 0, and the own military
    /// map has a threat in one of the 8 neighbours or the enemy's map a reachable harbour there
    /// (<see cref="HasNeighborOwnHarborCandidate"/>); the value
    /// <c>((mapWidth − hexDist(cell·8, ownStartLowRes·8)) · 20 + (threatUnfinished + score + ownScore − enemyMinusAllied(0)))
    /// / (counters[3] + counters[1]) · 0.2 + 1)</c> (float32 in that order) replaces the best (start −100, S 007ea954) when
    /// strictly greater. The best becomes the slot's target with the radius 12 and the game time. The players, the value and the
    /// radius are <c>ai.attackTargeting</c>'s (<see cref="IAiAttackTargeting"/>) while a mod registers one.
    /// </summary>
    public void ChooseNewAttackTarget()
    {
        var sel = Attack.Selection;
        AttackTarget? free = null;
        for (int i = 0; i < 3; i++)
            if (sel.Targets[i].Pos.X < 0) free = sel.Targets[i];
        if (free is null) return;
        var piece = Player.System.AttackTargetingPiece;
        var maps = Player.System.MilitaryMaps;
        var own = maps[Player.GamePlayer.Index];
        var terr = Player.TerritoryMap;
        float best = -100f;
        int bestPlayer = -1;
        var bestPos = GridPos.None;
        // pure per slot: the activity and enmity once for the scan, the threat sum once per cell
        int targets = 0;
        for (int p = 0; p < PlayerTable.SlotCount; p++)
            if (piece is null ? Player.System.Players[p].Active && Player.IsEnemy(p) : piece.IsTargetPlayer(Player, p)) targets |= 1 << p;
        SlotMasks(out int sumActive, out int sumEnemy);
        var ownLow = GridPos.LowResOf(Player.Start);
        var ownFull = new MapPos(ownLow.X * 8, ownLow.Y * 8);
        for (int x = 0; x < terr.Width; x++)
            for (int y = 0; y < terr.Height; y++)
            {
                var c = new GridPos(x, y);
                if (sel.IsTargetCell(c)) continue;
                bool ownThreat = piece is null && own.HasNeighborWithNonzeroThreat(c);
                float threat = 0f;
                bool threatKnown = false;
                for (int p = 0; p < PlayerTable.SlotCount; p++)
                {
                    if ((targets & (1 << p)) == 0) continue;
                    float value = piece is null ? AreaValue(c, p, own, ownFull, ownThreat, ref threat, ref threatKnown, sumActive, sumEnemy)
                        : piece.AreaValue(Player, c, p);
                    if (best < value)
                    {
                        bestPos = c;
                        bestPlayer = p;
                        best = value;
                    }
                }
            }
        if (bestPos.X >= 0)
            free.Set(bestPos, piece is null ? AiAttackTargeting.OriginalRadius : piece.Radius(Player, bestPos, bestPlayer), bestPlayer, Player.Now);
    }

    /// <summary>
    /// The value of the low-resolution area <paramref name="c"/> of the enemy <paramref name="p"/> in S 005a8750 (the original's
    /// <see cref="IAiAttackTargeting.AreaValue"/>): <see cref="float.NegativeInfinity"/> when the enemy's military map scores 0
    /// there, or when neither the own map has a threat in one of the 8 neighbours nor the enemy's map a reachable harbour there
    /// (<see cref="HasNeighborOwnHarborCandidate"/>); else the value of <see cref="ChooseNewAttackTarget"/>'s formula.
    /// </summary>
    public float AreaValueOf(GridPos c, int p)
    {
        var own = Player.System.MilitaryMaps[Player.GamePlayer.Index];
        SlotMasks(out int sumActive, out int sumEnemy);
        float threat = 0f;
        bool threatKnown = false;
        var ownLow = GridPos.LowResOf(Player.Start);
        return AreaValue(c, p, own, new MapPos(ownLow.X * 8, ownLow.Y * 8), own.HasNeighborWithNonzeroThreat(c), ref threat, ref threatKnown,
            sumActive, sumEnemy);
    }

    /// <summary>
    /// The value of S 005a8750 for one cell and enemy, the threat sum asked once per cell (it is the same for every enemy).
    /// [decision: closed — the hot inner step of ChooseNewAttackTarget's grid walk; a mod asks AreaValueOf or registers ai.attackTargeting]
    /// </summary>
    float AreaValue(GridPos c, int p, MilitaryMap own, MapPos ownFull, bool ownThreat, ref float threat, ref bool threatKnown, int sumActive,
        int sumEnemy)
    {
        var map = Player.System.MilitaryMaps[p];
        var e = map.At(c);
        float fScore = e.Score;
        if (fScore == 0f) return float.NegativeInfinity;
        if (!ownThreat && !HasNeighborOwnHarborCandidate(map, c)) return float.NegativeInfinity;
        float a = e.ThreatUnfinished + fScore;
        float b = a + own.At(c).Score;
        if (!threatKnown)
        {
            threat = EnemyMinusAllied(0, c, sumActive, sumEnemy);
            threatKnown = true;
        }
        float d = b - threat;
        int dist = HexGrid.Distance(new MapPos(c.X * 8, c.Y * 8), ownFull);
        float v = (Player.Map.Width - dist) * 20 + d;
        var te = Player.TerritoryMap.At(c);
        uint n = unchecked(te.Counters[TerritoryMapElement.AttackMisses] + te.Counters[TerritoryMapElement.AttacksWithoutCapture]);
        return v / ((float)n * 0.2f + 1f);
    }

    /// <summary>
    /// <c>MilitaryMap::HasNeighborOwnHarborCandidate(cell, ai)</c> S 00586160: one of the 8 neighbours (<see cref="MilitaryMap.Neighbor"/>,
    /// directions 0..7) inside the grid lists a harbour cell, in list order, that is not one of the AI's forbidden harbour positions
    /// (<c>Player::IsHarborPositionForbidden</c>), whose navy harbour (<c>HarborList::FindAtPos</c> S 005b5d20, the first at the
    /// cell) belongs to the map's player and whose <c>Harbor::EvaluateRouteToPlayer(h, ai, ai, 0)</c> S 005b48c0 is 0.
    /// [deviation: crash] S 00586160: the original dereferences the harbour without a null test; a cell without one is skipped
    /// here.
    /// </summary>
    public bool HasNeighborOwnHarborCandidate(MilitaryMap map, GridPos c)
    {
        if (!Player.World.TryGetSystem<NavySystem>(out var navy)) return false;
        for (int dir = 0; dir < 8; dir++)
        {
            var nb = MilitaryMap.Neighbor(c, dir);
            if (!map.Contains(nb)) continue;
            foreach (var cell in map.At(nb).Harbors)
            {
                if (Player.ForbiddenHarborPositions.Contains(cell)) continue;
                if (navy.HarbourAt(cell) is not { } h || h.Owner != map.Slot) continue;
                if (navy.EvaluateRouteToPlayer(h, Player.GamePlayer.Index, false) == 0) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// <c>AttackTargetSelection::ReportTargetResult(slot, result)</c> S 005a8550: on the territory element of the slot's area result
    /// 0 raises <c>counters[3]</c>, 1 <c>counters[5]</c> and <c>counters[3]</c>, 2 <c>counters[1]</c>; then the slot's position is
    /// reset.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void ReportTargetResult(int slot, int result)
    {
        var t = Attack.Selection.Targets[slot];
        var e = Player.TerritoryMap.At(t.Pos);
        switch (result)
        {
            case 0:
                e.Counters[TerritoryMapElement.AttackMisses]++;
                break;
            case 1:
                e.Counters[TerritoryMapElement.AttacksNotStarted]++;
                e.Counters[TerritoryMapElement.AttackMisses]++;
                break;
            case 2:
                e.Counters[TerritoryMapElement.AttacksWithoutCapture]++;
                break;
        }
        t.ResetPos();
    }

    /// <summary>
    /// <c>AttackExecution::ReleaseSlot(slot)</c> S 005a07f0 with <c>AttackTargetSelection::ReleaseTarget</c> S 005a8510: on the
    /// area's territory element <c>counters[6]</c>, then <c>counters[3]</c>, <c>[1]</c> and <c>[5]</c> halved; the slot's position
    /// reset; its primary and secondary targets cleared.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void ReleaseAttackSlot(int slot)
    {
        var t = Attack.Selection.Targets[slot];
        var e = Player.TerritoryMap.At(t.Pos);
        e.Counters[TerritoryMapElement.StandingSecondaryTargets] >>= 1;
        e.Counters[TerritoryMapElement.AttackMisses] >>= 1;
        e.Counters[TerritoryMapElement.AttacksWithoutCapture] >>= 1;
        e.Counters[TerritoryMapElement.AttacksNotStarted] >>= 1;
        t.ResetPos();
        Attack.Execution.Primary[slot] = MapPos.None;
        Attack.Execution.Secondary[slot] = MapPos.None;
    }

    // ── execution ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>AttackExecution::Update</c> S 005a0dd0 [known: disassembly S 005a0dd0..005a163a], per slot with a target area:
    /// <list type="number">
    /// <item><description>a secondary target: its building (<c>FindBuildingAtOrNearest(pos, 0)</c>) bound to a fight whose start
    /// countdown (+0x24) still runs skips the slot; bound to a started fight keeps it; otherwise, the building standing, its
    /// <c>counters[6]</c> goes up unless it lies near a primary target (<see cref="AttackExecution.IsNearAnySlotCell"/>), and the
    /// secondary target is cleared;</description></item>
    /// <item><description>a primary target: gone or ours releases the slot (<see cref="ReleaseAttackSlot"/>); without a fight any
    /// more result 2 and both targets cleared; with one nothing;</description></item>
    /// <item><description>else the candidates: the target player's buildings of the village's territory list that
    /// <c>HasNoAttackTarget</c> (S 0055ffe0: target state 0), within the area's radius of the area's map position, on a cell the
    /// AI has explored or with <c>Military+0x5c</c> at most 12, keyed by <see cref="GameQuery.SumOwnBuildingWeightAround"/> in
    /// descending order (an equal key keeps the first). None: result 0. Per candidate the attackers score and the defenders score
    /// (one draw each) and <see cref="EstimateStrengthRatio"/>; a ratio below 0 is skipped; the best ratio kept; below 0.25 (or 0.5
    /// in the Safe mode) a fallback; else the mode's factor <c>k</c> (one draw: Safe <c>1.25 − (r % 100 − 35) / 100</c>, Normal
    /// <c>1 − (r % 60 − 30) / 100</c>, Aggressive <c>0.75 − (r % 50 − 25) / 100</c>; another mode 1.0 without a draw) and the
    /// attack when <c>sqrt(enemyStrength / max(ownStrength, 1)) · k + counters[1] · 0.1 &lt;= ratio</c>: with the attack available
    /// (<c>Military_IsAttackAvailable(b, ai, 1)</c> S 00575b50) the primary target set and <c>StartAttack(ai, b, attackersScore)</c>;
    /// either way the whole update ends there. Failing the test: a fallback. After the candidates, with a fallback: the fallback
    /// position as the expansion request (kind 1) when none is open, then <see cref="ShouldAttackWeakestCandidate"/>: true attacks
    /// the last candidate with <c>Military_GetMinAttackerFraction</c> when available (the secondary target set) and ends the
    /// update; false reports result 1. Without a fallback (every ratio below 0) nothing.</description></item>
    /// </list>
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void UpdateAttackExecution()
    {
        if (MilitarySys is not { } military || Player.Profile is not { } profile) return;
        var exec = Attack.Execution;
        var village = Player.Village;
        for (int slot = 0; slot < 3; slot++)
        {
            var t = Attack.Selection.Targets[slot];
            if (t.Pos.X < 0) continue;
            if (exec.Secondary[slot].X != -1)
            {
                bool keep = false;
                if (village.BuildingAt(exec.Secondary[slot]) is { } sb)
                {
                    if (sb.Fight.IsValid)
                    {
                        // Military_IsField24Zero S 00570700 on the fight: its start countdown (+0x24)
                        if (military.FightController.FightById(sb.Fight) is { } sf && sf.StartCountdown != 0) continue;
                        keep = true;
                    }
                    else if (!exec.IsNearAnySlotCell(exec.Secondary[slot], false, Player.Limits.AttackNearDistance))
                        Player.TerritoryMap.At(t.Pos).Counters[TerritoryMapElement.StandingSecondaryTargets]++;
                }
                if (!keep) exec.Secondary[slot] = MapPos.None;
            }
            if (exec.Primary[slot].X != -1)
            {
                var pb = village.BuildingAt(exec.Primary[slot]);
                if (pb is null || pb.Owner == Player.GamePlayer.Index) ReleaseAttackSlot(slot);
                else if (!pb.Fight.IsValid)
                {
                    ReportTargetResult(slot, 2);
                    exec.Primary[slot] = MapPos.None;
                    exec.Secondary[slot] = MapPos.None;
                }
                continue;
            }
            if (RunAttackCandidates(military, profile, slot, t)) return;
        }
    }

    // the candidate part of S 005a0dd0 for one slot; true when the whole update ends
    /// <summary>[decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]</summary>
    bool RunAttackCandidates(MilitarySystem military, AiProfileDef profile, int slot, AttackTarget t)
    {
        var exec = Attack.Execution;
        var area = new MapPos(t.Pos.X * 8, t.Pos.Y * 8);
        var query = Player.Map.Query;
        var targeting = Player.System.AttackTargetingPiece;
        var candidates = new SortedDictionary<float, Building>(DescendingFloat.Instance);
        foreach (var b in Player.Village.TerritoryBuildings.ToArray())
        {
            if (b.Owner != t.Player || military.AttackDispatch.AttackTargetState(b) != AttackDispatch.AttackTargetStates.Attackable) continue;
            if (HexGrid.Distance(b.Cell, area) > t.Radius) continue;
            if (!Player.Map.IsExplored(b.Cell, Player.GamePlayer.Index) && b.Military.EnemyDistanceA > UnexploredCandidateDistance) continue;
            float key = targeting is null ? query.SumOwnBuildingWeightAround(b) : targeting.CandidateKey(Player, b, t);
            candidates.TryAdd(key, b);
        }
        if (candidates.Count == 0)
        {
            ReportTargetResult(slot, 0);
            return false;
        }
        float maxRatio = 0f;
        var fallback = MapPos.None;
        bool anyFallback = false;
        float ownStrength = 0f, enemyStrength = 0f;
        bool strengthsKnown = false;
        foreach (var b in candidates.Values)
        {
            float attackers = ScoreAttackers(b.Owner, b);
            float defenders = ScoreDefenders(b.Owner, b);
            float ratio = EstimateStrengthRatio(b, Player.GamePlayer.Index, attackers, defenders);
            if (ratio < 0f) continue;
            if (maxRatio < ratio) maxRatio = ratio;
            var decision = new AiAttackQuery(Player.GamePlayer.Index, b.Id, b, profile, ratio);
            if (AttackRule.TooWeak(decision))
            {
                fallback = b.Cell;
                anyFallback = true;
                continue;
            }
            float k = ModeFactor(profile.MilitaryMode);
            // pure and the same for every candidate (all are the target player's; nothing changes until an attack starts)
            if (!strengthsKnown)
            {
                ownStrength = MilitaryStrength(Player.GamePlayer.Index);
                enemyStrength = MilitaryStrength(t.Player);
                strengthsKnown = true;
            }
            uint failed = Player.TerritoryMap.At(t.Pos).Counters[TerritoryMapElement.AttacksWithoutCapture];
            if (AttackRule.Attacks(decision, new AiAttackWeights(k, ownStrength, enemyStrength, failed)))
            {
                if (military.AttackDispatch.Availability(Player.GamePlayer.Index, b, true) == 0)
                {
                    exec.Primary[slot] = b.Cell;
                    military.AttackDispatch.StartAttack(Player.GamePlayer.Index, b, attackers);
                }
                return true;
            }
            fallback = b.Cell;
            anyFallback = true;
        }
        if (!anyFallback) return false;
        if (AttackExpansionTarget.Kind == 0 && fallback.X != -1) AttackExpansionTarget.Set(1, fallback, Player.Now);
        if (ShouldAttackWeakestCandidate(military, profile, t, candidates, maxRatio))
        {
            var last = candidates.Values.Last();
            if (military.AttackDispatch.Availability(Player.GamePlayer.Index, last, true) == 0)
            {
                float fraction = military.AttackDispatch.MinAttackerFraction(Player.GamePlayer.Index, last, true);
                military.AttackDispatch.StartAttack(Player.GamePlayer.Index, last, fraction);
                exec.Secondary[slot] = last.Cell;
            }
            return true;
        }
        ReportTargetResult(slot, 1);
        return false;
    }

    /// <summary>
    /// The mode factor <c>k</c> of S 005a0dd0 [known: disassembly S 005a1244..005a12d2]: one draw for the modes 0..2, each step
    /// rounded to a float (<c>FILD; FSUB double; FDIV double 100; FSUBR double</c>); 1.0 without a draw for another mode.
    /// </summary>
    public float ModeFactor(AiMilitaryMode mode) => mode switch
    {
        AiMilitaryMode.Safe => 1.25f - ((int)(Rng.Next() % 100) - 35f) / 100f,
        AiMilitaryMode.Normal => 1f - ((int)(Rng.Next() % 60) - 30f) / 100f,
        AiMilitaryMode.Aggressive => 0.75f - ((int)(Rng.Next() % 50) - 25f) / 100f,
        _ => 1f,
    };

    /// <summary>
    /// <c>AttackExecution::ShouldAttackWeakestCandidate(slot, candidates, maxRatio)</c> S 005a0910 [known: disassembly]: more than
    /// one candidate, <c>specialAttackBestChance</c> (+0x94) at most the best ratio, the last candidate not near a secondary target
    /// (<see cref="AttackExecution.IsNearAnySlotCell"/>), <c>Military_GetMinAttackerFraction(last, ai, 1)</c> at most
    /// <c>specialAttackMinFactor</c> (+0x8c); then one draw: <c>rand % 100 &gt; counters[6] + specialAttackRandomValue</c> (+0x90,
    /// signed).
    /// </summary>
    public bool ShouldAttackWeakestCandidate(MilitarySystem military, AiProfileDef profile, AttackTarget t, SortedDictionary<float, Building> candidates, float maxRatio)
    {
        if (candidates.Count <= 1 || !(profile.Special.AttackBestChance <= maxRatio)) return false;
        var last = candidates.Values.Last();
        if (Attack.Execution.IsNearAnySlotCell(last.Cell, true, Player.Limits.AttackNearDistance)) return false;
        float min = military.AttackDispatch.MinAttackerFraction(Player.GamePlayer.Index, last, true);
        if (!(min <= profile.Special.AttackMinFactor)) return false;
        uint standing = Player.TerritoryMap.At(t.Pos).Counters[TerritoryMapElement.StandingSecondaryTargets];
        int threshold = unchecked((int)standing + profile.Special.AttackRandomValue);
        return (int)(Rng.Next() % 100) > threshold;
    }

    /// <summary>
    /// <c>AiAttack_ScoreAttackersVsFightHistory(ai, opponent, building)</c> S 0059e930 [known: disassembly S 0059e930..0059ea46]:
    /// <c>h</c> = <c>factor(Attack, Own)</c> (<c>GetFactor(0, 0)</c>, index 0), or with a remembered attack on the opponent
    /// (<see cref="FindNearestFight"/>, we attacked) the soldiers <c>Military_CountAttackersByKind(building, ai, persistent 1, 1.0,
    /// check 1)</c> counts divided by the record's own count; then one draw and
    /// <c>battleCalcRatio[2] · (r % 101) / 100 + (battleCalcRatio[0] · factor + battleCalcRatio[1] · h)</c>.
    /// </summary>
    public float ScoreAttackers(int opponent, Building b)
    {
        var profile = Player.Profile!;
        var record = FindNearestFight(b.Cell, opponent, 0);
        float factor = profile.Battle.Factors[AttackOwnFactor];
        float h = factor;
        if (record is not null && MilitarySys is { } military)
        {
            var (sword, bow) = military.AttackDispatch.CountAttackersByKind(Player.GamePlayer.Index, b, 1f, true, true);
            float count = sword + bow;
            h = count / (float)record.OwnSideCount;
        }
        return CombineScore(profile, factor, h);
    }

    /// <summary>
    /// <c>AiAttack_ScoreDefendersVsFightHistory(ai, opponent, building)</c> S 0059e810: as <see cref="ScoreAttackers"/> with
    /// <c>factor(Defense, Enemy)</c> (<c>GetFactor(1, 1)</c>, index 3) and, with a remembered attack, <c>Military_CountDefendersByKind(
    /// building, persistent 1, 1.0)</c> (always counted) divided by the record's other count when that is not 0. Its result is the
    /// defence fraction of the strength estimate (<see cref="EstimateStrengthRatio"/>).
    /// </summary>
    public float ScoreDefenders(int opponent, Building b)
    {
        var profile = Player.Profile!;
        var record = FindNearestFight(b.Cell, opponent, 0);
        float factor = profile.Battle.Factors[DefenseEnemyFactor];
        float h = factor;
        if (record is not null && MilitarySys is { } military)
        {
            var (sword, bow) = military.AttackDispatch.CountDefendersByKind(b, true, 1f);
            if (record.OtherSideCount != 0)
            {
                float count = sword + bow;
                h = count / (float)record.OtherSideCount;
            }
        }
        return CombineScore(profile, factor, h);
    }

    /// <summary>
    /// <c>AiAttackWatch_ScoreDefenceVsFightHistory(ai, opponent, building)</c> S 0059ea50: as <see cref="ScoreDefenders"/> with
    /// <c>factor(Defense, Own)</c> (<c>GetFactor(0, 1)</c>, index 2), the nearest remembered defence against the opponent and its own
    /// count.
    /// </summary>
    public float ScoreDefence(int opponent, Building b)
    {
        var profile = Player.Profile!;
        var record = FindNearestFight(b.Cell, opponent, 1);
        float factor = profile.Battle.Factors[DefenseOwnFactor];
        float h = factor;
        if (record is not null && MilitarySys is { } military)
        {
            var (sword, bow) = military.AttackDispatch.CountDefendersByKind(b, true, 1f);
            if (record.OwnSideCount != 0)
            {
                float count = sword + bow;
                h = count / (float)record.OwnSideCount;
            }
        }
        return CombineScore(profile, factor, h);
    }

    // the common tail of S 0059e930 / S 0059e810 / S 0059ea50: one draw, then
    // ratio[2] · ((r % 101) / 100) + (ratio[0] · factor + ratio[1] · h), each product and sum rounded to a float
    public float CombineScore(AiProfileDef profile, float factor, float h)
    {
        float random = (int)(Rng.Next() % 101) / 100f;
        var ratio = profile.Battle.BattleCalcRatio;
        float a = ratio[1] * h;
        float b = ratio[0] * factor + a;
        return ratio[2] * random + b;
    }

    /// <summary>
    /// <c>GameStats_ComputePlayerMilitaryStrength(player)</c> S 00533960: every soldier of the player adds the weight of its level
    /// (<see cref="StatisticsSystem.StrengthWeight"/>), then the player's stock (+0x34) of each soldier good of its tribe (both
    /// kinds, levels descending) times its level's weight; the activity of the player is not tested. Returned as the float the
    /// caller loads (<c>FILD</c>).
    /// </summary>
    public float MilitaryStrength(int player)
    {
        if (!PlayerTable.IsSlot(player)) return 0f;
        var p = Player.System.Players[player];
        var config = Player.Village.MilitaryConfig;
        int sum = 0;
        if (Player.World.TryGetSystem<SettlerSystem>(out var settlers) && p.Tribe is { } tribe)
            foreach (var s in settlers.Of(SettlerType.Soldier))
                if (s.Owner == player) sum += StatisticsSystem.StrengthWeight(SoldierTable.FindSoldierLevel(config, tribe, s.Profession));
        if (p.Tribe is { } t)
            for (int kind = 0; kind < SoldierTable.KindCount(config); kind++)
                foreach (int level in SoldierTable.LevelRange(config, t, kind, false))
                    if (SoldierTable.GetSoldier(config, t, kind, level)?.Entry?.Id is int id)
                        sum += p.Stock.CountOf(id) * StatisticsSystem.StrengthWeight(level);
        return sum;
    }

    // ── strength estimate ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>AiAttack_EstimateStrengthRatio(target, attacker, attackFraction, defenceFraction)</c> S 0059f290 [known: disassembly; the
    /// two fractions are its third and fourth arguments, which the decompilation drops]: the attacker's <c>NAI::StrengthCounter</c>
    /// visited by <c>DispatchAttackers</c> with the attack fraction (<see cref="AttackDispatch.DispatchAttackers"/>, both connector
    /// slots counting, <see cref="CountBuilding"/>); a summed strength <c>(0 + s[0]) + s[1]</c> of 0 gives −1; else the defender's
    /// counter (still holding the attacker as its player) visited by <c>DispatchDefenders</c> with the defence fraction (both slots
    /// counting), and
    /// <see cref="StrengthTally.RatioSquared"/>.
    /// </summary>
    public float EstimateStrengthRatio(Building target, int attacker, float attackFraction, float defenceFraction)
    {
        if (MilitarySys is not { } military) return -1f;
        var attackers = new StrengthTally();
        military.AttackDispatch.DispatchAttackers(attacker, target, attackFraction, (b, n) => CountBuilding(military, attackers, attacker, b, n),
            (b, n) => CountBuilding(military, attackers, attacker, b, n));
        float sum = 0f;
        for (int kind = 0; kind < 2; kind++) sum = attackers.Strength[kind] + sum;
        if (sum == 0f) return -1f;
        var defenders = new StrengthTally();
        military.AttackDispatch.DispatchDefenders(target, defenceFraction, (b, n) => CountBuilding(military, defenders, attacker, b, n),
            (b, n) => CountBuilding(military, defenders, attacker, b, n));
        return StrengthRule.Ratio(new AiStrengthRatioQuery(attackers, defenders));
    }

    /// <summary>
    /// <c>NAI::StrengthCounter::CountBuilding(building, n)</c> S 0059ec60 [known: disassembly]: a depot adds per kind and level of its
    /// owner's tribe (levels descending) its stock (<c>Depot+0x28</c>) of the soldier good to the count and that many times the
    /// good's strength at full health to the strength; any other building with <c>p</c> soldiers present
    /// (<c>CountPresentSoldiers</c> S 005661c0: <c>IsPresentInBuilding(s, 0)</c>) sums, over its whole garrison, the strength of the
    /// eligible soldiers (the counter's player's own: <c>IsAvailableInBuilding</c>; another player's: no fight reference and not
    /// in a fight) and adds <c>min(n, p)</c> to the count and <c>min(n, p) · sum / p</c> to the strength of its soldier kind
    /// (<c>Military+0x68</c>).
    /// </summary>
    public void CountBuilding(MilitarySystem military, StrengthTally tally, int counterPlayer, Building b, int n)
    {
        var config = military.Config;
        if (b.Definition.Depot)
        {
            if (!PlayerTable.IsSlot(b.Owner) || Player.System.Players[b.Owner].Tribe is not { } tribe) return;
            for (int kind = 0; kind < 2; kind++)
                foreach (int level in SoldierTable.LevelRange(config, tribe, kind, false))
                {
                    if (SoldierTable.GetSoldier(config, tribe, kind, level) is not { Entry: { } good } soldier) continue;
                    int count = b.OutputStock.GetCount(good);
                    if (count <= 0) continue;
                    var def = soldier.Definition.Soldier;
                    float strength = StrengthOf(military, def, def.Health, b.Owner) * count;
                    tally.Strength[kind] = strength + tally.Strength[kind];
                    tally.Count[kind] += count;
                }
            return;
        }
        int present = 0;
        foreach (var id in b.Military.Garrison)
            if (military.SoldierById(id) is { } s && military.Garrisons.IsPresentInBuilding(s, false)) present++;
        if (present <= 0) return;
        float sum = 0f;
        foreach (var id in b.Military.Garrison)
        {
            if (military.SoldierById(id) is not { SoldierGood: { } good } s) continue;
            bool eligible = counterPlayer == b.Owner ? military.Garrisons.IsAvailableInBuilding(s) : !s.FightState.IsInFight;
            if (eligible) sum = StrengthOf(military, good, s.HitPoints, s.Player) + sum;
        }
        int m = n > present ? present : n;
        int k = b.SoldierKind;
        float part = (float)m * sum;
        part /= present;
        if (k is 0 or 1)
        {
            tally.Strength[k] = part + tally.Strength[k];
            tally.Count[k] += m;
        }
    }

    /// <summary>
    /// <c>AiMilitary_ComputeSoldierStrength(good, health, player)</c> S 0059e6c0 [known: disassembly S 0059e6c0..0059e76f]:
    /// <c>(health / maxHealth · 0.8 + 0.2) · (blockingChance · C + (maxHealth · C / attackWaitTime + (maxHealth + B)))</c>, with
    /// <c>B</c> the good's hit damage and <c>C</c> its armour under the player's sacrifice modifiers
    /// (<c>SacrificeModifiers::GetHitDamageForProperty</c> S 006632b0: the own damage bonus, <c>GetArmorForProperty</c> S 00663370:
    /// the effective armour factor; each <c>trunc(f32(value · factor) + 0.5)</c>), every step rounded to a float (0.8 and 0.2 the
    /// f32 constants widened, S 007e7ad8, S 007e6d70).
    /// </summary>
    public static float SoldierStrength(MilitarySystem military, SoldierSection good, int health, int player) =>
        OriginalAiStrength.Instance.Soldier(Query(military, good, health, player));

    /// <summary>
    /// A soldier's strength by the world's <c>ai.strength</c> rule (<see cref="IAiStrengthRule.Soldier"/>, S 0059e6c0 in the
    /// base game).
    /// </summary>
    [Sadk.Engine.ModApi]
    public float StrengthOf(MilitarySystem military, SoldierSection good, int health, int player) =>
        StrengthRule.Soldier(Query(military, good, health, player));

    static AiSoldierStrengthQuery Query(MilitarySystem military, SoldierSection good, int health, int player) =>
        new(player, good, health, military.Sacrifices?.SoldierDamageFactor(player) ?? 1f, military.Sacrifices?.SoldierArmorFactor(player) ?? 1f);

    /// <summary>
    /// The arithmetic of S 0059e6c0 with the modified hit damage <paramref name="bonus"/> (B) and armour <paramref name="armor"/> (C).
    /// </summary>
    public static float SoldierStrength(int maxHealth, int bonus, int armor, int attackWaitTime, int blockingChance, int health)
    {
        float c = armor;
        float m = maxHealth;
        float t1 = m * c;
        float t2 = t1 / attackWaitTime;
        float u = t2 + (maxHealth + bonus);
        float w = c * blockingChance;
        float v = w + u;
        float r = health / m;
        float r2 = r * 0.8f;
        float r3 = r2 + 0.2f;
        return v * r3;
    }

    // ── attack watches and the fight history ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>MilitarySystem::AddAttackWatch(fight)</c> S 00585cd0 with <c>AiAttackWatch_InitFromAttack</c> S 0059b3f0: a new watch of the
    /// fight; when the fight's attacker is another player (the computer player defends) the defence score
    /// (<see cref="ScoreDefence"/>, one draw), the ignore roll (<see cref="RollIgnoreAttack"/>, one draw) and, the roll won and the
    /// neighbourhood comparison (<see cref="IsOwnScoreDominant"/>) false, <c>specialDefenseFactor</c> instead; the value goes to the
    /// target's defence fraction (<c>Military+0x64</c>), which <c>StartAttack</c> overwrites with the owner's setting in its next
    /// statement. The watch is filed by the fight's Unique, replacing one with the same key.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void AddAttackWatch(Fight f)
    {
        var w = new AttackWatch { Fight = f.Id };
        if (f.AttackerPlayer != Player.GamePlayer.Index && Player.Profile is { } profile && Player.Village.ById(f.Target) is { } target)
        {
            float score = ScoreDefence(f.AttackerPlayer, target);
            if (RollIgnoreAttack(profile, target) && !IsOwnScoreDominant(target)) score = profile.Special.DefenseFactor;
            MilitarySys?.AttackDispatch.SetDefenceFraction(target, score);
        }
        w.Initialized = true;
        w.Handled = false;
        AttackWatches[f.Id] = w;
    }

    /// <summary>
    /// <c>AiMilitary_RollChanceMinusMarkedCells(ai, building)</c> S 0059eb70: <c>specialDefenseRandomValue</c> (+0x9c) less 20 for
    /// each of the 3 × 3 low-res cells around the building (dx outer, dy inner) that is a target area of the selection
    /// (<see cref="AttackTargetSelection.IsTargetCell"/>); one draw; true when the chance is below <c>rand % 100</c>.
    /// </summary>
    public bool RollIgnoreAttack(AiProfileDef profile, Building b)
    {
        int chance = profile.Special.DefenseRandomValue;
        var c = GridPos.LowResOf(b.Cell);
        for (int dx = -1; dx < 2; dx++)
            for (int dy = -1; dy < 2; dy++)
                if (Attack.Selection.IsTargetCell(new GridPos(c.X + dx, c.Y + dy))) chance -= 20;
        return chance < (int)(Rng.Next() % 100);
    }

    /// <summary>
    /// <c>AiLowResGrid_CompareNeighbourhood(ai, building)</c> S 0059ee80 [known: disassembly]: over the 3 × 3 cells of the own
    /// military map around the building's low-res cell (dx outer, dy inner) inside the grid, weight 1.0 at (+1, +1) and 0.5
    /// elsewhere: <c>balance = w · (threat − threatUnfinished) + balance</c>, <c>score = w · score + score</c>; true when
    /// <c>score &gt; balance · 1.5</c>.
    /// </summary>
    public bool IsOwnScoreDominant(Building b)
    {
        var map = Player.System.MilitaryMaps[Player.GamePlayer.Index];
        var c = GridPos.LowResOf(b.Cell);
        float balance = 0f, score = 0f;
        for (int dx = -1; dx < 2; dx++)
            for (int dy = -1; dy < 2; dy++)
            {
                float weight = dx == 1 && dy == 1 ? 1f : 0.5f;
                var p = new GridPos(c.X + dx, c.Y + dy);
                if (!map.Contains(p)) continue;
                var e = map.At(p);
                balance = (e.Threat - e.ThreatUnfinished) * weight + balance;
                score = weight * e.Score + score;
            }
        return balance * 1.5f < score;
    }

    /// <summary>
    /// <c>MilitarySystem::RemoveAttackWatch(fight)</c> S 00585810: the fight's watch dropped. [deviation: crash] S 00585810: the
    /// original's map lookup is unchecked (a fight without a watch is not expected); here nothing happens then.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void RemoveAttackWatch(Fight f) => AttackWatches.Remove(f.Id);

    /// <summary>
    /// The 127-tick step of <c>MilitarySystem::Update</c> S 00585380: <c>AiAttackWatch_Evaluate</c> S 0059b2f0 for every watch in
    /// the map's order (ascending fight Unique) (<see cref="AiTaskNames.MilitaryAttackWatches"/>).
    /// </summary>
    public void EvaluateAttackWatches()
    {
        foreach (var w in AttackWatches.Values.ToArray()) EvaluateAttackWatch(w);
    }

    /// <summary>
    /// <c>AiAttackWatch_Evaluate(watch)</c> S 0059b2f0 [known: disassembly]: not handled; the fight started (start countdown +0x24 at
    /// 0), with a target (+0x38) owned by the fight's defender (+0x1c); the live ratio of the computer player's side
    /// (<see cref="LiveStrengthRatio"/>) below 0.5 (the profile's <see cref="AiLimitsSection.RetreatRatio"/>). The attacker, while the fight's phase is Fighting (<c>Military_IsField8A0Zero</c>
    /// S 00570d10), draws once and retreats (<c>Military_RequestCancel</c> S 00570900) when <c>rand % 100 &lt; retreatChance</c>
    /// (+0x54); the defender, while the building's destroy countdown is not running and it is not a headquarters type
    /// (S 00532610), draws once and starts the countdown (<c>NVillage::Military::StartDestroyCountdown</c> S 0055fc10:
    /// <c>actionsInFightDelayTime</c>) when <c>rand % 100 &lt; destroyLostBuildingChance</c> (+0x58). After a draw the watch is
    /// handled; without one it stays open for the next round.
    /// </summary>
    public void EvaluateAttackWatch(AttackWatch w)
    {
        if (w.Handled || MilitarySys is not { } military || Player.Profile is not { } profile) return;
        // the original resolves the watch's fight reference without a test; a watch outlives its fight only through a missed removal
        if (military.FightController.FightById(w.Fight) is not { } f) return;
        if (f.StartCountdown != 0 || !f.Target.IsValid) return;
        if (Player.Village.ById(f.Target) is not { } target || target.Owner != f.DefenderPlayer) return;
        int own = Player.GamePlayer.Index;
        if (!(LiveStrengthRatio(military, f, own) < Player.Limits.RetreatRatio)) return;
        if (f.AttackerPlayer == own)
        {
            if (military.FightController.PhaseOf(f) != FightPhase.Fighting) return;
            if ((int)(Rng.Next() % 100) < profile.Battle.RetreatChance)
            {
                military.FightController.RequestCancel(f);
                w.Handled = true;
                return;
            }
        }
        else
        {
            if (target.DestroyCountdown >= 0) return;
            if (VillageSystem.IsHeadquartersType(target.Definition)) return;
            if ((int)(Rng.Next() % 100) < profile.Battle.DestroyLostBuildingChance)
                military.Garrisons.StartDestroyCountdown(target);
        }
        w.Handled = true;
    }

    /// <summary>
    /// <c>AiFight_ComputeStrengthRatioForPlayer(fight, player)</c> S 0059f100 [known: disassembly]: the player's side (0 for the
    /// fight's attacker, else 1; <c>Fight::GetSideOfPlayer</c> S 005707b0) and the other, each tallied over its soldier list in
    /// order, skipping a soldier that left the fight (<c>SoldierFightState+0xa0</c>), its good's kind getting its strength at its
    /// current life points and one count; then <see cref="StrengthTally.RatioSquared"/> of the player's side against the other.
    /// </summary>
    public float LiveStrengthRatio(MilitarySystem military, Fight f, int player)
    {
        int side = player != f.AttackerPlayer ? 1 : 0;
        var ours = new StrengthTally();
        var theirs = new StrengthTally();
        for (int i = 0; i < 2; i++)
        {
            var tally = i == 0 ? ours : theirs;
            var list = f.Sides[i == 0 ? side : 1 - side];
            foreach (var id in list.Soldiers)
            {
                if (military.SoldierById(id) is not { SoldierGood: { } good } s || s.FightState.LeftFight) continue;
                int kind = s.SoldierKind;
                // the computer players' tally knows the base game's two kinds (StrengthTally S 0059efe0): a mod's kind is not counted
                if ((uint)kind >= (uint)tally.Strength.Length) continue;
                tally.Strength[kind] = tally.Strength[kind] + StrengthOf(military, good, s.HitPoints, s.Player);
                tally.Count[kind]++;
            }
        }
        return StrengthRule.Ratio(new AiStrengthRatioQuery(ours, theirs));
    }

    /// <summary>
    /// <c>MilitarySystem::RecordFightStart(fight)</c> S 005855e0: with a watch of the fight, <c>AiFightHistory::AddOrUpdate</c>
    /// S 0059be60 with the record of <c>AiFightData::InitFromWatch</c> S 0059b5b0 (the target's cell, we-defend = the fight's
    /// attacker is another player, the other party, the sizes of the two side lists): a record with the same side flag and cell is
    /// overwritten (the opponent is no part of the key), else the record is appended.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void RecordFightStart(Fight f)
    {
        if (!AttackWatches.ContainsKey(f.Id)) return;
        int weDefend = f.AttackerPlayer != Player.GamePlayer.Index ? 1 : 0;
        // the original reads the target through the reference's cached pointer; the remake has the bound cell when it went
        var pos = Player.Village.ById(f.Target)?.Cell ?? f.TargetCell;
        var record = new AiFightRecord
        {
            Pos = pos, WeDefend = weDefend, Opponent = weDefend == 0 ? f.DefenderPlayer : f.AttackerPlayer,
            AttackerCount = (uint)f.Sides[0].Soldiers.Count, DefenderCount = (uint)f.Sides[1].Soldiers.Count,
        };
        foreach (var r in FightHistory)
            if (r.WeDefend == weDefend && r.Pos == pos)
            {
                r.CopyFrom(record);
                return;
            }
        FightHistory.Add(record);
    }

    /// <summary>
    /// <c>AiFightHistory::FindNearest(pos, opponent, weDefend)</c> S 0059b800: of the records with the side flag and the opponent,
    /// the one at the smallest hex distance (strictly, the first wins a tie); null without one.
    /// </summary>
    public AiFightRecord? FindNearestFight(MapPos pos, int opponent, int weDefend)
    {
        AiFightRecord? best = null;
        int bestDistance = int.MaxValue;
        foreach (var r in FightHistory)
        {
            if (r.WeDefend != weDefend || r.Opponent != opponent) continue;
            int d = HexGrid.Distance(r.Pos, pos);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = r;
            }
        }
        return best;
    }
}
