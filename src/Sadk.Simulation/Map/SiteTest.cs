using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <summary>
/// The sub-tests of a building site (<c>GameQuery::CanPlaceBuildingAt</c> S 0052fbe0, village-buildings.md §3.1), numbered in
/// the original's order, as <see cref="SiteTestQuery.Test"/> names them. A remake vocabulary of the original's rule order
/// ([decision: closed — format]: the numbers are the order of S 0052fbe0, which no mod extends).
/// </summary>
[ModApi(Since = "0.4")]
public static class SiteTests
{
    /// <summary>1: the anchor's territory owner is the player (or the second player asked).</summary>
    public const int Territory = 1;

    /// <summary>2: a territory building (the military bit 0x40 of the size) has no other within 4 cells
    /// (<see cref="GameQuery.HasNoTerritoryBuildingWithinRadius4"/>).</summary>
    public const int MilitarySpacing = 2;

    /// <summary>3: the entrance flag cell (anchor + direction 1) has the class's ground and has or takes a flag.</summary>
    public const int Entrance = 3;

    /// <summary>4: the anchor and its six neighbours carry neither the blocked bit nor the logic object bit.</summary>
    public const int OpenAround = 4;

    /// <summary>5: the land neighbours' slope against the class's average height (<see cref="IPlacementClass.NeighbourAverageRadius"/>).</summary>
    public const int NeighbourSlope = 5;

    /// <summary>6: the mine's anchor is a free mining cell (<see cref="IPlacementClass.MiningAnchor"/>; the test that ends a mine's checks).</summary>
    public const int MiningAnchor = 6;

    /// <summary>7: the footprint is free (<see cref="IPlacementClass.FootprintSteps"/>, its ground and forbidden bits).</summary>
    public const int Footprint = 7;

    /// <summary>8: no building with a clearance within the class's clearance, and the ring's slope (<see cref="IPlacementClass.Clearance"/>, <see cref="IPlacementClass.SlopeRing"/>).</summary>
    public const int Clearance = 8;

    /// <summary>9: the plot's slope within the levelling radius (<see cref="IPlacementClass.LevelRadius"/>).</summary>
    public const int LevelSlope = 9;

    /// <summary>10: the ship site's shore and free water neighbour (<see cref="IPlacementClass.Shore"/>).</summary>
    public const int Shore = 10;
}

/// <summary>
/// What <see cref="ISiteTestRule.Waives"/> is asked: a site failed one of the original's sub-tests.
/// </summary>
/// <param name="Player">the player the site is asked for</param>
/// <param name="Cell">the anchor</param>
/// <param name="Size">the size mask asked (<c>BuildingDef.Size</c>; the class's plot when the construction flags ask)</param>
/// <param name="Class">the placement class of the size (<see cref="PlacementClassSet.ClassOf(int)"/>)</param>
/// <param name="Test">the sub-test it failed (<see cref="SiteTests"/>)</param>
[ModApi(Since = "0.4")]
public readonly record struct SiteTestQuery(int Player, MapPos Cell, int Size, PlacementClass Class, int Test);

/// <summary>
/// <c>map.siteTest</c>: whether a building site that fails one of the original's sub-tests (<see cref="SiteTests"/>) is good
/// all the same, so a mod can widen what the placement test allows (a territory building closer to another, a mine without
/// a free mining anchor, a site outside the territory); a type's placement rules (<see cref="Sadk.Engine.Content.BuildingDef"/>
/// <c>Placement</c>, <c>IPlacementRule</c>) forbid more. The base game's (core.game, <see cref="CoreGameSiteTest"/>) waives
/// nothing: the original's verdict.
/// <para>
/// The placement test (<see cref="GameQuery.CanPlaceBuildingAt"/>) and the construction flags
/// (<see cref="GameQuery.ComputeCellFlags"/>) ask it alike, only for a sub-test that failed and only while a mod layers the
/// rule; a waived sub-test is passed whole and the next one is tested. A cell outside the map is never waived. What a class's
/// values decide (its footprint, slope limit, clearance, shore) a mod changes in its class instead
/// (<see cref="PlacementClassKind"/>).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("map.siteTest")]
public interface ISiteTestRule
{
    /// <summary>
    /// The site passes the failed sub-test all the same.
    /// </summary>
    bool Waives(in SiteTestQuery query);
}

/// <summary>
/// core.game's <c>map.siteTest</c> (<see cref="ISiteTestRule"/>): nothing is waived (S 0052fbe0).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameSiteTest : ISiteTestRule
{
    /// <summary>
    /// False: the original's verdict stands.
    /// </summary>
    public virtual bool Waives(in SiteTestQuery q) => false;
}
