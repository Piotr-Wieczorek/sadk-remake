using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// What <see cref="IBuilderFinishedRule"/> is asked: a builder whose <c>ConstructBuilding</c> movie has ended on its site,
/// the construction done (<c>Construction::Complete</c> S 0055ef00 has run; the site is still linked to the builder).
/// </summary>
/// <param name="Site">the building the builder worked on: finished, or an upgrade whose work is done (the type is still the old
/// one: the upgrade's completion, <c>NVillage::Upgrade::Complete</c> S 005672c0, changes it in the village step of the next tick,
/// once the builder is unlinked)</param>
/// <param name="Builder">the builder, standing on the site's flag cell, still linked to the site</param>
/// <param name="Village">the village, for its operations (<see cref="VillageSystem.TakeAsWorker"/>,
/// <see cref="VillageSystem.UnlinkBuilder"/>)</param>
[ModApi]
public readonly record struct BuilderFinishedQuery(Building Site, Constructor Builder, VillageSystem Village);

/// <summary>
/// <c>construction.builderFinished</c>: what becomes of a builder when its construction is done (the end of state 0x1b of
/// <c>Constructor::UpdateBuildingConstruction</c> S 0065e1d0). The rule acts: it must leave the builder unlinked from the site
/// (<see cref="VillageSystem.UnlinkBuilder"/> and <see cref="Constructor.Site"/> cleared), sent off or turned into something
/// else, since a builder still linked works on. The base game's (core.game, <see cref="OriginalBuilderFinished"/>): the
/// original's, the builder unlinked and sent home (<c>VillageLink_UnlinkBuilder</c>, <c>Settler::StopAndSetState3</c>
/// S 00656740: its depot by <c>LeaveMap</c>, where its cost goods go back into the stock, <c>OnSettlerEntered</c> S 00564eb0).
/// A ship site (size 0x10) takes the navy's routine and never asks.
/// </summary>
[ModApi]
[GameRule("construction.builderFinished")]
public interface IBuilderFinishedRule
{
    /// <summary>
    /// Disposes of the finished builder (once, in its own update).
    /// </summary>
    void Finish(in BuilderFinishedQuery query);
}

/// <summary>
/// The base of a layer of <c>construction.builderFinished</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class BuilderFinishedLayer(IBuilderFinishedRule below) : StackedRule<IBuilderFinishedRule>(below), IBuilderFinishedRule
{
    /// <inheritdoc cref="IBuilderFinishedRule.Finish"/>
    public virtual void Finish(in BuilderFinishedQuery query) => Below.Finish(query);
}

/// <summary>
/// core.game's <c>construction.builderFinished</c> (<see cref="IBuilderFinishedRule"/>), the original's state 0x1b end in
/// <c>Constructor::UpdateBuildingConstruction</c> S 0065e1d0: the builder unlinked from its site and sent home.
/// </summary>
[Rule]
public sealed class OriginalBuilderFinished : IBuilderFinishedRule
{
    /// <summary>
    /// The rule without a mod set (a world built without rules).
    /// </summary>
    public static OriginalBuilderFinished Instance { get; } = new();

    public void Finish(in BuilderFinishedQuery query)
    {
        query.Village.UnlinkBuilder(query.Site, query.Builder.Id);
        query.Builder.Site = EntityId.None;
        query.Builder.StopAndSetState3();
    }
}
