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
    /// The size of a ship-building site (<c>SizeShip</c>, the constructor's routine test S 0065ea20).
    /// </summary>
    public static int ShipSiteSize => 0x10;

    /// <summary>
    /// Virtual slot 11, <c>Constructor</c> S 0065e450: the cell of the site's flag.
    /// </summary>
    public MapPos SiteFlagCell(Constructor builder) => village.ById(builder.Site) is { } b ? village.EntranceFlagCell(b) : MapPos.None;

    BuilderMovies MoviesOf(Constructor builder) => builder.Movies ??= new BuilderMovies(builder, village);

    /// <summary>
    /// <c>Constructor::UpdateBuildingConstruction</c> S 0065e1d0: state 1 starts <c>GoToConstructionPlace</c> (state 4; a
    /// failed start sends the builder home); state 4 finished on the site's flag cell starts <c>ConstructBuilding</c> (0x1b),
    /// elsewhere home; state 0x1b finished unlinks the builder from the site (<c>VillageLink_UnlinkBuilder</c>) and sends it
    /// home. Ship sites (size 0x10) take the ship routine (<see cref="NavySystem.UpdateShipConstruction"/>); without the navy the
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
        if (site.Definition.Size == ShipSiteSize)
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
                village.UnlinkBuilder(site, builder.Id);
                builder.Site = EntityId.None;
                builder.StopAndSetState3();
                return;
        }
    }

    /// <summary>
    /// The movies of <c>Constructor::Store</c> in its order: <c>GoToConstructionPlace</c> (its step), <c>ConstructBuilding</c>
    /// (its step, the construct work's phase, strokes and work per stroke, the nervous state), <c>ConstructShip</c>
    /// (<see cref="NavySystem.WriteShipMovie"/>).
    /// </summary>
    public void WriteMovies(Constructor builder, ChecksumWriter w)
    {
        var m = builder.Movies;
        w.Int32(m?.GoToConstructionPlace.CurrentStep ?? 0);
        w.Int32(m?.ConstructBuilding.CurrentStep ?? 0);
        var work = m?.ConstructBuilding.Construct.Work;
        w.Int32(work?.Phase ?? 0);
        w.Int32(work?.StrokesLeft ?? 0);
        w.Single(work?.WorkPerStroke ?? 0f);
        w.Int32(m?.ConstructBuilding.BeNervous.State ?? 0);
        if (World.TryGetSystem<NavySystem>(out var navy)) navy.WriteShipMovie(builder, w);
    }
}
