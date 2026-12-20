using System.Diagnostics;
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
/// (particles.md §3.13). Each tick record reaches them in one fixed order (<see cref="Apply"/>), and the records are all
/// they draw from: no feed reads the world's entities (docs/remake/sim-boundary.md §4.4, pattern 3); the grids come from the
/// grid mirror the records' patches keep.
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
    // the world stands still (FeedTarget.Standing)
    bool standing;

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
    public void Install(MatchContext c) => Install(new FeedTarget(c.Render, c.Renderer, c.Map, () => c.Grids, () => c.Host.Clock, c.TickSeconds)
    {
        DepositRemovalTicks = FeedTarget.RemovalTicksOf(c.Registry),
    });

    /// <summary>
    /// Wires the feeds to a shown map's layers outside a match (the map editor's world, which runs no tick): what they draw into
    /// and read from (<see cref="FeedTarget"/>).
    /// </summary>
    public void Install(FeedTarget c)
    {
        renderer = c.Renderer;
        map = c.Map;
        tickSeconds = c.TickSeconds;
        standing = c.Standing;
        Buildings.Standing = standing;
        var rc = c.Render;
        var clock = c.Clock;
        // the world's map changes reach the shown map and its layers (renderer.md §10.1, §15.2)
        mapChanges = new MapChangeRelay(renderer, c.Grids()!);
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
        growth = new DepositGrowth(MapObjectVisuals.Of(rc)) { RemovalTicks = c.DepositRemovalTicks };
        // a tree's fall sound at the tree (TreeInstance::StartFalling S 006dd050)
        var treeSounds = Audio.WorldSounds.Of(rc);
        growth.FallStarted += (_, tree) => treeSounds.TreeFalls(tree);
        if (renderer.Layer<CharacterLayer>() is { } characters) FeedCharacters(c, characters, growth);
        // the goods at flags, in hands and on sites (renderer.md §14); a held good picks the settler's clips
        if (renderer.Layer<Goods.ItemLayer>() is { } items)
        {
            var feed = goods = new Goods.GoodsFeed(items, map.Geometry) { Standing = standing };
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
        var grids = c.Grids;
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
        // what the render logics read of the logic settlers (the work, the site, the ship, the look-at cell, the opponent, the
        // work animation's speed, the carrier's street, the speed effect, the soldier's presence, the route) comes with the tick
        // records (SettlerRenderInputsChanged, the motion samples, SettlerPathChanged); what is wired here is the presentation's
        // own: the felled trees on the map objects layer (CharacterWorker::UpdateFellingObject S 006c87d0)
        if (renderer.Layer<ObjectLayer>() is { } workObjects) feed.WorkObjects = new DepositWorkObjects(deposits, workObjects, map);
        // the water streets' boats (CharacterCarrier::Update S 006c9250: the carrier's street, the logic cell's water bit, read
        // from the grid mirror the records' patches keep, sim-boundary.md §4.4)
        var boats = feed.Boats = new CarrierBoats(characters, feed.Evasion, map.Geometry)
        {
            Items = renderer.Services.Get<IPlacedItems>(),
            Particles = renderer.Services.Get<Particles.IParticles>(),
            Grids = grids,
        };
        boatFrames = () => boats.Frame(id => characters.Get(id) is { Moving: true });
        characters.Framed += boatFrames;
        // the route splines of the street walks (CharacterMovement::SetPath S 006c5160): the street in a cell's object layer of its kind,
        // from the grid mirror
        feed.Evasion.StreetAt = cell => grids() is { } streetMap && cell.X >= 0 && cell.Y >= 0 && cell.X < streetMap.Width
                                        && cell.Y < streetMap.Height && streetMap.ObjectAt(cell, EntityKind.Street) is { IsValid: true } street
            ? street.Value : -1;
        // a worker's work drives its workplace's animations (CharacterWorker::UpdateWorkplaceWork S 006c88c0)
        if (renderer.Services.Get<IWorkplaceAnimations>() is { } workplaces) feed.Workplaces = workplaces;
        // the street evasion resolves only the streets in view (CCharacterMgr::Update S 00692a30)
        var frustum = new Sadk.Presentation.Rendering.FrustumPlanes();
        feed.Evasion.Frustum = () => frustum.Read(renderer.Camera);
        if (renderer.Layer<Streets.StreetLayer>() is { } evasionStreets) feed.Evasion.StreetBounds = evasionStreets.WorldBounds;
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
    public void InstallEffects(MatchContext c)
    {
        int viewer = c.Local;
        // the demolition's dust by the looks of the match's placement classes
        if (c.Renderer.Layer<BuildingLayer>() is { } dust) dust.Looks = BuildMode.PlotLooks.For(c.Host.Named);
        effects = new Particles.SceneEffects(c.Renderer, c.Geometry, c.TickSeconds)
        {
            BuffEffects = Particles.BuildingBuffs.EffectsOf(Core.Game.Village.Kernels.BuildingBuffSet.Resolve(c.Host.Named)),
            // a revealed harbour's effect plays on a cell the viewing player has explored: the grid mirror
            Explored = cell => c.Grids is { } grids && grids.InMap(cell) && grids.IsExplored(cell, viewer),
        };
    }

    /// <summary>
    /// A record's map changes, first of all, so the entity events of the records see the new ground; the build's record is in
    /// the shown map already.
    /// </summary>
    public void NoteMapChanges(TickRecord record)
    {
        if (record.Tick < 0 || mapChanges is not { } relay) return;
        using var timed = FrameProfile.Time("feeds.mapNotes");
        foreach (var e in record.Events.Span)
            if (e is MapChanged mc) relay.Note(mc);
        relay.NotePatches(record.Grids.Span);
    }

    /// <summary>
    /// A record's events to the feeds, in the original's order: each event to the map objects, buildings, streets (with the
    /// buildings' door paths), deposits and animals; the map renderer's logic tick before the characters'
    /// (<c>Scene::SyncLogicTick</c> S 00680550 → <c>CMapRenderer::SyncLogicTick</c> S 006882c0: the buildings, then the map
    /// objects with the trees); the animals' motion, the doors, settlers, ships and goods; the effects last. With a frame's
    /// last record (<see cref="TickRecord.MoreFollow"/>) what is set once per frame: the growing and disappearing deposits'
    /// objects and the buoys' fires.
    /// </summary>
    public void Apply(TickRecord record)
    {
        if (renderer is null || map is null) return;
        var characters = renderer.Layer<CharacterLayer>();
        // a tick passed: the followed deposits step their course before the record's events correct it
        if (record.Tick >= 0 && !record.BetweenTicks && !standing)
            using (FrameProfile.Time("feeds.growth")) growth?.Step();
        using (FrameProfile.Time("feeds.objects")) Objects.Note(record.Events.Span);
        if (FrameProfile.On) ApplyEventsTimed(record, characters);
        else
            foreach (var e in record.Events.Span) ApplyEvent(e, record.Tick, characters);
        using (FrameProfile.Time("feeds.buildingsLogicTick"))
            if (record.Tick >= 0 && tickSeconds > 0) renderer.Layer<BuildingLayer>()?.LogicTick(tickSeconds);
        if (record.Tick >= 0 && tickSeconds > 0) growth?.Tick(1f / tickSeconds);
        using (FrameProfile.Time("feeds.animals"))
            if (characters is not null) animals.Apply(record, characters, map.Geometry);
        using (FrameProfile.Time("feeds.doors")) doors?.Apply(record);
        using (FrameProfile.Time("feeds.settlers")) settlers?.Apply(record);
        using (FrameProfile.Time("feeds.ships")) ships?.Apply(record);
        using (FrameProfile.Time("feeds.goods")) goods?.Apply(record);
        // after the feeds: the characters and buildings the effects are placed on exist
        using (FrameProfile.Time("feeds.effects")) effects?.Apply(record);
        if (record.MoreFollow || standing) return;
        using (FrameProfile.Time("feeds.growthObjects"))
            if (renderer.Layer<ObjectLayer>() is { } layer) growth?.Update(layer, map);
        using (FrameProfile.Time("feeds.buoys")) buoyFires?.Update();
    }

    // one event to the map objects, buildings, streets, deposits and animals, in that order
    void ApplyEvent(SimEvent e, int tick, CharacterLayer? characters)
    {
        Objects.Apply(e);
        buoyFires?.Apply(e);
        Buildings.Apply(e);
        streets.Apply(e);
        if (!standing || e is not DepositGrowthChanged) growth?.Apply(e);
        if (characters is not null) animals.Apply(e, tick, characters, map!.Geometry);
    }

    // ApplyEvent for every event of a record while a frame is timed (FrameProfile.On): each feed's share summed over the events
    // and added to its part once (a scope per event and feed wrote a dictionary five times an event, some 7,500 times a frame
    // on a late 1,024 × 1,024 match, and so slowed what it timed)
    void ApplyEventsTimed(TickRecord record, CharacterLayer? characters)
    {
        long objects = 0, buildings = 0, streetTicks = 0, growthTicks = 0, animalTicks = 0;
        int tick = record.Tick;
        long t0 = Stopwatch.GetTimestamp();
        foreach (var e in record.Events.Span)
        {
            Objects.Apply(e);
            buoyFires?.Apply(e);
            long t1 = Stopwatch.GetTimestamp();
            Buildings.Apply(e);
            long t2 = Stopwatch.GetTimestamp();
            streets.Apply(e);
            long t3 = Stopwatch.GetTimestamp();
            if (!standing || e is not DepositGrowthChanged) growth?.Apply(e);
            long t4 = Stopwatch.GetTimestamp();
            if (characters is not null) animals.Apply(e, tick, characters, map!.Geometry);
            long t5 = Stopwatch.GetTimestamp();
            objects += t1 - t0;
            buildings += t2 - t1;
            streetTicks += t3 - t2;
            growthTicks += t4 - t3;
            animalTicks += t5 - t4;
            t0 = t5;
        }
        FrameProfile.Add("feeds.objects", objects);
        FrameProfile.Add("feeds.buildings", buildings);
        FrameProfile.Add("feeds.streets", streetTicks);
        FrameProfile.Add("feeds.growth", growthTicks);
        FrameProfile.Add("feeds.animals", animalTicks);
    }

    /// <summary>
    /// After a frame's ticks: the map changes noted reach the shown map's layers.
    /// </summary>
    public void Flush() => mapChanges?.Flush();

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
/// map, the world's grids as they stand now (the grid mirror the records' patches keep, the one thing the feeds read of the
/// world; null while there is none), the clock the characters and the buildings' doors run on, and the tick's length. A match
/// gives its own (<see cref="WorldFeeds.Install(MatchContext)"/>); the map editor gives its world's, which runs no tick, and a
/// clock of its own.
/// </summary>
public sealed record FeedTarget(RenderContext Render, MapRenderer Renderer, MapData Map, Func<IMapView?> Grids, Func<SimClock> Clock,
    float TickSeconds)
{
    /// <summary>
    /// The world stands still (the map editor's, which runs no tick): the feeds draw what its events place and leave out what
    /// the drawing of a running world follows from tick to tick, which the scene took after a frame's ticks before the tick
    /// records carried it (docs/remake/sim-boundary.md §4.4): the military flags and a catapult's shot, the goods' holders and
    /// the sites' piles, the deposits' growth and removal, the buoys' fires.
    /// </summary>
    public bool Standing { get; init; }

    /// <summary>
    /// The update at which the world removes a depleted deposit, over which it sinks (<see cref="DepositGrowth.RemovalTicks"/>):
    /// the registry's <see cref="Sadk.Engine.Content.GathererLimitsSection.DepletedRemovalTicks"/>, which the simulation removes at.
    /// </summary>
    public int DepositRemovalTicks { get; init; } = DefaultRemovalTicks;

    /// <summary>
    /// The section's default (the executable's 20, S 00540340): what a game config without its own value holds.
    /// </summary>
    public static readonly int DefaultRemovalTicks = new Sadk.Engine.Content.GathererLimitsSection().DepletedRemovalTicks;

    /// <summary>
    /// <see cref="Sadk.Engine.Content.GathererLimitsSection.DepletedRemovalTicks"/> of a mod set's game config; the section's
    /// default (<see cref="DefaultRemovalTicks"/>) without one.
    /// </summary>
    public static int RemovalTicksOf(Sadk.Engine.Registry.Registry? registry) =>
        Sadk.Engine.Content.BaseKinds.ConfigOf<Sadk.Engine.Content.GameConfigDef>(registry, Sadk.Engine.Content.BaseKinds.GameConfigKey) is { } config
            ? config.Gatherers.DepletedRemovalTicks : DefaultRemovalTicks;
}
