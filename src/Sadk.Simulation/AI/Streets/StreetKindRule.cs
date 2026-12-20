using Core.Game.Net;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Streets;

/// <summary>
/// What <see cref="IAiStreetKindRule.Kind"/> is asked: a street a computer player is about to lay, of the kind its plan
/// names.
/// </summary>
/// <param name="Player">the computer player's slot</param>
/// <param name="From">the flag cell the street starts at</param>
/// <param name="Target">the cell the street is laid to</param>
/// <param name="Type">the kind the original lays (<see cref="StreetType.Land"/>, or <see cref="StreetType.Water"/> for a
/// segment over water)</param>
[ModApi(Since = "0.4")]
public readonly record struct AiStreetKindQuery(int Player, MapPos From, MapPos Target, StreetType Type);

/// <summary>
/// <c>ai.streetKind</c>: the kind of street a computer player lays (<c>AIStreetConstruction_BuildStreetTo</c> S 005a3050, every
/// street of its construction, its optimisers and its depots goes through it), so a mod's kind of street (<c>net.streetKind</c>,
/// docs/remake/mods.md §14.6) is built by the computer players too. The base game's (core.game, <see cref="CoreGameAiStreetKind"/>)
/// lays the kind of the plan: the original's land street, and the water street over water. The street is planned and
/// searched by the kind the rule answers (its <c>net.streetSearch</c>); a kind its planner cannot lay there is no street, as a
/// land street that cannot be laid is none.
/// <para>
/// Asked only while a mod layers the rule; a pure function of its query.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class PavedRoads(IAiStreetKindRule below) : AiStreetKindLayer(below)
/// {
///     public override StreetType Kind(in AiStreetKindQuery q) =>
///         q.Type == StreetType.Land ? PavedRoad.Type : base.Kind(q);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("ai.streetKind")]
public interface IAiStreetKindRule
{
    /// <summary>
    /// The kind of street laid.
    /// </summary>
    StreetType Kind(in AiStreetKindQuery q);
}

/// <summary>
/// core.game's <c>ai.streetKind</c> (<see cref="IAiStreetKindRule"/>): the plan's kind, S 005a3050.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameAiStreetKind : IAiStreetKindRule
{
    /// <summary>
    /// The query's kind: the original's.
    /// </summary>
    public virtual StreetType Kind(in AiStreetKindQuery q) => q.Type;
}
