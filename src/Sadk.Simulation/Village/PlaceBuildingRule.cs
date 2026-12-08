using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// What <see cref="IPlaceBuildingRule"/> is asked: the sender <paramref name="Player"/> of a place command, the building type
/// <paramref name="Type"/> it names (<paramref name="Building"/> its definition), the sender's tribe (null for a player without
/// one) and whether the map script locked the type for the sender (<c>Player::IsLocked(0, type)</c> S 005be970,
/// <c>menu.lockBuilding</c>).
/// </summary>
[ModApi]
public readonly record struct PlaceBuildingQuery(int Player, RegistryEntry Type, BuildingDef Building, TribeDef? Tribe, bool Locked);

/// <summary>
/// <c>village.placeBuilding</c>: whether a place command (0x20002, <c>nGame::System::HandlePlaceBuilding</c> S 00781980) may place
/// its type for its sender at all, asked before the site check (<c>CanPlaceBuildingTypeAt</c>); a refusal is silent, as a failed
/// site check is. core.game's (<see cref="OriginalPlaceBuilding"/>) allows every type.
/// </summary>
[ModApi]
[GameRule("village.placeBuilding")]
public interface IPlaceBuildingRule
{
    /// <summary>
    /// Whether the command may place the type.
    /// </summary>
    bool Allows(in PlaceBuildingQuery query);
}

/// <summary>
/// The base of a layer of <c>village.placeBuilding</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class PlaceBuildingLayer(IPlaceBuildingRule below) : StackedRule<IPlaceBuildingRule>(below), IPlaceBuildingRule
{
    /// <inheritdoc cref="IPlaceBuildingRule.Allows"/>
    public virtual bool Allows(in PlaceBuildingQuery query) => Below.Allows(query);
}

/// <summary>
/// core.game's <c>village.placeBuilding</c>, the original's: <c>HandlePlaceBuilding</c> S 00781980 tests neither the type's lock
/// for the player, nor the tribe, nor the construction time (only the build menu filters those, ingame-ui.md §3.8.10), so every
/// type is allowed and a castle type placed by command completes at once ([original-bug] S 00781980; the Refined mod's
/// <c>Refined.PlaceOnlyWhatTheMenuOffers</c> fixes it).
/// </summary>
[ModApi]
[Rule]
public class OriginalPlaceBuilding : IPlaceBuildingRule
{
    /// <inheritdoc/>
    public virtual bool Allows(in PlaceBuildingQuery query) => true;
}
