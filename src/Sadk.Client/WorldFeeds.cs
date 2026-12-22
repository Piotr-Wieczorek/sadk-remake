using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.LivingMap;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The match's feeds of the renderer (renderer.md §10.1, §14, §15.2; sim-boundary.md §6.2; docs/remake/mod-api.md §5.5): the
/// map objects, buildings and streets from the world's entity events, the living map (growing and disappearing deposits, the
/// animals), the world's map changes to the shown map, the settlers, ships and goods of the character and item layers, and the
/// scene's effect callbacks (particles.md §3.13). Each feed is a record consumer of its own (<see cref="Entries"/>, named and
/// ordered by <see cref="BaseFeeds"/>): in a match they are entries of the match's record consumers (<see cref="Offer"/>), so a
/// mod replaces, wraps or leaves out one or puts its own between two; outside a match (the map editor) <see cref="Apply"/>
/// runs them in their order. The records are all they draw from: no feed reads the world's entities
/// (docs/remake/sim-boundary.md §4.4, pattern 3); the grids come from the grid mirror the records' patches keep.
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
    CharacterLayer? characters;
    MapGeometry? geometry;
    // the building layer's logic tick, the followed deposits' objects set after a frame's records (FeedParts)
    Action<float>? buildingTick;
    Action? depositObjects;
    // what takes the buildings' and the streets' sources (the layers), and the connections made
    Func<IBuildingSource, IDisposable>? takeBuildings;
    Func<Streets.IStreetSource, IDisposable>? takeStreets;
    IDisposable? buildingSource, streetSource;
    float tickSeconds;
    // the world stands still (FeedTarget.Standing)
    bool standing;
    // the feeds in their order (BaseFeeds.Order)
    readonly List<FeedEntry> entries = new();

    /// <param name="palette">the players' colours by colour index (the buildings' flags)</param>
    public WorldFeeds(Func<int, Color> palette) => Buildings = new SimulationBuildings(palette);

    /// <summary>
    /// The map objects from the world's entity events (also what the shown map's object layer is made from).
    /// </summary>
    public SimulationObjects Objects { get; } = new();

    /// <summary>
    /// The buildings and ruins from the world's events: the building layer's source and the match's <see cref="IBuildingInputs"/>.
    /// </summary>
    public SimulationBuildings Buildings { get; }

    /// <summary>
    /// The streets and door paths from the world's events: the street layer's source.
    /// </summary>
    public Streets.SimulationStreets Streets => streets;

    /// <summary>
    /// The ships' feed (their points on the ground for the ship pick); null without a character layer.
    /// </summary>
    public ShipFeed? Ships => ships;

    /// <summary>
    /// The settlers' feed; null without a character layer.
    /// </summary>
    public SettlerFeed? Settlers => settlers;

    /// <summary>
    /// The feeds as record consumers, in their order (<see cref="BaseFeeds"/>); empty before <c>Install</c>. The scene's effects
    /// are among them once <see cref="InstallEffects"/> made them.
    /// </summary>
    public IReadOnlyList<FeedEntry> Entries => entries;

    /// <summary>
    /// Wires the feeds to the shown map's layers ("Finalizing world", <c>NLogic::System::PostLoad</c> S 005273d0). The layers
    /// take their sources when the match's services stand (<see cref="TakeSources"/>), so a mod's service over
    /// <see cref="IBuildingSource"/> or <see cref="Streets.IStreetSource"/> is what they draw from.
    /// </summary>
    public void Install(MatchContext c) => Install(new FeedTarget(c.Render, c.Renderer, c.Map, () => c.Grids, () => c.Host.Clock, c.TickSeconds)
    {
        DepositRemovalTicks = FeedTarget.RemovalTicksOf(c.Registry),
    }, connect: false);

    /// <summary>
    /// Wires the feeds to a shown map's layers outside a match (the map editor's world, which runs no tick): what they draw into
    /// and read from (<see cref="FeedTarget"/>). The layers take the feeds' own sources at once.
    /// </summary>
    public void Install(FeedTarget c) => Install(c, connect: true);

    void Install(FeedTarget c, bool connect)
    {
        var renderer = c.Renderer;
        var map = c.Map;
        var rc = c.Render;
        var clock = c.Clock;
        // the world's map changes reach the shown map and its layers (renderer.md §10.1, §15.2)
        mapChanges = new MapChangeRelay(renderer, c.Grids()!);
        // the sea route buoys' fire (RouteBuoy::Tick S 006dbd10)
        var objectLayer = renderer.Layer<ObjectLayer>();
        RouteBuoyFires? buoys = objectLayer is not null
            ? new RouteBuoyFires(renderer.Services.Get<Particles.IParticles>(), objectLayer, map.Geometry, renderer.Services.Get<FogOfWar.IFogOfWar>())
            : null;
        var buildingLayer = renderer.Layer<BuildingLayer>();
        // the doors run on the logic clock (timeInfo[0]), and the settlers passing the entrances open them (S 006c7510)
        if (buildingLayer is not null) buildingLayer.LogicTime = () => clock().NextTickTime;
        var passes = renderer.Services.Get<IBuildingEntrances>() is { } entrances ? new EntrancePasses { Buildings = entrances } : null;
        var streetLayer = renderer.Layer<Streets.StreetLayer>();
        // an upgraded street becomes its kind's upgrade, kept for a layer that connects later
        streets.Kinds = map.StreetKinds;
        var deposits = new DepositGrowth(MapObjectVisuals.Of(rc)) { RemovalTicks = c.DepositRemovalTicks };
        // a tree's fall sound at the tree (TreeInstance::StartFalling S 006dd050)
        var treeSounds = Audio.WorldSounds.Of(rc);
        deposits.FallStarted += (_, tree) => treeSounds.TreeFalls(tree);
        var characterLayer = renderer.Layer<CharacterLayer>();
        SettlerFeed? settlerFeed = null;
        ShipFeed? shipFeed = null;
        if (characterLayer is not null) (settlerFeed, shipFeed) = FeedCharacters(c, characterLayer, deposits, passes);
        // the goods at flags, in hands and on sites (renderer.md §14); a held good picks the settler's clips
        Goods.GoodsFeed? goodsFeed = null;
        if (renderer.Layer<Goods.ItemLayer>() is { } items)
        {
            var feed = goodsFeed = new Goods.GoodsFeed(items, map.Geometry) { Standing = c.Standing };
            items.HeldChanged += (id, good) => settlers?.Hold(id, good, feed.Tick);
            // a settler's own tool or weapon, drawn at its link bone and a selection key when items.xml draws it
            // (InitAttachedItem S 006c7850, ItemTypes_HasTypeForGood S 0069c660)
            if (settlerFeed is not null)
            {
                settlerFeed.DrawsItem = good => items.Settings?.TypeOf(good) is not null;
                settlerFeed.Tools = renderer.Services.Get<IAttachedItems>();
            }
            // a carrier turns to the stack he puts a good on or takes it from (CCharacter +0x98, S 006909f0)
            items.DirectionHanded += (id, angle) => settlers?.Face(id, angle, feed.Tick);
        }
        Install(new FeedParts
        {
            Geometry = map.Geometry, Characters = characterLayer, Settlers = settlerFeed, Ships = shipFeed, Doors = passes,
            Deposits = deposits, BuoyFires = buoys, Goods = goodsFeed, TickSeconds = c.TickSeconds, Standing = c.Standing,
            TakeBuildings = buildingLayer is not null ? buildingLayer.AddSource : null,
            TakeStreets = streetLayer is not null ? streetLayer.AddSource : null,
            BuildingTick = buildingLayer is not null ? buildingLayer.LogicTick : null,
            DepositObjects = objectLayer is not null ? () => deposits.Update(objectLayer, map) : null,
        }, connect);
    }

    /// <summary>
    /// Wires the feeds to the parts given (<see cref="FeedParts"/>: a shown map's layers, or a test's held ones): makes the feeds'
    /// record consumers (<see cref="Entries"/>) and, with <paramref name="connect"/>, hands the feeds' own sources to the layers
    /// that take them; else <see cref="TakeSources"/> does.
    /// </summary>
    public void Install(FeedParts parts, bool connect = true)
    {
        ArgumentNullException.ThrowIfNull(parts);
        geometry = parts.Geometry;
        characters = parts.Characters;
        settlers = parts.Settlers;
        ships = parts.Ships;
        doors = parts.Doors;
        growth = parts.Deposits;
        buoyFires = parts.BuoyFires;
        goods = parts.Goods;
        tickSeconds = parts.TickSeconds;
        standing = parts.Standing;
        Buildings.Standing = standing;
        takeBuildings = parts.TakeBuildings;
        takeStreets = parts.TakeStreets;
        buildingTick = parts.BuildingTick;
        depositObjects = parts.DepositObjects;
        if (parts.MapChanges is { } relay) mapChanges = relay;
        entries.Clear();
        entries.AddRange(
        [
            new(BaseFeeds.Objects, BaseFeeds.Order.Objects, ApplyObjects),
            new(BaseFeeds.Buoys, BaseFeeds.Order.Buoys, ApplyBuoys),
            new(BaseFeeds.Buildings, BaseFeeds.Order.Buildings, ApplyBuildings),
            new(BaseFeeds.Streets, BaseFeeds.Order.Streets, ApplyStreets),
            new(BaseFeeds.BuildingTick, BaseFeeds.Order.BuildingTick, ApplyBuildingTick),
            new(BaseFeeds.Deposits, BaseFeeds.Order.Deposits, ApplyDeposits),
            new(BaseFeeds.Animals, BaseFeeds.Order.Animals, ApplyAnimals),
            new(BaseFeeds.Doors, BaseFeeds.Order.Doors, ApplyDoors),
            new(BaseFeeds.Settlers, BaseFeeds.Order.Settlers, ApplySettlers),
            new(BaseFeeds.Ships, BaseFeeds.Order.Ships, ApplyShips),
            new(BaseFeeds.Goods, BaseFeeds.Order.Goods, ApplyGoods),
            new(BaseFeeds.DepositObjects, BaseFeeds.Order.DepositObjects, ApplyDepositObjects),
            new(BaseFeeds.BuoyFires, BaseFeeds.Order.BuoyFires, ApplyBuoyFires),
        ]);
        if (connect) TakeSources(null);
    }

    // the settlers' and ships' feeds of the character layer, with what the other render logics read of the world
    (SettlerFeed, ShipFeed) FeedCharacters(FeedTarget c, CharacterLayer characters, DepositGrowth deposits, EntrancePasses? doors)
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
        var feed = new SettlerFeed(characters, map.Geometry) { Doors = doors };
        // what the render logics read of the logic settlers (the work, the site, the ship, the look-at cell, the opponent, the
        // work animation's speed, the carrier's street, the speed effect, the soldier's presence, the route) comes with the tick
        // records (SettlerRenderInputsChanged, the motion samples, SettlerPathChanged); what is wired here is the presentation's
        // own: the felled trees on the map objects layer (CharacterWorker::UpdateFellingObject S 006c87d0)
        if (renderer.Layer<ObjectLayer>() is { } workObjects) feed.WorkObjects = new DepositWorkObjects(deposits, workObjects, map);
        // the water streets' boats (CharacterCarrier::Update S 006c9250: the carrier's street, the logic cell's water bit, read
        // from the grid mirror the records' patches keep, sim-boundary.md §4.4)
        // a street's look says whether its figures follow it at the sea level and whether its carrier rows a boat
        var streetLooks = new global::Core.Game.Rendering.Streets.StreetLookTable(
            global::Core.Game.Rendering.Streets.StreetLooks.Of(renderer.Context), map.StreetKinds);
        feed.Evasion.StreetLooks = streetLooks;
        var boats = feed.Boats = new CarrierBoats(characters, feed.Evasion, map.Geometry)
        {
            StreetLooks = streetLooks,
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
        var shipFeed = new ShipFeed(characters, map.Geometry,
            characters.Root is { } shipRoot && characters.Library is { } shipLibrary ? new ShipFrames(shipLibrary, shipRoot) : null,
            ShipSwell.Process);
        return (feed, shipFeed);
    }

    /// <summary>
    /// The layers take their sources: the building layer the match's <see cref="IBuildingSource"/>, the street layer its
    /// <see cref="Streets.IStreetSource"/>, each the feeds' own (<see cref="Buildings"/>, <see cref="Streets"/>) when
    /// <paramref name="services"/> offers none. In a match after the base game's parts, once the mods' match services are put
    /// over the match's (<see cref="MatchServices"/>); taken once, what a later call gives is left alone.
    /// </summary>
    public void TakeSources(ServiceContainer? services)
    {
        if (buildingSource is null && takeBuildings is { } buildings)
            buildingSource = buildings(services?.Get<IBuildingSource>() ?? Buildings);
        if (streetSource is null && takeStreets is { } streetLayer)
            streetSource = streetLayer(services?.Get<Streets.IStreetSource>() ?? streets);
    }

    /// <summary>
    /// The feeds' record consumers in a match (<see cref="MatchEvents.Records"/>, by <see cref="BaseFeeds"/>) and what they keep
    /// as the match's services: <see cref="IBuildingSource"/>, <see cref="Streets.IStreetSource"/>, <see cref="IBuildingInputs"/>,
    /// and with a character layer <see cref="ISettlerInputs"/> and <see cref="IShipInputs"/>. The result takes them all away.
    /// </summary>
    public IDisposable Offer(MatchEvents events, ServiceContainer services, string owner = "core.game")
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(services);
        var undos = new List<IDisposable>(entries.Count + 5);
        foreach (var e in entries) undos.Add(events.OnRecord(e.Name, e.Apply, owner, e.Order));
        undos.Add(services.Provide<IBuildingSource>(Buildings));
        undos.Add(services.Provide<Streets.IStreetSource>(streets));
        undos.Add(services.Provide<IBuildingInputs>(Buildings));
        if (settlers is not null) undos.Add(services.Provide<ISettlerInputs>(settlers));
        if (ships is not null) undos.Add(services.Provide<IShipInputs>(ships));
        return Undo.All(undos.ToArray());
    }

    /// <summary>
    /// The scene's effect callbacks (particles.md §3.13), after the feeds: the characters and buildings the effects are placed on
    /// exist when a record reaches them. Their record consumer (<see cref="BaseFeeds.Effects"/>), also among <see cref="Entries"/>.
    /// </summary>
    public FeedEntry InstallEffects(MatchContext c)
    {
        int viewer = c.Local;
        // the demolition's dust by the looks of the match's placement classes
        if (c.Renderer.Layer<BuildingLayer>() is { } dust) dust.Looks = BuildMode.PlotLooks.For(c.Host.Named);
        effects = new Particles.SceneEffects(c.Renderer, c.Geometry, c.TickSeconds)
        {
            BuffEffects = Particles.BuildingBuffs.EffectsOf(Core.Game.Village.Kernels.BuildingBuffSet.Resolve(c.Host.Named)),
            // a revealed harbour's effect plays on a cell the viewing player is shown explored (the map's exploration source)
            Explored = cell => c.Grids is { } grids && grids.InMap(cell)
                               && (c.Renderer.Services.Get<FogOfWar.IExplorationSource>()?.IsExplored(cell.X, cell.Y) ?? grids.IsExplored(cell, viewer)),
        };
        var entry = new FeedEntry(BaseFeeds.Effects, BaseFeeds.Order.Effects, ApplyEffects);
        int at = entries.FindIndex(e => e.Order > entry.Order);
        entries.Insert(at < 0 ? entries.Count : at, entry);
        return entry;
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
    /// A record to the feeds outside a match (the map editor's), each in its order (<see cref="Entries"/>) and timed under its
    /// name; a match's records reach them as its record consumers (<see cref="Offer"/>).
    /// </summary>
    public void Apply(TickRecord record)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            using (FrameProfile.Time(e.Name)) e.Apply(record);
        }
    }

    // core.game.feeds.objects: the harbour links of the record first (the buoys' routes read them), then each event
    void ApplyObjects(TickRecord record)
    {
        var events = record.Events.Span;
        Objects.Note(events);
        foreach (var e in events) Objects.Apply(e);
    }

    // core.game.feeds.buoys: the sea routes and what serves them
    void ApplyBuoys(TickRecord record)
    {
        if (buoyFires is not { } fires) return;
        foreach (var e in record.Events.Span) fires.Apply(e);
    }

    // core.game.feeds.buildings
    void ApplyBuildings(TickRecord record)
    {
        var buildings = Buildings;
        foreach (var e in record.Events.Span) buildings.Apply(e);
    }

    // core.game.feeds.streets: the streets and the buildings' door paths
    void ApplyStreets(TickRecord record)
    {
        foreach (var e in record.Events.Span) streets.Apply(e);
    }

    // core.game.feeds.buildingTick: the map renderer's logic tick, the buildings first (CMapRenderer::SyncLogicTick S 006882c0)
    void ApplyBuildingTick(TickRecord record)
    {
        if (record.Tick >= 0 && tickSeconds > 0) buildingTick?.Invoke(tickSeconds);
    }

    // core.game.feeds.deposits: a tick passed, the followed deposits step their course before the record's events correct it;
    // then the falling trees' tick (the map objects after the buildings, S 006882c0)
    void ApplyDeposits(TickRecord record)
    {
        if (growth is not { } deposits) return;
        if (record.Tick >= 0 && !record.BetweenTicks && !standing) deposits.Step();
        foreach (var e in record.Events.Span)
            if (!standing || e is not DepositGrowthChanged) deposits.Apply(e);
        if (record.Tick >= 0 && tickSeconds > 0) deposits.Tick(1f / tickSeconds);
    }

    // core.game.feeds.animals: the animals' events, then their motion and logic tick
    void ApplyAnimals(TickRecord record)
    {
        if (characters is not { } layer || geometry is not { } shown) return;
        int tick = record.Tick;
        foreach (var e in record.Events.Span) animals.Apply(e, tick, layer, shown);
        animals.Apply(record, layer, shown);
    }

    void ApplyDoors(TickRecord record) => doors?.Apply(record);

    void ApplySettlers(TickRecord record) => settlers?.Apply(record);

    void ApplyShips(TickRecord record) => ships?.Apply(record);

    void ApplyGoods(TickRecord record) => goods?.Apply(record);

    void ApplyEffects(TickRecord record) => effects?.Apply(record);

    // core.game.feeds.depositObjects: once a frame, with its last record
    void ApplyDepositObjects(TickRecord record)
    {
        if (!record.MoreFollow && !standing) depositObjects?.Invoke();
    }

    // core.game.feeds.buoyFires: once a frame, with its last record
    void ApplyBuoyFires(TickRecord record)
    {
        if (!record.MoreFollow && !standing) buoyFires?.Update();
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
        if (ships is not null && characters?.Clock?.Invoke() is { } shipClock) ships.Frame(shipClock.Tick, shipClock.Alpha);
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
        buildingSource?.Dispose();
        buildingSource = null;
        streetSource?.Dispose();
        streetSource = null;
        if (characters is not null) characters.Framed -= boatFrames;
        boatFrames = null;
        animals.Clear();
    }
}

/// <summary>
/// One of the world's feeds as a record consumer (<see cref="WorldFeeds.Entries"/>): its name and order (<see cref="BaseFeeds"/>)
/// and what it does with a record.
/// </summary>
public readonly record struct FeedEntry(string Name, int Order, Action<TickRecord> Apply);

/// <summary>
/// What the world's feeds (<see cref="WorldFeeds"/>) are and draw into: the feeds a shown map's layers are fed by
/// (<see cref="WorldFeeds.Install(FeedTarget)"/> makes them), or a test's own on held layers. A part left null is not fed.
/// </summary>
public sealed record FeedParts
{
    /// <summary>The shown map's geometry (the animals' vertices).</summary>
    public MapGeometry? Geometry { get; init; }

    /// <summary>The character layer the animals are drawn into.</summary>
    public CharacterLayer? Characters { get; init; }

    /// <summary>The settlers' feed of the character layer.</summary>
    public SettlerFeed? Settlers { get; init; }

    /// <summary>The ships' feed of the character layer.</summary>
    public ShipFeed? Ships { get; init; }

    /// <summary>The settlers passing the buildings' entrances.</summary>
    public EntrancePasses? Doors { get; init; }

    /// <summary>The growing and disappearing deposits and the falling trees.</summary>
    public DepositGrowth? Deposits { get; init; }

    /// <summary>The sea route buoys' fires.</summary>
    public RouteBuoyFires? BuoyFires { get; init; }

    /// <summary>The goods at flags, in hands and on sites.</summary>
    public Goods.GoodsFeed? Goods { get; init; }

    /// <summary>The world's map changes to the shown map's layers.</summary>
    public MapChangeRelay? MapChanges { get; init; }

    /// <summary>What takes the buildings' source (the building layer's <see cref="BuildingLayer.AddSource"/>).</summary>
    public Func<IBuildingSource, IDisposable>? TakeBuildings { get; init; }

    /// <summary>What takes the streets' source (the street layer's <see cref="Streets.StreetLayer.AddSource"/>).</summary>
    public Func<Streets.IStreetSource, IDisposable>? TakeStreets { get; init; }

    /// <summary>The building layer's logic tick by the tick's length in seconds (<see cref="BuildingLayer.LogicTick"/>).</summary>
    public Action<float>? BuildingTick { get; init; }

    /// <summary>The followed deposits' objects set after a frame's records (<see cref="DepositGrowth.Update"/>).</summary>
    public Action? DepositObjects { get; init; }

    /// <summary>The logic tick's length in seconds.</summary>
    public float TickSeconds { get; init; }

    /// <summary>The world stands still (<see cref="FeedTarget.Standing"/>).</summary>
    public bool Standing { get; init; }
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
