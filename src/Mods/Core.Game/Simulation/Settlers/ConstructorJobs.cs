using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The builder's movies (<c>NSettlers::Constructor</c> +0x140 and +0x15c, S 0065e470): <c>GoToConstructionPlace</c> and
/// <c>ConstructBuilding</c> with its <c>Construct</c> and <c>BeNervous</c>.
/// </summary>
public sealed class BuilderMovies
{
    internal BuilderMovies(Constructor builder, VillageSystem village)
    {
        GoToConstructionPlace = new GoToConstructionPlace(builder, new MoveToStreetPosition(builder, () => MapGrid.Of(builder.WorkingPlaceCell)));
        ConstructBuilding = new ConstructBuilding(builder, village);
    }

    /// <summary>
    /// +0x140.
    /// </summary>
    public GoToConstructionPlace GoToConstructionPlace { get; }

    /// <summary>
    /// +0x15c.
    /// </summary>
    public ConstructBuilding ConstructBuilding { get; }
}

/// <summary>
/// <c>NMovie::GoToConstructionPlace</c> (ctor S 0077dcb0, <c>Start</c> S 0077dd70, <c>Update</c> S 0077dd80): a package with
/// one step, 2: the street walk to the builder's working place (the site's flag cell); finished when it is.
/// </summary>
public sealed partial class GoToConstructionPlace(SettlerCore owner, MoveToStreetPosition moveToWorkingPlace) : MoviePackage(owner)
{
    /// <inheritdoc/>
    public override bool Start() => StartStep(moveToWorkingPlace, MovieSteps.WalkToWorkingPlace);

    /// <inheritdoc/>
    public override bool Update() => CurrentStep == MovieSteps.WalkToWorkingPlace && moveToWorkingPlace.Update();
}

/// <summary>
/// <c>NMovie::ConstructBuilding</c> (<c>Start</c> S 0077d5d0, <c>Update</c> S 0077daf0; village-buildings.md §3.4,
/// settlers-jobs.md §3.9). <c>Start</c> only sets step 7, so the first decision is made in the first update. Step 7, the
/// decision (<see cref="VillageSystem.BuilderCanWork"/>): a paused site finishes the movie; work → <see cref="Construct"/>
/// (step 10), else <see cref="BeNervous"/> (step 0x0d). Step 10 finished: with both phases done the owner's
/// <c>!Building constructed</c> and the movie finishes, otherwise step 7 in the next tick. Step 0x0d finished: the decision
/// in the same update.
/// </summary>
public sealed partial class ConstructBuilding : MoviePackage
{
    readonly Constructor builder;
    readonly VillageSystem village;

    internal ConstructBuilding(Constructor builder, VillageSystem village) : base(builder)
    {
        this.builder = builder;
        this.village = village;
        Construct = new Construct(builder, village);
        BeNervous = new BeNervous(builder, village);
    }

    /// <summary>
    /// The hammering of one unit (step 10).
    /// </summary>
    public Construct Construct { get; }

    /// <summary>
    /// The idle walk without material (step 0x0d).
    /// </summary>
    public BeNervous BeNervous { get; }

    /// <inheritdoc/>
    public override bool Start()
    {
        CurrentStep = MovieSteps.Search;
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (village.ById(builder.Site) is not { } site) return true;
        switch (CurrentStep)
        {
            case MovieSteps.Work:
                if (!Construct.Update()) return false;
                if (village.FinishConstructAction(site)) return true;
                CurrentStep = MovieSteps.Search;
                return false;
            case MovieSteps.BeNervous:
                if (!BeNervous.Update()) return false;
                CurrentStep = MovieSteps.Search;
                break;
            case MovieSteps.Search:
                break;
            default:
                return false;
        }
        if (site.EffectiveConstruction.Paused) return true;
        if (village.BuilderCanWork(site)) StartStep(Construct, MovieSteps.Work);
        else StartStep(BeNervous, MovieSteps.BeNervous);
        return false;
    }
}

/// <summary>
/// <c>NMovie::Construct</c> (<c>Start</c> S 0077fe70, <c>Update</c> S 0077fb50): one unit of material built in over the four
/// construction positions (<see cref="ConstructWork"/>). The update does nothing while the builder moves; a stroke restarts
/// the hammer animation (kind 4 for <c>constructTime</c>) when it has run out; a walk goes to the fine centre of the cell one
/// step in direction 1 from the anchor plus the truncated construction position of the variant's tribe.
/// </summary>
public sealed partial class Construct : Movie
{
    readonly Constructor builder;
    readonly VillageSystem village;

    internal Construct(Constructor builder, VillageSystem village) : base(builder)
    {
        this.builder = builder;
        this.village = village;
    }

    /// <summary>
    /// The work of the unit in hand; null before the first start.
    /// </summary>
    public ConstructWork? Work { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (village.ById(builder.Site) is not { } site) return false;
        Work = village.StartConstructWork(site);
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (Owner.Movement.IsBusy || Work is null || village.ById(builder.Site) is not { } site) return false;
        var step = village.UpdateConstructWork(site, Work, Owner.Timer.RanOut);
        switch (step.Kind)
        {
            case ConstructStepKind.Stroke:
                if (step.RestartHammer) Owner.Timer.Start(ActionKinds.Work, village.GameConfig.ConstructTime);
                return false;
            case ConstructStepKind.Walk:
                Owner.Timer.Reset();
                Owner.Movement.MoveToFinePos(PositionOf(site, step.Position));
                return false;
            case ConstructStepKind.Finished:
                return true;
            default:
                return false;
        }
    }

    // the fine centre of the cell one step in direction 1 from the anchor, plus the truncated construction position i of the
    // building's variant (bp_setConstructionPosition); a missing position adds nothing
    FinePoint PositionOf(Building site, int i)
    {
        var grid = Owner.Movement.World.Grid;
        var centre = grid.CenterOf(MapGrid.Of(HexGrid.Step(site.Cell, 1)));
        if (site.Tribe?.Definition is TribeDef tribe && site.Definition.Construction.ConstructionPositions.TryGetValue(tribe, out var positions)
            && i < positions.Count)
            return new FinePoint(centre.X + (int)positions[i].X, centre.Y + (int)positions[i].Y);
        return centre;
    }
}

/// <summary>
/// <c>NMovie::BeNervous</c> (<c>Update</c> S 00778250): while the builder moves nothing; state 0, a fine walk to the fine
/// centre of its cell stepped three times in direction 5; state 1, a walk to the centre of the site's flag cell; state 2,
/// finished.
/// </summary>
public sealed partial class BeNervous : Movie
{
    readonly Constructor builder;
    readonly VillageSystem village;

    internal BeNervous(Constructor builder, VillageSystem village) : base(builder)
    {
        this.builder = builder;
        this.village = village;
    }

    /// <summary>
    /// +0x08: 0, 1, 2.
    /// </summary>
    public int State { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        State = 0;
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (Owner.Movement.IsBusy) return false;
        var grid = Owner.Movement.World.Grid;
        switch (State)
        {
            case 0:
                var p = grid.CenterOf(Owner.Movement.Cell);
                for (int i = 0; i < 3; i++) p = grid.Step(p, 5);
                Owner.Movement.MoveToFinePos(p);
                State = 1;
                return false;
            case 1:
                if (village.ById(builder.Site) is { } site && village.EntranceFlagCell(site) is { IsNone: false } flagCell)
                    Owner.Movement.MoveToCellCenter(MapGrid.Of(flagCell));
                State = 2;
                return false;
            default:
                return true;
        }
    }
}

// The builder's job (IConstructorJobs; Constructor::UpdateBuildingConstruction S 0065e1d0, read 2026-10-16) on the village.
public sealed partial class VillageSystem : IConstructorJobs
{
    /// <summary>
    /// The cell of a building's entrance flag; <see cref="MapPos.None"/> without one.
    /// </summary>
    public MapPos EntranceFlagCell(Building b) => EntranceFlagOf(b)?.Cell ?? MapPos.None;

    /// <summary>
    /// Virtual slot 11, <c>Constructor</c> S 0065e450: the cell of the site's flag.
    /// </summary>
    public MapPos SiteFlagCell(Constructor builder) => ById(builder.Site) is { } b ? EntranceFlagCell(b) : MapPos.None;

    BuilderMovies MoviesOf(Constructor builder) => builder.Movies ??= new BuilderMovies(builder, this);

    /// <summary>
    /// <c>Constructor::UpdateBuildingConstruction</c> S 0065e1d0: state 1 starts <c>GoToConstructionPlace</c> (state 4; a
    /// failed start sends the builder home); state 4 finished on the site's flag cell starts <c>ConstructBuilding</c> (0x1b),
    /// elsewhere home; state 0x1b finished unlinks the builder from the site (<c>VillageLink_UnlinkBuilder</c>) and sends it
    /// home. Ship sites (size 0x10) take the ship routine (<see cref="NavySystem.UpdateShipConstruction"/>); without the navy the
    /// builder goes home.
    /// </summary>
    public void Update(Constructor builder)
    {
        if (ById(builder.Site) is not { } site)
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
                if (builder.Cell != EntranceFlagCell(site))
                {
                    builder.StopAndSetState3();
                    return;
                }
                builder.SetStateAndStartMovie(movies.ConstructBuilding, ConstructingState);
                return;
            case ConstructingState:
                if (!movies.ConstructBuilding.Update()) return;
                UnlinkBuilder(site, builder.Id);
                builder.Site = EntityId.None;
                builder.StopAndSetState3();
                return;
        }
    }

    /// <summary>
    /// The builder's state while <c>ConstructBuilding</c> runs (0x1b).
    /// </summary>
    public const int ConstructingState = 0x1b;

    /// <summary>
    /// The size of a ship-building site (<c>SizeShip</c>, the constructor's routine test S 0065ea20).
    /// </summary>
    public static int ShipSiteSize => 0x10;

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
