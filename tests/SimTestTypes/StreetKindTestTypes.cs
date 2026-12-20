using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's street kind (StreetKindTests): a causeway of number 4, carried like a land street, whose carriers walk a quarter
/// faster, upgraded to the paved street when busy, searched by <see cref="StraightStreetSearch"/>.
/// </summary>
[SlotImplementation(Name)]
public sealed class CausewayStreet : StreetKindPiece
{
    public const string Name = "test.streetKind.causeway";

    public override int Id => 4;

    public override float SpeedFactor => 1.25f;

    public override string? UpgradesTo => StreetKindNames.Upgraded;

    public override string Search => StraightStreetSearch.Name;
}

/// <summary>
/// A mod's street search: every step onto a cell of the player's territory without a flag (but the search's start) and not on
/// the path so far costs 1.
/// </summary>
[SlotImplementation(Name)]
public sealed class StraightStreetSearch : IStreetSearchRule
{
    public const string Name = "test.streetSearch.straight";

    public bool CanSearch(StreetSearch search, AStarQuery query) =>
        search.Net.Map.InMap(MapGrid.Of(query.To)) && search.Net.Map.TerritoryAt(MapGrid.Of(query.To)) == search.Player;

    public void PrepareSearch(StreetSearch search, AStarQuery query) => search.State = 7;

    public int StepCost(StreetSearch search, AStarQuery query, GridCell a, GridCell b, int arg)
    {
        var map = search.Net.Map;
        var cell = MapGrid.Of(b);
        if (!map.InMap(cell) || map.TerritoryAt(cell) != search.Player) return -1;
        if (b != query.From && (map.ObjectAt(cell, CellLayer.Flag).IsValid || search.InPath(cell))) return -1;
        return 1;
    }
}

/// <summary>
/// A mod's street kind under a base game's number: refused.
/// </summary>
[SlotImplementation("test.streetKind.taken")]
public sealed class TakenIdStreet : StreetKindPiece
{
    public override int Id => 2;
}
