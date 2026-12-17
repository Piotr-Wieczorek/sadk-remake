using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.LivingMap;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The match's feeds of the renderer (renderer.md §10.1, §14, §15.2; sim-boundary.md §6.2): the map objects, buildings and
/// streets from the world's entity events, the living map (growing and disappearing deposits, the animals), the world's map
/// changes to the shown map, the settlers, ships and goods of the character and item layers, and the scene's effect callbacks
/// (particles.md §3.13). Each tick record reaches them in one fixed order (<see cref="Apply"/>).
/// </summary>
public sealed class WorldFeeds : IDisposable
{
    readonly Streets.SimulationStreets streets = new();
    // the living map's presentation: growing and disappearing deposits, the animals
    readonly AnimalFeed animals = new();
    DepositGrowth? growth;
    MapChangeRelay? mapChanges;
    RouteBuoyFires? buoyFires;
    EntrancePasses? doors;
    SettlerFeed? settlers;
    ShipFeed? ships;
    Goods.GoodsFeed? goods;
    // the scene's effect callbacks: sacrifice movies, strikes, building buffs (particles.md §3.13)
    Particles.SceneEffects? effects;
    // the carriers' boats placed after the characters' frame (CarrierBoats.Frame)
    Action? boatFrames;
    MapRenderer? renderer;
    MapData? map;
    float tickSeconds;

    /// <param name="palette">the players' colours by colour index (the buildings' flags)</param>
    public WorldFeeds(Func<int, Color> palette) => Buildings = new SimulationBuildings(palette);

    /// <summary>
    /// The map objects from the world's entity events (also what the shown map's object layer is made from).
    /// </summary>
    public SimulationObjects Objects { get; } = new();

    public SimulationBuildings Buildings { get; }

    /// <summary>
    /// The ships' feed (their points on the ground for the ship pick); null without a character layer.
    /// </summary>
    public ShipFeed? Ships => ships;

    /// <summary>
    /// Wires the feeds to the shown map's layers ("Finalizing world", <c>NLogic::System::PostLoad</c> S 005273d0).
    /// </summary>
    public void Install(MatchContext c) => Install(new FeedTarget(c.Render, c.Renderer, c.Map, c.World, () => c.Host.Clock, c.TickSeconds));

    /// <summary>
    /// Wires the feeds to a shown map's layers outside a match (the map editor's world, which runs no tick): what they draw into
    /// and read from (<see cref="FeedTarget"/>).
    /// </summary>
    public void Install(FeedTarget c)
    {
        renderer = c.Renderer;
        map = c.Map;
        tickSeconds = c.TickSeconds;
        var rc = c.Render;
        var clock = c.Clock;
        var shown = c.World;
        // the world's map changes reach the shown map and its layers (renderer.md §10.1, §15.2)
        mapChanges = new MapChangeRelay(renderer, shown.Map!);
        // the sea route buoys' fire (RouteBuoy::Tick S 006dbd10)
        if (renderer.Layer<ObjectLayer>() is { } buoyObjects)
            buoyFires = new RouteBuoyFires(renderer.Services.Get<Particles.IParticles>(), buoyObjects, map.Geometry,
                renderer.Services.Get<FogOfWar.IFogOfWar>());
        if (renderer.Layer<BuildingLayer>() is { } layer)
        {
            layer.Source = Buildings;
            // the doors run on the logic clock (timeInfo[0]), and the settlers passing the entrances open them (S 006c7510)
            layer.LogicTime = () => clock().NextTickTime;
        }
        if (renderer.Services.Get<IBuildingEntrances>() is { } entrances) doors = new EntrancePasses { Buildings = entrances };
        if (renderer.Layer<Streets.StreetLayer>() is { } streetLayer) streetLayer.Source = streets;
        growth = new DepositGrowth(MapObjectVisuals.Of(rc));
        // a tree's fall sound at the tree (TreeInstance::StartFalling S 006dd050)
        var treeSounds = Audio.WorldSounds.Of(rc);
        growth.FallStarted += (_, tree) => treeSounds.TreeFalls(tree);
        if (renderer.Layer<CharacterLayer>() is { } characters) FeedCharacters(c, characters, growth);
        // the goods at flags, in hands and on sites (renderer.md §14); a held good picks the settler's clips
        if (renderer.Layer<Goods.ItemLayer>() is { } items)
        {
            var feed = goods = new Goods.GoodsFeed(items, map.Geometry);
            items.HeldChanged += (id, good) => settlers?.Hold(id, good, feed.Tick);
            // a settler's own tool or weapon, drawn at its link bone and a selection key when items.xml draws it
            // (InitAttachedItem S 006c7850, ItemTypes_HasTypeForGood S 0069c660)
            if (settlers is not null)
            {
                settlers.DrawsItem = good => items.Settings?.TypeOf(good) is not null;
                settlers.Tools = renderer.Services.Get<IAttachedItems>();
            }
            // a carrier turns to the stack he puts a good on or takes it from (CCharacter +0x98, S 006909f0)
            items.DirectionHanded += (id, angle) => settlers?.Face(id, angle, feed.Tick);
        }
    }

    // the settlers' and ships' feeds of the character layer, with what the other render logics read of the world
    void FeedCharacters(FeedTarget c, CharacterLayer characters, DepositGrowth deposits)
    {
        var clock = c.Clock;
        var shown = c.World;
        var renderer = c.Renderer;
        var map = c.Map;
        characters.Clock = () =>
        {
            var now = clock();
            return new CharacterClock(now.Tick, now.Alpha(true), now.TickInterval);
        };
        // g_AnimTimeScale also slows the start of a tree's fall (TreeInstance::StartFalling S 006dd050)
        if (characters.Library is { } animLibrary) deposits.AnimSpeed = animLibrary.GlobalSpeed;
        var feed = settlers = new SettlerFeed(characters, map.Geometry) { Doors = doors };
        // a worker's work drives its workplace's animations while it is not away from it, and turns its figure to the work
        // (CharacterWorker::Update S 006c8ab0 reads the logic worker: Worker::IsAwayFromWorkplace S 0065cd70, the speed
        // factor, the work's target)
        if (shown.View<ISettlerWorkView>() is { } work)
        {
            feed.WorkTarget = id => work.WorkTarget(new EntityId(id));
            feed.WorkObjectOf = id => work.WorkDeposit(new EntityId(id)) is { IsValid: true } deposit ? deposit.Value : null;
            if (shown.View<IWorkBehaviourView>() is { } behaviours) feed.WorksAtDeposit = type => behaviours.TraitsOf(type).WorksAtDeposit;
            // the felled trees fall on the map objects layer (CharacterWorker::UpdateFellingObject S 006c87d0)
            if (renderer.Layer<ObjectLayer>() is { } workObjects) feed.WorkObjects = new DepositWorkObjects(deposits, workObjects, map);
            // what the other render logics face (CharacterConstructor::Update S 006c8480, CharacterSettler::Update S 006c7640)
            feed.SiteTarget = id => work.SiteTarget(new EntityId(id));
            feed.ShipTarget = id => work.ShipRideTarget(new EntityId(id));
            feed.LookAt = id => shown.TryGet<ISettlerView>(new EntityId(id), out var view) ? view.LookAt : null;
            feed.FightTarget = id => WorkTargets.OpponentOf(shown, id);
            feed.WorldTick = () => shown.Tick;
            // the SettlerSpeed effect (CharacterMovement::UpdateLogic S 006c4f40) and the water streets' boats
            // (CharacterCarrier::Update S 006c9250: the carrier's street, the logic cell's water bit)
            feed.SpeedRaised = id => work.SpeedRaised(new EntityId(id));
            var boats = feed.Boats = new CarrierBoats(characters, feed.Evasion, map.Geometry)
            {
                Items = renderer.Services.Get<IPlacedItems>(),
                Particles = renderer.Services.Get<Particles.IParticles>(),
                CarrierStreet = id => work.CarrierStreet(new EntityId(id)) is { IsValid: true } street ? street.Value : -1,
                WaterCell = cell => shown.Map is { } waterMap && waterMap.InMap(cell)
                                    && (waterMap.GridStates[cell.Y * waterMap.Width + cell.X] & GridBits.Water) != 0,
            };
            boatFrames = () => boats.Frame(id => characters.Get(id) is { Moving: true });
            characters.Framed += boatFrames;
            // the route splines of the walks (CharacterMovement::SetPath S 006c5160, StepAlongSpline S 006c4d90): the street
            // in object layer 2 of a cell and the logic path
            feed.Evasion.Paths = id => work.RouteOf(new EntityId(id)) is { } route ? new WalkPath(route.Cells, route.Index) : null;
            feed.Evasion.StreetAt = cell => shown.Map is { } streetMap && cell.X >= 0 && cell.Y >= 0 && cell.X < streetMap.Width
                                            && cell.Y < streetMap.Height && streetMap.ObjectAt(cell, CellLayer.Street) is { IsValid: true } street
                ? street.Value : -1;
            // the inside flag of a soldier (CharacterSoldier::UpdateAttachedItem S 006c7b50 → Soldier::IsPresentInBuilding)
            if (doors is not null)
                doors.SoldierInBuilding = id => shown.TryGet<ISoldierView>(new EntityId(id), out var soldier) && soldier.PresentInBuilding;
            if (renderer.Services.Get<IWorkplaceAnimations>() is { } workplaces)
            {
                feed.Workplaces = workplaces;
                feed.WorkplaceAnimSpeed = id => work.WorkAnimSpeed(new EntityId(id));
            }
        }
        // the street evasion resolves only the streets in view (CCharacterMgr::Update S 00692a30)
        var frustum = new Sadk.Presentation.Rendering.FrustumPlanes();
        feed.Evasion.Frustum = () => frustum.Read(renderer.Camera);
        if (renderer.Layer<Streets.StreetLayer>() is { } evasionStreets)
            feed.Evasion.StreetBounds = id => evasionStreets.Node(id) is { } n ? n.GlobalTransform * n.GetAabb() : null;
        // the frames of the ships on the slipway stand beside the hulls (ShipMgr::RenderVisibleShips S 00697e70); the swell
        // phases go on from the process's last ship, as the original's global S 0088d9b0 does
        ships = new ShipFeed(characters, map.Geometry,
            characters.Root is { } shipRoot && characters.Library is { } shipLibrary ? new ShipFrames(shipLibrary, shipRoot) : null,
            ShipSwell.Process);
    }

    /// <summary>
    /// The scene's effect callbacks (particles.md §3.13), after the feeds: the characters and buildings the effects are placed on
    /// exist when a record reaches them.
    /// </summary>
    public void InstallEffects(MatchContext c) => effects = new Particles.SceneEffects(c.Renderer, c.Geometry, c.Local, c.TickSeconds);

    /// <summary>
    /// A record's map changes, first of all, so the entity events of the records see the new ground; the build's record is in
    /// the shown map already.
    /// </summary>
    public void NoteMapChanges(TickRecord record)
    {
        if (record.Tick < 0 || mapChanges is not { } relay) return;
        foreach (var e in record.Events.Span)
            if (e is MapChanged mc) relay.Note(mc);
        relay.NotePatches(record.Grids.Span);
    }

    /// <summary>
    /// A record's events to the feeds, in the original's order: each event to the map objects, buildings, streets, deposits
    /// and animals; the buildings' door paths; the map renderer's logic tick before the characters' (<c>Scene::SyncLogicTick</c>
    /// S 00680550 → <c>CMapRenderer::SyncLogicTick</c> S 006882c0: the buildings, then the map objects with the trees); the
    /// doors, settlers, ships and goods; the effects last.
    /// </summary>
    public void Apply(TickRecord record, IWorldView world)
    {
        if (renderer is null || map is null) return;
        var characters = renderer.Layer<CharacterLayer>();
        foreach (var e in record.Events.Span)
        {
            using (FrameProfile.Time("feeds.objects"))
            {
                Objects.Apply(e);
                buoyFires?.Apply(e);
            }
            using (FrameProfile.Time("feeds.buildings")) Buildings.Apply(e);
            using (FrameProfile.Time("feeds.streets")) streets.Apply(e);
            using (FrameProfile.Time("feeds.growth")) growth?.Apply(e);
            using (FrameProfile.Time("feeds.animals"))
                if (characters is not null) animals.Apply(e, record.Tick, characters, map.Geometry);
        }
        // the buildings' door paths, once their entrance flags are there
        using (FrameProfile.Time("feeds.streetsSettle")) streets.Settle(world);
        using (FrameProfile.Time("feeds.buildingsLogicTick"))
            if (record.Tick >= 0 && tickSeconds > 0) renderer.Layer<BuildingLayer>()?.LogicTick(tickSeconds);
        if (record.Tick >= 0 && tickSeconds > 0) growth?.Tick(1f / tickSeconds);
        using (FrameProfile.Time("feeds.doors")) doors?.Apply(record);
        using (FrameProfile.Time("feeds.settlers")) settlers?.Apply(record);
        using (FrameProfile.Time("feeds.ships")) ships?.Apply(record, world);
        using (FrameProfile.Time("feeds.goods")) goods?.Apply(record);
        // after the feeds: the characters and buildings the effects are placed on exist
        using (FrameProfile.Time("feeds.effects")) effects?.Apply(record, world);
    }

    /// <summary>
    /// After a frame's ticks: the map changes noted reach the shown map's layers.
    /// </summary>
    public void Flush() => mapChanges?.Flush();

    /// <summary>
    /// After a frame's ticks: the state the scene samples per tick (sim-boundary.md §6.2).
    /// </summary>
    public void Sample(IWorldView world)
    {
        if (renderer is null || map is null) return;
        using (FrameProfile.Time("sample.growth"))
            if (renderer.Layer<ObjectLayer>() is { } layer) growth?.Update(world, layer, map);
        using (FrameProfile.Time("sample.animals"))
            if (renderer.Layer<CharacterLayer>() is { } characters) animals.Sample(world, characters, map.Geometry);
        using (FrameProfile.Time("sample.goods")) goods?.Sample(world);
        using (FrameProfile.Time("sample.buildings")) Buildings.Sample(world);
        using (FrameProfile.Time("sample.buoys")) buoyFires?.Sample(world);
    }

    /// <summary>
    /// A frame: the hulls on the slipway rise within the tick, as the poses move (<c>Ship::UpdateVisuals</c> S 006a5cc0).
    /// </summary>
    public void Frame()
    {
        if (ships is not null && renderer?.Layer<CharacterLayer>()?.Clock?.Invoke() is { } shipClock) ships.Frame(shipClock.Tick, shipClock.Alpha);
    }

    /// <summary>
    /// The feeds' counts for the build's report.
    /// </summary>
    public string Report() =>
        $"map objects from the simulation: {Objects.Count}, buildings: {Buildings.Count}, animals: {animals.Count}, " +
        $"growing deposits: {growth?.Count ?? 0}, felled: {growth?.Felled ?? 0}";

    /// <summary>
    /// The layers lose their sources and the animals go (the match closes).
    /// </summary>
    public void Dispose()
    {
        if (renderer?.Layer<BuildingLayer>() is { } layer) layer.Source = null;
        if (renderer?.Layer<Streets.StreetLayer>() is { } streetLayer) streetLayer.Source = null;
        if (renderer?.Layer<CharacterLayer>() is { } characters) characters.Framed -= boatFrames;
        boatFrames = null;
        animals.Clear();
    }
}

/// <summary>
/// What the world's feeds (<see cref="WorldFeeds"/>) draw into and read from: the render context, the map renderer and its shown
/// map, the world's read-only views, the clock the characters and the buildings' doors run on, and the tick's length. A match
/// gives its own (<see cref="WorldFeeds.Install(MatchContext)"/>); the map editor gives its world, which runs no tick, and a
/// clock of its own.
/// </summary>
public sealed record FeedTarget(RenderContext Render, MapRenderer Renderer, MapData Map, IWorldView World, Func<SimClock> Clock,
    float TickSeconds);
