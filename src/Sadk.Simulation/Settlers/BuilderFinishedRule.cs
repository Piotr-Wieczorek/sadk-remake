using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The deprecation of the rule <c>construction.builderFinished</c> (0.4.0): the acting half of a rule belongs to a piece, so
/// what becomes of a finished builder is the piece <see cref="ConstructionNames.Builder"/> (<see cref="CoreGameConstructionBuilder"/>).
/// A mod's layer of the rule is still asked, at the bottom of the piece's stack, through this version.
/// </summary>
[ModApi(Since = "0.4")]
public static class BuilderFinishedDeprecation
{
    /// <summary>
    /// The compiler diagnostic of the deprecated rule (<c>docs/development.md</c> "Versions").
    /// </summary>
    public const string DiagnosticId = "SADK0006";

    /// <summary>
    /// The message of the deprecated rule's types.
    /// </summary>
    public const string Message = "use the piece construction.builder (CoreGameConstructionBuilder, override Finished); the rule construction.builderFinished stops working in a future version";
}

/// <summary>
/// What <see cref="IBuilderFinishedRule"/> is asked: a builder whose <c>ConstructBuilding</c> movie has ended on its site,
/// the construction done (<c>Construction::Complete</c> S 0055ef00 has run; the site is still linked to the builder).
/// Deprecated: <see cref="ConstructionBuilderContext"/>.
/// </summary>
/// <param name="Site">the building the builder worked on: finished, or an upgrade whose work is done (the type is still the old
/// one: the upgrade's completion, <c>NVillage::Upgrade::Complete</c> S 005672c0, changes it in the village step of the next tick,
/// once the builder is unlinked)</param>
/// <param name="Builder">the builder, standing on the site's flag cell, still linked to the site</param>
/// <param name="Village">the village, for its operations (<see cref="VillageSystem.TakeAsWorker"/>,
/// <see cref="VillageSystem.UnlinkBuilder"/>)</param>
[ModApi]
[Obsolete(BuilderFinishedDeprecation.Message, DiagnosticId = BuilderFinishedDeprecation.DiagnosticId)]
public readonly record struct BuilderFinishedQuery(Building Site, Constructor Builder, VillageSystem Village);

/// <summary>
/// <c>construction.builderFinished</c>: what becomes of a builder when its construction is done (the end of state 0x1b of
/// <c>Constructor::UpdateBuildingConstruction</c> S 0065e1d0). The rule acts: it must leave the builder unlinked from the site
/// (<see cref="VillageSystem.UnlinkBuilder"/> and <see cref="Constructor.Site"/> cleared), sent off or turned into something
/// else, since a builder still linked works on. The base game's (core.game, <see cref="OriginalBuilderFinished"/>): the
/// original's, the builder unlinked and sent home (<c>VillageLink_UnlinkBuilder</c>, <c>Settler::StopAndSetState3</c>
/// S 00656740: its depot by <c>LeaveMap</c>, where its cost goods go back into the stock, <c>OnSettlerEntered</c> S 00564eb0).
/// A ship site (size 0x10) takes the navy's routine and never asks. Deprecated in 0.4.0: the construction asks the piece
/// <see cref="ConstructionNames.Builder"/> (<see cref="IConstructionBuilder.Finished"/>), whose base asks this rule in its place
/// while a mod layers it.
/// </summary>
[ModApi]
[Obsolete(BuilderFinishedDeprecation.Message, DiagnosticId = BuilderFinishedDeprecation.DiagnosticId)]
[Slot("construction.builderFinished")]
public interface IBuilderFinishedRule
{
    /// <summary>
    /// Disposes of the finished builder (once, in its own update).
    /// </summary>
    void Finish(in BuilderFinishedQuery query);
}

/// <summary>
/// core.game's <c>construction.builderFinished</c> (<see cref="IBuilderFinishedRule"/>), the original's state 0x1b end in
/// <c>Constructor::UpdateBuildingConstruction</c> S 0065e1d0: the builder unlinked from its site and sent home
/// (<see cref="CoreGameConstructionBuilder.SendHome"/>).
/// </summary>
[Obsolete(BuilderFinishedDeprecation.Message, DiagnosticId = BuilderFinishedDeprecation.DiagnosticId)]
[SlotImplementation]
public sealed class OriginalBuilderFinished : IBuilderFinishedRule
{
    /// <summary>
    /// The rule without a mod set (a world built without rules).
    /// </summary>
    public static OriginalBuilderFinished Instance { get; } = new();

    public void Finish(in BuilderFinishedQuery query) =>
        CoreGameConstructionBuilder.SendHome(new ConstructionBuilderContext(query.Village, query.Site, query.Builder));
}
