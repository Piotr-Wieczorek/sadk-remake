using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The names of the construction's named pieces.
/// </summary>
[ModApi(Since = "0.4")]
public static class ConstructionNames
{
    /// <summary>
    /// The registry of what becomes of a site's builder (<see cref="IConstructionBuilder"/>).
    /// </summary>
    public const string BuilderRegistry = "constructionBuilder";

    /// <summary>
    /// What becomes of a builder when its construction is done (<see cref="CoreGameConstructionBuilder"/>).
    /// </summary>
    public const string Builder = "construction.builder";
}

/// <summary>
/// What becomes of a site's builder, registered by name (<see cref="ConstructionNames.Builder"/>). Extend it through
/// <see cref="CoreGameConstructionBuilder"/>.
/// </summary>
[ModApi(Since = "0.4")]
[Slot(ConstructionNames.BuilderRegistry, Pieces = true)]
public interface IConstructionBuilder
{
    /// <summary>
    /// The builder's <c>ConstructBuilding</c> movie ended on its site, the construction done (the end of state 0x1b of
    /// <c>Constructor::UpdateBuildingConstruction</c> S 0065e1d0; <c>Construction::Complete</c> S 0055ef00 has run): the step
    /// leaves the builder unlinked from the site (<see cref="VillageSystem.UnlinkBuilder"/> and <see cref="Constructor.Site"/>
    /// cleared), sent off or turned into something else, since a builder still linked works on. Once, in the builder's own
    /// update.
    /// </summary>
    void Finished(in ConstructionBuilderContext c);
}

/// <summary>
/// The builder a construction piece acts on, in its own update.
/// </summary>
/// <param name="Village">the village, for its operations (<see cref="VillageSystem.TakeAsWorker"/>,
/// <see cref="VillageSystem.UnlinkBuilder"/>)</param>
/// <param name="Site">the building the builder worked on: finished, or an upgrade whose work is done (the type is still the old
/// one: the upgrade's completion, <c>NVillage::Upgrade::Complete</c> S 005672c0, changes it in the village step of the next tick,
/// once the builder is unlinked)</param>
/// <param name="Builder">the builder, standing on the site's flag cell, still linked to the site</param>
[ModApi(Since = "0.4")]
public readonly record struct ConstructionBuilderContext(VillageSystem Village, Building Site, Constructor Builder)
{
    /// <summary>
    /// The world of the match.
    /// </summary>
    public World World => Village.World;
}

/// <summary>
/// The base game's construction builder, <see cref="ConstructionNames.Builder"/>: the original's end of state 0x1b in
/// <c>Constructor::UpdateBuildingConstruction</c> S 0065e1d0, the builder unlinked from its site and sent home
/// (<c>VillageLink_UnlinkBuilder</c>, <c>Settler::StopAndSetState3</c> S 00656740: its depot by <c>LeaveMap</c>, where its cost
/// goods go back into the stock, <c>OnSettlerEntered</c> S 00564eb0). A ship site (size 0x10) takes the navy's routine and never
/// asks.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the piece before
/// it (a constructor taking <see cref="IConstructionBuilder"/>) keeps the steps of the mods below it that it does not override
/// (<c>base.Finished</c> goes one mod down, at the bottom the base game's). A mod's rule of the deprecated
/// <c>construction.builderFinished</c> (<see cref="IBuilderFinishedRule"/>) is asked at the bottom in its place, so a mod
/// written for 0.3 keeps working through this version.
/// </para>
/// <para>
/// Completeness: the end of state 0x1b of S 0065e1d0 complete.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(ConstructionNames.Builder)]
public class CoreGameConstructionBuilder : StackedPiece<CoreGameConstructionBuilder, IConstructionBuilder>, IConstructionBuilder
{
    /// <summary>
    /// The base game's piece (or a mod's that replaces it).
    /// </summary>
    public CoreGameConstructionBuilder() { }

    /// <summary>
    /// A piece over the one registered before it.
    /// </summary>
    protected CoreGameConstructionBuilder(IConstructionBuilder below) : base(below) { }

    /// <summary>
    /// The one object the construction falls back on when no mod of the set registers <see cref="ConstructionNames.Builder"/>.
    /// </summary>
    internal static CoreGameConstructionBuilder Base { get; } = new();

    /// <summary>
    /// S 0065e1d0, state 0x1b finished: the builder unlinked from the site and sent home (<see cref="SendHome"/>); a mod's
    /// layer of the deprecated rule <c>construction.builderFinished</c> decides in its place.
    /// </summary>
    public virtual void Finished(in ConstructionBuilderContext c)
    {
        if (Below is { } below)
        {
            below.Finished(c);
            return;
        }
#pragma warning disable SADK0006 // the deprecated rule, asked while a mod written for 0.3 layers it
        var rule = c.Village.ConstructorJobs.BuilderFinished;
        if (rule is not OriginalBuilderFinished)
        {
            rule.Finish(new BuilderFinishedQuery(c.Site, c.Builder, c.Village));
            return;
        }
#pragma warning restore SADK0006
        SendHome(c);
    }

    /// <summary>
    /// The original's: <c>VillageLink_UnlinkBuilder</c>, the builder's site cleared, <c>Settler::StopAndSetState3</c> S 00656740.
    /// </summary>
    public static void SendHome(in ConstructionBuilderContext c)
    {
        c.Village.UnlinkBuilder(c.Site, c.Builder.Id);
        c.Builder.Site = EntityId.None;
        c.Builder.StopAndSetState3();
    }
}
