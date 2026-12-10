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
/// site check is. core.game's (<see cref="CoreGamePlaceBuilding"/>) allows what the build menu offers the sender.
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
/// core.game's <c>village.placeBuilding</c>: a place command may place only a type the build menu offers its sender
/// (<c>RebuildBuildingButtons</c> S 00634db0, ingame-ui.md §3.8.10): one of the sender's tribe (<c>tp_addBuilding</c>), with a
/// construction time above 0 and a size mask, not locked for the sender by the map script (<c>menu.lockBuilding</c>).
/// <para>
/// [original-bug] S 00781980: <c>HandlePlaceBuilding</c> tests none of the three (only the build menu filters them), so a
/// command can place another tribe's building, a locked one, or a castle type, which completes at once. The remake refuses
/// them.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
[Rule]
public class CoreGamePlaceBuilding : IPlaceBuildingRule
{
    /// <inheritdoc/>
    public virtual bool Allows(in PlaceBuildingQuery query) =>
        !query.Locked && query.Building.Construction.ConstructionTime > 0 && query.Building.Size != 0 && OfTribe(query);

    /// <summary>
    /// The type is one of the sender's tribe's buildings (<c>tp_addBuilding</c>); never for a sender without a tribe.
    /// </summary>
    protected static bool OfTribe(in PlaceBuildingQuery query)
    {
        if (query.Tribe is null) return false;
        foreach (var r in query.Tribe.Buildings)
            if (r.Entry?.Id == query.Type.Id) return true;
        return false;
    }
}

/// <summary>
/// The former name of <see cref="CoreGamePlaceBuilding"/>, from when core.game's <c>village.placeBuilding</c> was the original's.
/// It registers no rule of its own.
/// </summary>
[ModApi]
[Obsolete("renamed CoreGamePlaceBuilding, core.game's village.placeBuilding (it allows only what the build menu offers); removed in 0.4", DiagnosticId = "SADK0002")]
public class OriginalPlaceBuilding : CoreGamePlaceBuilding
{
}
