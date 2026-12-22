using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Streets;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering;

/// <summary>
/// The renderer's feeds of a match's tick records (<see cref="WorldFeeds"/>, docs/remake/mod-api.md §5.5): consumers of the
/// match's records (<see cref="MatchEvents.Records"/>) under these names and orders, after the map script's requests
/// (<see cref="BaseRecordConsumers.Order.ScriptUi"/>) and before the match's end (<see cref="BaseRecordConsumers.Order.Outcome"/>),
/// each timed under its name. A record goes to them in this order, the original's (<c>Scene</c>'s event handlers, then
/// <c>Scene::SyncLogicTick</c> S 00680550 → <c>CMapRenderer::SyncLogicTick</c> S 006882c0: the buildings, then the map objects
/// with the trees, then the characters); each feed reads only its own part of the record and draws into its own layer:
/// <list type="table">
/// <item><term>600 <see cref="Objects"/></term><description>the map objects (a record's harbour links first, then its entities'
/// events)</description></item>
/// <item><term>605 <see cref="Buoys"/></term><description>the sea routes the buoys' fires follow</description></item>
/// <item><term>610 <see cref="Buildings"/></term><description>the buildings and ruins (what the building layer's
/// <see cref="IBuildingSource"/> hands on; <see cref="IBuildingInputs"/>)</description></item>
/// <item><term>615 <see cref="Streets"/></term><description>the streets and the buildings' door paths (the street layer's
/// <see cref="IStreetSource"/>)</description></item>
/// <item><term>620 <see cref="BuildingTick"/></term><description>the building layer's logic tick (its clips and doors)</description></item>
/// <item><term>625 <see cref="Deposits"/></term><description>the growing and disappearing deposits' course, the falling trees'
/// tick</description></item>
/// <item><term>630 <see cref="Animals"/></term><description>the animals' events and motion</description></item>
/// <item><term>635 <see cref="Doors"/></term><description>the settlers passing the buildings' entrances</description></item>
/// <item><term>640 <see cref="Settlers"/></term><description>the settlers (<see cref="ISettlerInputs"/>)</description></item>
/// <item><term>645 <see cref="Ships"/></term><description>the ships (<see cref="IShipInputs"/>)</description></item>
/// <item><term>650 <see cref="Goods"/></term><description>the goods at flags, in hands and on sites</description></item>
/// <item><term>655 <see cref="Effects"/></term><description>the scene's effects, on the characters and buildings the feeds
/// before placed (made by the part <see cref="BaseMatchParts.Effects"/>)</description></item>
/// <item><term>660 <see cref="DepositObjects"/></term><description>with a frame's last record: the followed deposits'
/// objects</description></item>
/// <item><term>665 <see cref="BuoyFires"/></term><description>with a frame's last record: the buoys' fires</description></item>
/// </list>
/// A mod replaces one by its name, wraps it, leaves it out or puts a consumer of its own between two (an order between theirs,
/// or <c>after:</c>/<c>before:</c>). What the feeds keep that a mod may read is the match's services
/// (<see cref="IBuildingInputs"/>, <see cref="ISettlerInputs"/>, <see cref="IShipInputs"/>); the building and street layers
/// draw from the match's <see cref="IBuildingSource"/> and <see cref="IStreetSource"/>, which a mod wraps through
/// <see cref="MatchServices"/>, and take more sources of a mod's own (<see cref="BuildingLayer.AddSource"/>,
/// <see cref="StreetLayer.AddSource"/>):
/// <code><![CDATA[
/// c.Events.OnRecord("mymod.marks", r => Marks(r), "mymod", after: BaseFeeds.Buildings);
/// c.Registries.Wrap(MatchEvents.Records, BaseFeeds.Goods, below => r => { if (ShowGoods) below(r); }, "mymod");
/// var inputs = c.Services.Get<IBuildingInputs>();   // a building's render inputs as the records last said them
/// ctx.Register(MatchServices.Registry, "mymod.buildings",
///     ScopeService<MatchContext>.Of<IBuildingSource>((c, below) => below is null ? null : new Tinted(below)));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class BaseFeeds
{
    /// <summary>The map objects.</summary>
    public const string Objects = "core.game.feeds.objects";
    /// <summary>The sea routes the buoys' fires follow.</summary>
    public const string Buoys = "core.game.feeds.buoys";
    /// <summary>The buildings and ruins.</summary>
    public const string Buildings = "core.game.feeds.buildings";
    /// <summary>The streets and door paths.</summary>
    public const string Streets = "core.game.feeds.streets";
    /// <summary>The building layer's logic tick.</summary>
    public const string BuildingTick = "core.game.feeds.buildingTick";
    /// <summary>The deposits' course and the falling trees.</summary>
    public const string Deposits = "core.game.feeds.deposits";
    /// <summary>The animals.</summary>
    public const string Animals = "core.game.feeds.animals";
    /// <summary>The settlers passing the entrances.</summary>
    public const string Doors = "core.game.feeds.doors";
    /// <summary>The settlers.</summary>
    public const string Settlers = "core.game.feeds.settlers";
    /// <summary>The ships.</summary>
    public const string Ships = "core.game.feeds.ships";
    /// <summary>The goods.</summary>
    public const string Goods = "core.game.feeds.goods";
    /// <summary>The scene's effects.</summary>
    public const string Effects = "core.game.feeds.effects";
    /// <summary>The followed deposits' objects, once a frame.</summary>
    public const string DepositObjects = "core.game.feeds.depositObjects";
    /// <summary>The buoys' fires, once a frame.</summary>
    public const string BuoyFires = "core.game.feeds.buoyFires";

    /// <summary>
    /// The feeds' orders among the record consumers.
    /// </summary>
    public static class Order
    {
        public const int Objects = 600, Buoys = 605, Buildings = 610, Streets = 615, BuildingTick = 620, Deposits = 625, Animals = 630,
            Doors = 635, Settlers = 640, Ships = 645, Goods = 650, Effects = 655, DepositObjects = 660, BuoyFires = 665;
    }
}

/// <summary>
/// The buildings' render inputs as the tick records last said them (<see cref="BuildingRenderInputsChanged"/>, the stream
/// <c>building.renderInputs</c>), kept by core.game's building feed for every building it draws (docs/remake/mod-api.md §5.5):
/// the match's service, so a mod that draws on buildings reads them instead of keeping a copy of its own. A building the feed
/// draws whose inputs no record changed yet holds the stream's start values (<see cref="BuildingRenderInputs.None"/>).
/// <code><![CDATA[
/// if (c.Services.Get<IBuildingInputs>() is { } inputs && inputs.TryGet(building, out var now) && now.CatapultFiring) ...
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public interface IBuildingInputs : IStreamStore<BuildingRenderInputs> { }

/// <summary>
/// The settlers' render inputs as the tick records last said them (<see cref="SettlerRenderInputsChanged"/>, the stream
/// <c>settler.renderInputs</c>), kept by core.game's settler feed for every settler it draws: the match's service. A settler the
/// feed draws whose inputs no record changed yet holds the stream's start values.
/// </summary>
[ModApi(Since = "0.4")]
public interface ISettlerInputs : IStreamStore<SettlerRenderInputs> { }

/// <summary>
/// The ships' render inputs as the tick records last said them (<see cref="ShipRenderInputsChanged"/>, the stream
/// <c>ship.renderInputs</c>), kept by core.game's ship feed for every ship it draws: the match's service. A ship the records
/// said nothing of yet is not held (<see cref="IStreamStore{T}.TryGet"/> false): it is finished and afloat.
/// </summary>
[ModApi(Since = "0.4")]
public interface IShipInputs : IStreamStore<ShipRenderInputs> { }

/// <summary>
/// A stream's values on the main thread, installed as the base game's feeds are (docs/remake/mod-api.md §5.3, §5.5): a
/// <see cref="StreamStore{T}"/> fed by a record consumer named as the stream (<see cref="IStreamValues{TSelf}.StreamName"/>; at
/// the record consumers' default order, after the base game's, unless given) and offered as the match's
/// <see cref="IStreamStore{T}"/>, so any part of any mod reads what the stream brings:
/// <code><![CDATA[
/// // the mod that streams WearShown, in its match part:
/// return MatchStreams.Install<WearShown>(c, "mymod");
/// // any part, later: c.Services.Get<IStreamStore<WearShown>>()?.Get(building)
/// ]]></code>
/// Disposing the result takes the consumer and the service away; the match's end does too.
/// </summary>
[ModApi(Since = "0.4")]
public static class MatchStreams
{
    /// <summary>
    /// Installs a store of <typeparamref name="T"/> in a match (<see cref="MatchContext.Events"/>, <see cref="MatchContext.Services"/>).
    /// </summary>
    public static IDisposable Install<T>(MatchContext c, string owner, StreamStore<T>? store = null, int? order = null, string? after = null)
        where T : struct, IStreamValues<T>
    {
        ArgumentNullException.ThrowIfNull(c);
        return Install(c.Events, c.Services, owner, store, order, after);
    }

    /// <summary>
    /// Installs a store of <typeparamref name="T"/> as a record consumer of <paramref name="events"/> under the stream's name and
    /// as the service <see cref="IStreamStore{T}"/> of <paramref name="services"/>; <paramref name="store"/> to give one of the
    /// caller's own (with its callbacks set), else a new one.
    /// </summary>
    public static IDisposable Install<T>(MatchEvents events, ServiceContainer services, string owner, StreamStore<T>? store = null,
                                         int? order = null, string? after = null) where T : struct, IStreamValues<T>
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(services);
        var kept = store ?? new StreamStore<T>();
        var consumer = events.OnRecord(T.StreamName, r => kept.Apply(r.Events.Span), owner, order, after);
        var offered = services.Provide<IStreamStore<T>>(kept);
        return Undo.All(offered, consumer);
    }
}
