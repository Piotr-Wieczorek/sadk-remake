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
    /// <c>Distances+4</c>: 10 from the constructor; a pass runs when it is 0, then it is 10 again (S 00574e40).
    /// </summary>
    public int Countdown { get; internal set; } = Period;

    /// <summary>
    /// The distances' countdown reset (S 00574e40).
    /// </summary>
    public const int Period = 10;

    // ── distances (every 11th update) ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::Distances::UpdateBuildingEnemyDistances</c> S 00574e40: when the countdown is 0, every territory building that
    /// is not a depot gets its distances A (with the owner's ignore flags) and B (without), and the countdown is 10 again;
    /// otherwise the countdown goes down.
    /// </summary>
    internal void Update()
    {
        if (Countdown != 0)
        {
            Countdown--;
            return;
        }
        foreach (var b in Village.TerritoryBuildings)
        {
            if (b.Definition.Depot) continue;
            UpdateBuildingDistances(b);
        }
        Countdown = Period;
    }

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
        foreach (var other in Village.TerritoryBuildings)
        {
            if (!PlayerTable.IsSlot(other.Owner) || !me.IsEnemyOf(Players[other.Owner]) || !other.TerritoryActive) continue;
            if (useIgnoreFlags && me.Military.IgnoresDistanceTo(other.Owner)) continue;
            int d = HexGrid.Distance(cell, other.Cell);
            if (d < best) best = d;
        }
        return Military.SeaLink.SeaDistanceToEnemy(Military.AttackDispatch.SeaContext(false), cell, player, useIgnoreFlags, best);
    }

}
