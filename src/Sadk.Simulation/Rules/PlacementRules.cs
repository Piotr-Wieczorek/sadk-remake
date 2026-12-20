using System.Globalization;
using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Rules;

/// <summary>
/// core.game's <c>placement.nearWater(distance)</c> (<see cref="IPlacementRule"/>, mods.md §14.1), the remake's own: a shore
/// cell (<see cref="GridBits.Shore"/>) lies within <c>distance</c> cells of the site over walkable ground. The search is the
/// fisher's (<see cref="GroundResources.NearestShoreCell"/>, <c>NMovie::LookForFishing::Start</c> S 0077f670 without its fish
/// test) from the cell north-east of the anchor, where the building's worker comes out (the entrance flag cell of
/// <c>CanPlaceBuildingAt</c>), so a site the rule allows is one from which a worker finds the water. No type of the original
/// names it.
/// </summary>
[SlotImplementation(Name)]
public sealed class NearWater : IPlacementRule
{
    public const string Name = "placement.nearWater";

    public IEnumerable<string> CheckParameters(SlotUse use)
    {
        var v = use.Get("distance");
        if (v is null) yield return "the parameter distance is missing";
        else if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) || d < 0)
            yield return $"distance=\"{v}\" is not a whole number of cells, 0 or more";
    }

    public bool Allows(in PlacementSite site) =>
        site.World.System<MapSystem>().NearestShoreCell(HexGrid.Step(site.Cell, 1), site.Use.Int("distance", 0)) != MapPos.None;
}
