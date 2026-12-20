using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Sacrifices;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

public sealed partial class SettlerSystem
{
    WalkWorld? walk;
    GameConfigDef? config;
    Adapter? adapter;

    // the first system in tick order that implements a side serves it, as the world finds its INewPlayerHandlers
    void ResolveServices()
    {
        var systems = World.Systems;
        Homes = systems.OfType<ISettlerHomes>().FirstOrDefault();
        BuildingsOfVillage = systems.OfType<ISettlerBuildings>().FirstOrDefault();
        Streets = systems.OfType<ISettlerStreets>().FirstOrDefault();
        Transport = systems.OfType<ISettlerTransport>().FirstOrDefault();
        WorkerJobs = systems.OfType<IWorkerJobs>().FirstOrDefault();
        Workplaces = systems.OfType<ISettlerWorkplaces>().FirstOrDefault();
        CarrierJobs = systems.OfType<ICarrierJobs>().FirstOrDefault();
        ConstructorJobs = systems.OfType<IConstructorJobs>().FirstOrDefault();
        SpecialistJobs = systems.OfType<ISpecialistJobs>().FirstOrDefault();
        SoldierJobs = systems.OfType<ISoldierJobs>().FirstOrDefault();
        Ships = systems.OfType<ISettlerShips>().FirstOrDefault();
        SacrificeSys = systems.OfType<SacrificeSystem>().FirstOrDefault();
    }

    /// <summary>
    /// Going home: the village's home lists (<see cref="ISettlerHomes"/>); null = no homes.
    /// </summary>
    public ISettlerHomes? Homes { get; private set; }

    /// <summary>
    /// What a settler going home does when it finds none, and after each stray walk: the named piece <c>settlers.noHome</c>
    /// (<see cref="HomelessSettler"/>, a mod's class under the name), the base game's when no mod of the set registers it.
    /// </summary>
    [Sadk.Engine.ModApi]
    public IHomelessSettler Homeless => homeless ??=
        World.Named.TryGet<IHomelessSettler>(SettlerNames.NoHomeRegistry, SettlerNames.NoHome, out var h) ? h : HomelessSettler.Base;

    IHomelessSettler? homeless;

    RuleSlot<ISettlerHomeRule>? homeRule;

    /// <summary>
    /// A settler's home searched at one of the settler code's places (<c>settlers.home</c>, <see cref="ISettlerHomeRule"/>): the
    /// village's <see cref="ISettlerHomes.FindNearest"/> unless a mod layers the rule; none without homes.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public HomeBuilding FindHome(Settler settler, HomeSearchSite site, MapPos from, int maxDistance, HomeSearch mode)
    {
        if (Homes is not { } homes) return HomeBuilding.None;
        var list = settler.HomeListOf;
        var rule = homeRule ??= World.Rules.Slot<ISettlerHomeRule>();
        if (rule.IsBase) return homes.FindNearest(settler.Player, from, list, maxDistance, mode);
        var answer = rule.Top.Find(new SettlerHomeQuery(settler, site, from, list, maxDistance, mode, homes));
        if (!answer.Found) return HomeBuilding.None;
        var home = homes.Resolve(answer.Id);
        if (!home.Found)
            throw new InvalidOperationException($"settlers.home answered {answer.Id} for {settler} ({site}): no building the homes resolve");
        return home;
    }

    /// <summary>
    /// The village's building flags and doors (<see cref="ISettlerBuildings"/>).
    /// </summary>
    public ISettlerBuildings? BuildingsOfVillage { get; private set; }

    /// <summary>
    /// The street net (<see cref="ISettlerStreets"/>).
    /// </summary>
    public ISettlerStreets? Streets { get; private set; }

    /// <summary>
    /// The transport (<see cref="ISettlerTransport"/>).
    /// </summary>
    public ISettlerTransport? Transport { get; private set; }

    public IWorkerJobs? WorkerJobs { get; private set; }

    /// <summary>
    /// The village's links of workers and builders (<see cref="ISettlerWorkplaces"/>).
    /// </summary>
    public ISettlerWorkplaces? Workplaces { get; private set; }
    public ICarrierJobs? CarrierJobs { get; private set; }
    public IConstructorJobs? ConstructorJobs { get; private set; }
    public ISpecialistJobs? SpecialistJobs { get; private set; }
    public ISoldierJobs? SoldierJobs { get; private set; }

    /// <summary>
    /// The navy's builder links (<see cref="ISettlerShips"/>); null without a navy.
    /// </summary>
    public ISettlerShips? Ships { get; private set; }

    /// <summary>
    /// The flag queue of the street net, null without one.
    /// </summary>
    public IFlagQueue? FlagQueue => Streets?.FlagQueue;

    /// <summary>
    /// The game configuration of the registry (<c>GameConfig</c>); its constructor defaults (S 00555780) without one.
    /// </summary>
    public GameConfigDef Config => config ??= World.Config<GameConfigDef>(BaseKinds.GameConfigKey) ?? new GameConfigDef();

    /// <summary>
    /// <c>cfg_setSettlerSkeletonDoodad</c>; null when the data names none (the original's −1).
    /// </summary>
    public RegistryEntry? SkeletonDoodad => Config.SettlerSkeletonDoodad?.Entry;

    /// <summary>
    /// The walking services of the world's map: the grid and terrain (<see cref="MapSystem.Grid"/>) and the free path search
    /// over the world's generator; made at the first walk, when the map is there.
    /// </summary>
    public WalkWorld Walk
    {
        get
        {
            if (walk is not null) return walk;
            var map = World.System<MapSystem>();
            var grid = map.Grid;
            return walk = new WalkWorld(grid, grid, new FreePathFinder(grid, grid, Kernels, World.Random, map.SearchNodes));
        }
    }

    Adapter Kernels => adapter ??= new Adapter(this);

    /// <summary>
    /// The owner's flags as the leave movie asks for them.
    /// </summary>
    public IFlagWorld Flags => Kernels;

    /// <summary>
    /// Buildings at cells as the enter movie asks for them.
    /// </summary>
    public IBuildingWorld Buildings => Kernels;

    /// <summary>
    /// The street-route provider of a player's settlers: the street net's, or one without streets.
    /// </summary>
    internal IStreetNetwork StreetsOf(int player) => Streets?.StreetsOf(player) ?? new NoStreets(World.System<MapSystem>());

    /// <summary>
    /// The base speed of a settler, asked at every step start: <c>cfg SettlerSpeed</c> times the owner's sacrifice factor of
    /// its kind (<c>SacrificeModifierQuery::GetScaledValueForUnitKind</c> S 00663310: <c>effective[1]</c> carriers,
    /// <c>effective[8]</c> soldiers, 1.0 the others; <see cref="SacrificeSystem.SettlerSpeedFactor"/>), in float32. Without the
    /// sacrifice system the factor is 1.0.
    /// </summary>
    internal Func<float> SpeedOf(RegistryEntry profession, int player)
    {
        var type = (profession.Definition as GoodDef)?.SettlerType ?? SettlerType.None;
        return () => Config.SettlerSpeed * (SacrificeSys?.SettlerSpeedFactor(player, type) ?? 1f);
    }

    SacrificeSystem? SacrificeSys { get; set; }

    IStepSpeedRule? stepSpeed;

    /// <summary>
    /// The match's <c>movement.stepSpeed</c> (<see cref="IStepSpeedRule"/>).
    /// </summary>
    public IStepSpeedRule StepSpeedRule => stepSpeed ??= World.Rules.TryGet<IStepSpeedRule>(out var r) ? r : new OriginalStepSpeed();

    bool? kindsChangeSpeed;

    // a street kind of the world has a speed factor other than 1 (Net.StreetKindSet.ChangesSpeed)
    bool KindsChangeSpeed => kindsChangeSpeed ??= World.TryGetSystem<Net.StreetNetSystem>(out var net) && net.StreetKinds.ChangesSpeed;

    /// <summary>
    /// A settler's step-speed question for his movement (<see cref="Kernels.Movement.StepSpeed"/>): for a street carrier on a
    /// cell of his street, the speed times the factor of that street's kind (<see cref="Net.StreetKind.SpeedFactor"/>, float32;
    /// 1 for the base game's kinds); then the match's <c>movement.stepSpeed</c> asked with his owner, tribe, kind and profession
    /// and that street's type.
    /// </summary>
    internal Kernels.Movement.StepSpeedAdjust StepSpeedOf(Settler s)
    {
        var type = (s.Profession.Definition as GoodDef)?.SettlerType ?? SettlerType.None;
        return (fine, factor, speed) =>
        {
            // core.game's rule unlayered answers the two it is given (OriginalStepSpeed) and the base game's street kinds keep the
            // speed: no query to build, no street to find
            bool original = StepSpeedRule is OriginalStepSpeed;
            if (original && !KindsChangeSpeed) return (factor, speed);
            var own = OwnStreetOf(s);
            if (own is not null && KindsChangeSpeed) speed *= own.StreetKind.SpeedFactor;
            if (original) return (factor, speed);
            var tribe = PlayerTable.IsSlot(s.Player) ? World.System<PlayerTable>()[s.Player].TribeDef : null;
            var answer = StepSpeedRule.Step(new StepSpeedQuery(s.Player, tribe, type, s.Profession, fine, factor, speed, own?.Traffic.Type));
            return (answer.SlopeFactor, answer.Speed);
        };
    }

    // a street carrier's own street while he stands on one of its cells
    Net.Street? OwnStreetOf(Settler s) =>
        s is Carrier { Street.IsValid: true } c && World.TryGetSystem<Net.StreetNetSystem>(out var net) && net.FindStreet(c.Street) is { } street
        && street.ContainsCell(c.Cell) ? street : null;

    internal void Emit(SimEvent e) => World.Emit(e);

    // what the kernels ask: the map's object layers 0 (flags) and 1 (buildings on their anchors), and the services
    sealed class Adapter(SettlerSystem system) : IBuildingFlagLookup, IFlagWorld, IBuildingWorld
    {
        long At(GridCell c, EntityKind kind)
        {
            var map = system.World.System<MapSystem>();
            var p = MapGrid.Of(c);
            return map.InMap(p) ? map.ObjectAt(p, kind).Value : -1;
        }

        public long BuildingAt(GridCell c) => At(c, EntityKind.Building);

        public long FlagAt(GridCell c) => At(c, EntityKind.Flag);

        public long FlagOfBuilding(long building) => system.BuildingsOfVillage?.FlagOfBuilding(new EntityId(building)).Value ?? -1;

        public long OwnFlagAt(SettlerCore settler, GridCell cell) =>
            system.Streets?.OwnFlagAt(settler.Player, MapGrid.Of(cell)).Value ?? -1;

        public int EntranceDirection(long building) => system.BuildingsOfVillage?.EntranceDirection(new EntityId(building)) ?? -1;

        public void OnEnteredBuilding(SettlerCore settler, long building) => ((Settler)settler).OnEnteredBuilding(new EntityId(building));
    }

    // a player without a street net: no route plans, the map's street bit, no flags
    sealed class NoStreets(MapSystem map) : IStreetNetwork
    {
        public StreetRoutePlan Plan(GridCell from, GridCell to, long currentStreet) => StreetRoutePlan.None;

        public bool ComputeLeg(GridCell from, GridCell waypoint, long currentStreet, List<GridCell> cells) => false;

        public bool HasStreetBit(GridCell c) => map.InMap(MapGrid.Of(c)) && map.HasBits(MapGrid.Of(c), GridBits.Street);

        public bool HasOwnFlag(GridCell c) => false;
    }
}
