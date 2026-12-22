using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The builder's job on the village (<see cref="IConstructorJobs"/>; <c>Constructor::UpdateBuildingConstruction</c>
/// S 0065e1d0, read 2026-10-16), owned by the <see cref="VillageSystem"/>.
/// </summary>
/// <param name="village">The village: the sites, their flags and their construction work.</param>
public sealed class VillageConstructorJobs(VillageSystem village) : IConstructorJobs
{
    World World => village.World;

    /// <summary>
    /// Virtual slot 11, <c>Constructor</c> S 0065e450: the cell of the site's flag.
    /// </summary>
    public MapPos SiteFlagCell(Constructor builder) => village.ById(builder.Site) is { } b ? village.EntranceFlagCell(b) : MapPos.None;

#pragma warning disable SADK0006 // the deprecated rule, asked by the base construction builder while a mod layers it
    IBuilderFinishedRule? builderFinished;

    /// <summary>
    /// The match's deprecated <c>construction.builderFinished</c> (<see cref="IBuilderFinishedRule"/>), which the base
    /// construction builder asks in its place while a mod layers it (<see cref="CoreGameConstructionBuilder.Finished"/>); the
    /// original's (<see cref="OriginalBuilderFinished"/>) without one.
    /// </summary>
    [Obsolete(BuilderFinishedDeprecation.Message, DiagnosticId = BuilderFinishedDeprecation.DiagnosticId)]
    public IBuilderFinishedRule BuilderFinished =>
        builderFinished ??= World.Rules.TryGet<IBuilderFinishedRule>(out var r) ? r : OriginalBuilderFinished.Instance;
#pragma warning restore SADK0006

    IConstructionBuilder? builder;

    /// <summary>
    /// The match's construction builder (<see cref="ConstructionNames.Builder"/>: <see cref="CoreGameConstructionBuilder"/>, a
    /// mod's class under the name), asked when a builder's <c>ConstructBuilding</c> ends; the base game's when no mod of the
    /// set registers it.
    /// </summary>
    public IConstructionBuilder Builder => builder ??=
        World.Named.TryGet<IConstructionBuilder>(ConstructionNames.BuilderRegistry, ConstructionNames.Builder, out var b) ? b : CoreGameConstructionBuilder.Base;

    BuilderMovies MoviesOf(Constructor builder) => builder.Movies ??= new BuilderMovies(builder, village);

    // the match's placement classes (MapSystem.PlacementClasses, resolved once for the match), asked in every builder's update
    PlacementClassSet? placementClasses;

    /// <summary>
    /// <c>Constructor::UpdateBuildingConstruction</c> S 0065e1d0: state 1 starts <c>GoToConstructionPlace</c> (state 4; a
    /// failed start sends the builder home); state 4 finished on the site's flag cell starts <c>ConstructBuilding</c> (0x1b),
    /// elsewhere home; state 0x1b finished asks the construction builder (<see cref="IConstructionBuilder.Finished"/>, the
    /// piece <see cref="ConstructionNames.Builder"/>; the original's: the builder unlinked from the site,
    /// <c>VillageLink_UnlinkBuilder</c>, and sent home). Ship sites (<see cref="IPlacementClass.ShipSite"/>) take the ship routine (<see cref="NavySystem.UpdateShipConstruction"/>); without the navy the
    /// builder goes home.
    /// </summary>
    public void Update(Constructor builder)
    {
        if (village.ById(builder.Site) is not { } site)
        {
            builder.StopAndSetState3();
            return;
        }
        var movies = MoviesOf(builder);
        // the constructor's routine test S 0065ea20 (the size mask SizeShip 0x10): the site's placement class builds a ship
        if ((placementClasses ??= World.System<MapSystem>().PlacementClasses).ClassOf(site.Definition).ShipSite)
        {
            if (World.TryGetSystem<NavySystem>(out var navy)) navy.UpdateShipConstruction(builder, site, movies.GoToConstructionPlace);
            else builder.StopAndSetState3();
            return;
        }
        switch (builder.State)
        {
            case SettlerStates.Ready:
                if (!builder.SetStateAndStartMovie(movies.GoToConstructionPlace, SettlerStates.GoToWorkingPlace)) builder.StopAndSetState3();
                return;
            case SettlerStates.GoToWorkingPlace:
                if (!movies.GoToConstructionPlace.Update()) return;
                if (builder.Cell != village.EntranceFlagCell(site))
                {
                    builder.StopAndSetState3();
                    return;
                }
                builder.SetStateAndStartMovie(movies.ConstructBuilding, SettlerStates.ConstructBuilding);
                return;
            case SettlerStates.ConstructBuilding:
                if (!movies.ConstructBuilding.Update()) return;
                Builder.Finished(new ConstructionBuilderContext(village, site, builder));
                return;
        }
    }
}
