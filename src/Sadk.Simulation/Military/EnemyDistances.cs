using Sadk.Engine;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>NMilitary::Distances</c> (military.md §3.1), owned by <see cref="MilitarySystem"/>: every 11th update
/// each territory building's distance to the nearest enemy military building, with and without its owner's ignore flags
/// (<c>UpdateBuildingEnemyDistances</c> S 00574e40).
/// </summary>
public sealed class EnemyDistances : MilitaryPart
{
    internal EnemyDistances(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    Garrisons Garrisons => Military.Garrisons;

    /// <summary>
    /// The start value of the enemy distance search (S 005337e0).
    /// </summary>
    public const int NoEnemyDistance = 1000;

    /// <summary>
    /// <c>Distances+4</c>: 10 from the constructor (<see cref="MilitaryLimitsSection.EnemyDistancePeriod"/> when the military
    /// starts); a pass runs when it is 0, then it is the period again (S 00574e40).
    /// </summary>
    public int Countdown { get; internal set; } = 10;

    // ── distances (every 11th update) ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::Distances::UpdateBuildingEnemyDistances</c> S 00574e40: when the countdown is 0, every territory building that
    /// is not a depot gets its distances A (with the owner's ignore flags) and B (without), and the countdown is 10 again;
    /// otherwise the countdown goes down.
    /// <para>
    /// The original asks <see cref="MinDistanceToEnemyMilitaryBuilding"/> twice a building, each a walk over every territory
    /// building: work that grows with the square of their number (a filled 1024 × 1024 map: several hundred thousand distances
    /// every 11th tick). The pass takes the same minimum over the same buildings from an index made once at its start (the
    /// occupied territory buildings of the slots by row, the players' enmity and ignore flags as tables), which stops a
    /// search where the rows alone are farther than the nearest enemy found: a hex step changes the row by at most 1. Nothing
    /// the pass does changes a building's owner, occupation or place, so the index holds for the whole pass.
    /// </para>
    /// [decision: closed — a step of the military's tick]
    /// </summary>
    internal void Update()
    {
        if (Countdown != 0)
        {
            Countdown--;
            return;
        }
        BuildIndex();
        var buildings = Village.TerritoryBuildings;
        for (int i = 0; i < buildings.Count; i++)        // by index: an interface's enumerator is an object
        {
            var b = buildings[i];
            if (b.Definition.Depot) continue;
            UpdateBuildingDistancesIndexed(b);
        }
        Countdown = Config.Limits.EnemyDistancePeriod;
    }

    // the pass's index: the occupied territory buildings of the slots, sorted by row; enmity [player × slots + owner] without
    // and with the player's ignore flags. Kept between passes (no garbage), rebuilt at each
    readonly record struct Candidate(int Row, MapPos Cell, int Owner);

    sealed class ByRow : IComparer<Candidate>
    {
        public static readonly ByRow Instance = new();
        public int Compare(Candidate x, Candidate y) => x.Row.CompareTo(y.Row);
    }

    Candidate[] candidates = new Candidate[64];
    int candidateCount;
    bool[] enemy = Array.Empty<bool>(), enemyNotIgnored = Array.Empty<bool>();

    void BuildIndex()
    {
        candidateCount = 0;
        foreach (var other in Village.TerritoryBuildings)
        {
            if (!PlayerTable.IsSlot(other.Owner) || !other.TerritoryActive) continue;
            if (candidateCount == candidates.Length) Array.Resize(ref candidates, candidateCount * 2);
            candidates[candidateCount++] = new Candidate(other.Cell.Y, other.Cell, other.Owner);
        }
        Array.Sort(candidates, 0, candidateCount, ByRow.Instance);
        int slots = PlayerTable.SlotCount;
        if (enemy.Length != slots * slots)
        {
            enemy = new bool[slots * slots];
            enemyNotIgnored = new bool[slots * slots];
        }
        for (int p = 0; p < slots; p++)
        {
            var me = Players[p];
            for (int q = 0; q < slots; q++)
            {
                bool e = me.IsEnemyOf(Players[q]);
                enemy[p * slots + q] = e;
                enemyNotIgnored[p * slots + q] = e && !me.Military.IgnoresDistanceTo(q);
            }
        }
    }

    // the two minima of MinDistanceToEnemyMilitaryBuilding before its sea term, from the index: A with the ignore flags, B
    // without (A's buildings are a part of B's, so A is never below B and the search stops at A)
    (int A, int B) NearestEnemies(MapPos cell, int player)
    {
        int bestA = NoEnemyDistance, bestB = NoEnemyDistance, row = cell.Y, slots = PlayerTable.SlotCount, at = player * slots;
        int lo = 0, hi = candidateCount;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (candidates[mid].Row < row) lo = mid + 1;
            else hi = mid;
        }
        for (int i = lo; i < candidateCount; i++)
        {
            ref readonly var c = ref candidates[i];
            if (c.Row - row >= bestA) break;
            Consider(c);
        }
        for (int i = lo - 1; i >= 0; i--)
        {
            ref readonly var c = ref candidates[i];
            if (row - c.Row >= bestA) break;
            Consider(c);
        }
        return (bestA, bestB);

        void Consider(in Candidate c)
        {
            if (!enemy[at + c.Owner]) return;
            int d = HexGrid.Distance(cell, c.Cell);
            if (d < bestB) bestB = d;
            if (d < bestA && enemyNotIgnored[at + c.Owner]) bestA = d;
        }
    }

    // UpdateBuildingDistances with the pass's index: the same values, the sea terms asked in the same order
    void UpdateBuildingDistancesIndexed(Building b)
    {
        int zoneBefore = Garrisons.ProximityZoneA(b);
        bool slot = PlayerTable.IsSlot(b.Owner);
        var (nearA, nearB) = slot ? NearestEnemies(b.Cell, b.Owner) : (NoEnemyDistance, NoEnemyDistance);
        int distance = slot ? SeaTerm(b.Cell, b.Owner, true, nearA) : NoEnemyDistance;
        if (distance != b.Military.EnemyDistanceA) b.MarkRenderInputs();
        b.Military.EnemyDistanceA = distance;
        b.Military.EnemyDistanceB = slot ? SeaTerm(b.Cell, b.Owner, false, nearB) : NoEnemyDistance;
        if (Garrisons.ProximityZoneA(b) != zoneBefore) Garrisons.GarrisonChangedOf(b);
    }

    int SeaTerm(MapPos cell, int player, bool useIgnoreFlags, int best) =>
        Military.SeaLink.SeaDistanceToEnemy(Military.AttackDispatch.SeaContext(false), cell, player, useIgnoreFlags, best);

    /// <summary>
    /// <c>Distances::UpdateBuilding</c> S 00574d60.
    /// </summary>
    [ModApi]
    public void UpdateBuildingDistances(Building b)
    {
        int zoneBefore = Garrisons.ProximityZoneA(b);
        int distance = MinDistanceToEnemyMilitaryBuilding(b.Cell, b.Owner, true);
        // the zone the presentation draws follows it (BuildingRenderInputs.Zone)
        if (distance != b.Military.EnemyDistanceA) b.MarkRenderInputs();
        b.Military.EnemyDistanceA = distance;
        b.Military.EnemyDistanceB = MinDistanceToEnemyMilitaryBuilding(b.Cell, b.Owner, false);
        if (Garrisons.ProximityZoneA(b) != zoneBefore) Garrisons.GarrisonChangedOf(b);
    }

    /// <summary>
    /// <c>GameQueryHelper::MinDistanceToEnemyMilitaryBuilding</c> S 005337e0: from 1000, the smallest hex distance to an occupied
    /// territory building of an enemy (with the flags, not of an ignored player); then the sea link's term
    /// (<see cref="ISeaLink.SeaDistanceToEnemy"/>, the original's: a nearer own harbour with a route to an enemy harbour on the
    /// cell's landmass replaces it, S 005b5e00 with the same filter flag).
    /// </summary>
    public int MinDistanceToEnemyMilitaryBuilding(MapPos cell, int player, bool useIgnoreFlags)
    {
        int best = NoEnemyDistance;
        if (!PlayerTable.IsSlot(player)) return best;
        var me = Players[player];
        var buildings = Village.TerritoryBuildings;
        for (int i = 0; i < buildings.Count; i++)
        {
            var other = buildings[i];
            if (!PlayerTable.IsSlot(other.Owner) || !me.IsEnemyOf(Players[other.Owner]) || !other.TerritoryActive) continue;
            if (useIgnoreFlags && me.Military.IgnoresDistanceTo(other.Owner)) continue;
            int d = HexGrid.Distance(cell, other.Cell);
            if (d < best) best = d;
        }
        return SeaTerm(cell, player, useIgnoreFlags, best);
    }

    /// <summary>
    /// The pass's index answers as <see cref="MinDistanceToEnemyMilitaryBuilding"/> for both flags (for the tests; the index is
    /// made for the call).
    /// </summary>
    public (int A, int B) IndexedDistances(MapPos cell, int player)
    {
        BuildIndex();
        if (!PlayerTable.IsSlot(player)) return (NoEnemyDistance, NoEnemyDistance);
        var (a, b) = NearestEnemies(cell, player);
        return (SeaTerm(cell, player, true, a), SeaTerm(cell, player, false, b));
    }

}
