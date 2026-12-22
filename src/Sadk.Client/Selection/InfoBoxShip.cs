using Godot;
using Core.Game.Logic;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Panels;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// Which part the ship-route box shows (<c>InfoBoxShipRoute::Update</c> S 0063cb70): none without a ship of the local player on
/// the route, else the expedition's (the ship's expedition active), the sea attack's (its military mission active) or the
/// transport's.
/// </summary>
public enum ShipRouteMode
{
    None,
    Transport,
    Military,
    Expedition,
}

/// <summary>
/// What the ship box (<c>InfoBoxShip</c>, kind 1) and the ship-route box (<c>InfoBoxShipRoute</c>, kind 0) show (ingame-ui.md
/// §3.6).
/// </summary>
[ModApi]
public sealed record ShipBoxContent
{
    /// <summary>
    /// The ship shown: the selected ship, or the local player's first ship in the route's list (or the one asked for,
    /// <see cref="ShipBoxPart.ShownShip"/>); none for a route without one.
    /// </summary>
    public EntityId Ship { get; init; } = EntityId.None;

    /// <summary>
    /// The route box's every ship of the local player on the route, in the route's list order (the original's rules give a
    /// player one; a mod may give more); the ship box's the selected ship alone.
    /// </summary>
    public IReadOnlyList<EntityId> Ships { get; init; } = Array.Empty<EntityId>();

    /// <summary>
    /// The route box's part.
    /// </summary>
    public ShipRouteMode Mode { get; init; }

    /// <summary>
    /// The route box's <c>textState</c>: <c>!LOADING</c> / <c>!UNLOADING</c> while the ship lies still in the ship state 2 / 3,
    /// empty while it lies still otherwise, <c>!EXPEDITION</c> / <c>!TRANSPORT</c> while it moves.
    /// </summary>
    public string StateKey { get; init; } = "";

    /// <summary>
    /// <c>itemContainer</c> (<c>GoodList::SetFromGoodObjects</c> S 0064ab50, the lists count: <c>SetFromGoodCountMap</c>
    /// S 00649e80): one entry per good aboard with its number, in good order.
    /// </summary>
    public IReadOnlyList<GoodSlot> Goods { get; init; } = Array.Empty<GoodSlot>();

    /// <summary>
    /// <c>settlerContainer</c> (<c>GoodList::SetFromSettlers(…, onlyAboard)</c> S 0064ae80): one entry per settler type of the
    /// cargo's settlers that are aboard (<c>SettlerMovement::IsAboardShip</c> S 005b9d00) with their number, in good order.
    /// </summary>
    public IReadOnlyList<GoodSlot> Settlers { get; init; } = Array.Empty<GoodSlot>();

    /// <summary>
    /// <c>militarySoldiers</c> (<c>SetFromSettlers(military soldiers, onlyAboard)</c>): per soldier type the soldiers of the sea
    /// attack that are aboard.
    /// </summary>
    public IReadOnlyList<GoodSlot> Soldiers { get; init; } = Array.Empty<GoodSlot>();

    /// <summary>
    /// <c>expGoods</c> (<c>GoodList::SetFromGoodRefsAndPendingGoods</c> S 00649900): one entry per package aboard (its good and
    /// the package), then one per open goods request of the expedition (maximum 1; with a package on its way amount 1, the
    /// package and the arrow, else amount 0 and "not available").
    /// </summary>
    public IReadOnlyList<GoodSlot> ExpeditionGoods { get; init; } = Array.Empty<GoodSlot>();

    /// <summary>
    /// <c>expSettler</c>: with an open order the order's settler type, "not available"; else with a unit the first unit (amount 1,
    /// moving while it is not aboard, the unit's id); else null (<c>GoodButton::Clear</c> S 006309b0).
    /// </summary>
    public GoodSlot? ExpeditionSettler { get; init; }
}

/// <summary>
/// The ship boxes' content from the world's views (<c>InfoBoxShip::Update</c> S 0063c100, <c>InfoBoxShipRoute::Update</c>
/// S 0063cb70).
/// </summary>
public static class InfoBoxShips
{
    /// <summary>
    /// The ship box's buttons per list (<c>InfoBoxShip::ctor</c> S 0063c360: <c>InitWithItemCount(0x14, page)</c>).
    /// </summary>
    public const int ShipListButtons = 0x14;

    /// <summary>
    /// The ship-route box's buttons of <c>itemContainer</c> and <c>settlerContainer</c> (<c>InfoBoxShipRoute::ctor</c> S 0063d280:
    /// <c>InitWithItemCount(0xe, page)</c>).
    /// </summary>
    public const int RouteListButtons = 0xe;

    /// <summary>
    /// <c>expGoods</c>' buttons (<c>InitWithItemCount(3, expCont)</c>, S 0063d6a7).
    /// </summary>
    public const int ExpeditionGoodButtons = 3;

    /// <summary>
    /// <c>militarySoldiers</c>' buttons (<c>InitWithItemCount(6, militaryCont)</c>, S 0063d747).
    /// </summary>
    public const int SoldierButtons = 6;

    /// <summary>
    /// The size of the route box's ship picture (<c>ScreenPickHelper::RenderShipPreview(ship, 0x80, 0x80, 1)</c>, S 0063ce4e).
    /// </summary>
    public const int PreviewSize = 0x80;

    /// <summary>
    /// The help texts (<c>InfoBoxShip::UpdateHelpText</c> S 0063c4e0, <c>InfoBoxShipRoute::UpdateHelpText</c> S 0063d1f0).
    /// </summary>
    public const string ShipHelp = "!Infobox_Ship_Help", RouteHelp = "!Infobox_Shiproute_Help";

    /// <summary>
    /// The route box's headline without a ship of the local player (S 0063cc45).
    /// </summary>
    public const string NoShip = "!NO SHIP";

    /// <summary>
    /// The content of the ship box (<paramref name="route"/> false) or the ship-route box for the selected ship or route, and the
    /// headline: the shown ship's name key (<c>NNavy::Ship::GetNameKey</c> S 005bb8b0), <c>!NO SHIP</c> for a route without one of
    /// the local player's, else <paramref name="headline"/>; null content without a selected ship or route. The route box shows
    /// the local player's first ship in the route's list (S 0063cb70), or <paramref name="shown"/> when that is one of them [the
    /// remake's own seam for a mod that gives a player several ships on a route; the original's rules give one].
    /// </summary>
    [ReadsWorld]
    public static (ShipBoxContent? Content, string Headline) Content(IWorldView world, bool route, SelectionTarget target, string headline, int local,
        EntityId? shown = null)
    {
        var navy = world.View<INavyQueries>();
        if (!route)
        {
            if (target.Kind != GameSelection.Ship || !world.TryGet<IShipView>(target.Id, out var ship)) return (null, headline);
            return (new ShipBoxContent
            {
                Ship = target.Id, Ships = new[] { target.Id }, Goods = CountGoods(world, ship.Packages),
                Settlers = CountSettlers(world, ship.CargoSettlers),
            }, navy?.ShipNameKey(target.Id) ?? headline);
        }
        // the route: the selected one, or the route of a selected ship
        var routeId = target.Kind == GameSelection.ShipRoute ? target.Id
            : target.Kind == GameSelection.Ship && world.TryGet<IShipView>(target.Id, out var selected) ? selected.Route : EntityId.None;
        if (!world.TryGet<IShipRouteView>(routeId, out var shipRoute)) return (null, headline);
        var own = new List<EntityId>();
        foreach (var id in shipRoute.Ships)
            if (world.TryGet<IShipView>(id, out var o) && o.Owner == local) own.Add(id);
        foreach (var id in shown is { } want && own.Contains(want) ? own.Where(x => x == want) : own)
        {
            if (!world.TryGet<IShipView>(id, out var s)) continue;
            var mode = s.ExpeditionActive ? ShipRouteMode.Expedition : s.MilitaryActive ? ShipRouteMode.Military : ShipRouteMode.Transport;
            var box = new ShipBoxContent { Ship = id, Ships = own, Mode = mode, StateKey = StateKey(s) };
            box = mode switch
            {
                ShipRouteMode.Transport => box with { Goods = CountGoods(world, s.Packages), Settlers = CountSettlers(world, s.CargoSettlers) },
                ShipRouteMode.Military => box with { Soldiers = CountSettlers(world, s.MilitarySoldiers) },
                _ => box with { ExpeditionGoods = ExpeditionGoods(world, s, navy?.ShipRequests(id)), ExpeditionSettler = ExpeditionSettler(world, s) },
            };
            return (box, navy?.ShipNameKey(id) ?? headline);
        }
        return (new ShipBoxContent(), NoShip);
    }

    /// <summary>
    /// The route box's state text (S 0063cdb6..S 0063ce1d): lying still (<c>Movement +0x20</c> below 0 and the route state 0 or 4)
    /// <c>!LOADING</c> in the ship state 2, <c>!UNLOADING</c> in 3, else nothing; moving <c>!EXPEDITION</c> while its expedition is
    /// active, else <c>!TRANSPORT</c>.
    /// </summary>
    [ReadsWorld]
    [ModApi(Since = "0.4")]
    public static string StateKey(IShipView s) => s.LyingStill
        ? s.State switch { 2 => "!LOADING", 3 => "!UNLOADING", _ => "" }
        : s.ExpeditionActive ? "!EXPEDITION" : "!TRANSPORT";

    /// <summary>
    /// <c>GoodList::SetFromGoodObjects</c> S 0064ab50 on a list that counts: the packages' goods counted in a map keyed by the
    /// good's id (<c>std::map&lt;int, int&gt;</c>, so in signed-id order), then one entry per good with its number
    /// (<c>SetFromGoodCountMap</c> S 00649e80 with no type filter).
    /// </summary>
    [ReadsWorld]
    public static List<GoodSlot> CountGoods(IWorldView world, IReadOnlyList<EntityId> packages)
    {
        var counts = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
        foreach (var id in packages)
            if (world.TryGet<IPackageView>(id, out var p)) counts[p.Good] = counts.GetValueOrDefault(p.Good) + 1;
        return counts.Select(kv => new GoodSlot(kv.Key, Amount: kv.Value)).ToList();
    }

    /// <summary>
    /// <c>GoodList::SetFromSettlers(settlers, onlyAboard = true)</c> S 0064ae80 on a list that counts: the settlers aboard
    /// (<c>SettlerMovement::IsAboardShip</c> S 005b9d00) counted by their type (<c>Settler::GetPropertyId</c>) in signed-id order,
    /// one entry per type with its number.
    /// </summary>
    [ReadsWorld]
    public static List<GoodSlot> CountSettlers(IWorldView world, IReadOnlyList<EntityId> settlers)
    {
        var counts = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
        foreach (var id in settlers)
            if (world.TryGet<ISettlerView>(id, out var s) && s.AboardShip && (s.Type ?? s.Profession) is { } type)
                counts[type] = counts.GetValueOrDefault(type) + 1;
        return counts.Select(kv => new GoodSlot(kv.Key, Amount: kv.Value)).ToList();
    }

    /// <summary>
    /// <c>GoodList::SetFromGoodRefsAndPendingGoods</c> S 00649900 (cargo packages, the expedition's <c>NeedGoods</c>): per package
    /// aboard its good and the package (amount 0), then per request its good with maximum 1: served, amount 1, the package on
    /// its way and the arrow; open, amount 0 and "not available".
    /// </summary>
    [ReadsWorld]
    public static List<GoodSlot> ExpeditionGoods(IWorldView world, IShipView ship, IReadOnlyList<BuildingRequest>? requests)
    {
        var list = new List<GoodSlot>();
        foreach (var id in ship.Packages)
            if (world.TryGet<IPackageView>(id, out var p)) list.Add(new GoodSlot(p.Good, Unit: id));
        foreach (var r in requests ?? Array.Empty<BuildingRequest>())
            list.Add(r.OnTheWay ? new GoodSlot(r.Good, Amount: 1, Max: 1, Arrow: true, Unit: r.Package) : new GoodSlot(r.Good, Max: 1, NotAvailable: true));
        return list;
    }

    /// <summary>
    /// <c>expSettler</c> (S 0063ce8c..S 0063cfdd): with an open order (<c>Expedition +0x0c</c>) an entry of the first order's
    /// settler type (<c>SettlerOrder +0x48</c>), amount 0, "not available"; else with a unit (<c>+0x38</c>) the first unit
    /// (<c>GoodListEntry::Init</c> S 0062fdc0, amount 1, moving while it is not aboard, its type and id); else none.
    /// </summary>
    [ReadsWorld]
    public static GoodSlot? ExpeditionSettler(IWorldView world, IShipView ship)
    {
        if (ship.ExpeditionOrders.Count > 0) return new GoodSlot(ship.ExpeditionOrders[0], NotAvailable: true);
        if (ship.ExpeditionUnits.Count == 0) return null;
        var id = ship.ExpeditionUnits[0];
        if (!world.TryGet<ISettlerView>(id, out var unit)) return null;
        return new GoodSlot(unit.Type ?? unit.Profession, Amount: 1, Moving: !unit.AboardShip, Unit: id);
    }

    /// <summary>
    /// The route box's widths (<c>InfoBoxShipRoute::BindChildControls</c> S 0063c8a0, scaled with the screen by S 0063c580): the
    /// transport's the box's own, the expedition's and the sea attack's the box's less the tab control's width plus their
    /// container's.
    /// </summary>
    public static (float Transport, float Expedition, float Military) Widths(UiElement box, float boxWidth)
    {
        float tabs = box.Child("tabControl").DeploymentPair("size")?.X ?? 0;
        float exp = box.Child("expCont").DeploymentPair("size")?.X ?? 0;
        float mil = box.Child("militaryCont").DeploymentPair("size")?.X ?? 0;
        return (boxWidth, boxWidth - tabs + exp, boxWidth - tabs + mil);
    }
}

/// <summary>
/// The content of the ship box and the sea route box (<see cref="ShipBoxPart"/>): the shown ship's values
/// (<see cref="ShipBoxContent"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ShipShown : BoxContent
{
    /// <summary>
    /// The sea route's box (<c>InfoBoxShipRoute</c>), else the ship's.
    /// </summary>
    public bool Route { get; init; }

    /// <summary>
    /// The content shown; null when the selection is no ship or route of the box.
    /// </summary>
    public ShipBoxContent? Content { get; private set; }

    /// <summary>
    /// The ship of the route the box was told to show in this reading (<see cref="ShowShip"/>), none: the route's first ship
    /// of the local player, as the original shows it.
    /// </summary>
    public EntityId ShownShip { get; private set; } = EntityId.None;

    /// <summary>
    /// Shows another of the local player's ships on the route (a remake addition for mods: the original's route box shows the
    /// first one only): the content is read again for it. A content reader calls it (<see cref="InfoBoxes.Extensions"/>)
    /// in every reading it wants another ship than the box's own: a reading starts with the box's own ship.
    /// </summary>
    [ReadsWorld]
    public void ShowShip(IWorldView world, SelectionTarget target, int local, EntityId ship)
    {
        ShownShip = ship;
        if (Route) (Content, Headline) = InfoBoxShips.Content(world, Route, target, LayoutHeadline, local, ShownShip);
    }

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        Help = Route ? InfoBoxShips.RouteHelp : InfoBoxShips.ShipHelp;
        ShownShip = EntityId.None;
        (Content, Headline) = InfoBoxShips.Content(world, Route, target, LayoutHeadline, local, ShownShip);
    }
}

/// <summary>
/// The ship box (<c>InfoBoxShip</c>, kind 1; <c>InfoBoxShip::Update</c> S 0063c100) and the ship-route box
/// (<c>InfoBoxShipRoute</c>, kind 0; <c>InfoBoxShipRoute::Update</c> S 0063cb70): <see cref="Content"/>.
/// </summary>
public sealed class ShipBoxPart : InfoBoxPart<ShipShown>
{
    readonly bool route;

    /// <param name="route">the ship-route box, else the ship box</param>
    public ShipBoxPart(bool route) => this.route = route;

    /// <summary>
    /// The members of the ship box (<c>InfoBoxShip::ctor</c> S 0063c360: the tab control with two pages, the cargo's goods and
    /// settlers with 20 buttons each on its pages, counting; bound by <c>BindChildControls</c> S 0063c090).
    /// </summary>
    public static readonly BoxMember[] ShipMembers =
    {
        new("tabControl", "tabcontrol", null),
        new("itemContainer", InfoBoxView.GoodListKind, "tabControl:0", Items: InfoBoxShips.ShipListButtons) { Counts = true },
        new("settlerContainer", InfoBoxView.GoodListKind, "tabControl:1", Items: InfoBoxShips.ShipListButtons) { Counts = true },
    };

    /// <summary>
    /// The members of the ship-route box (<c>InfoBoxShipRoute::ctor</c> S 0063d280, read from its disassembly: <c>picShip</c>,
    /// then <c>textState</c> and <c>textShip</c> under it, the tab control with <c>itemContainer</c> and <c>settlerContainer</c>
    /// (14 buttons each) on its pages, <c>expCont</c> with <c>expGoods</c> (3 buttons), <c>expSettler</c>,
    /// <c>expTextBuildGoods</c> and <c>expTextSettlers</c> under it, <c>militaryCont</c> with <c>militarySoldiers</c> (6 buttons)
    /// under it).
    /// </summary>
    public static readonly BoxMember[] RouteMembers =
    {
        new("picShip", "picture", null), new("textState", "label", "picShip"), new("textShip", "label", "picShip"),
        new("tabControl", "tabcontrol", null),
        new("itemContainer", InfoBoxView.GoodListKind, "tabControl:0", Items: InfoBoxShips.RouteListButtons) { Counts = true },
        new("settlerContainer", InfoBoxView.GoodListKind, "tabControl:1", Items: InfoBoxShips.RouteListButtons) { Counts = true },
        new("expCont", "picture", null),
        new("expGoods", InfoBoxView.GoodListKind, "expCont", Items: InfoBoxShips.ExpeditionGoodButtons) { Counts = true },
        new("expSettler", "goodbutton", "expCont"), new("expTextBuildGoods", "label", "expCont"),
        new("expTextSettlers", "label", "expCont"), new("militaryCont", "picture", null),
        new("militarySoldiers", InfoBoxView.GoodListKind, "militaryCont", Items: InfoBoxShips.SoldierButtons) { Counts = true },
    };

    public override BoxContent NewContent() => new ShipShown { Route = route };

    /// <inheritdoc cref="ShipShown.Content"/>
    [ModApi]
    public ShipBoxContent? Content => Shown.Content;

    // InfoBoxShipRoute::ClearField1b08 S 0063c570 (UpdateDescription, when the box opens): the ship picture is drawn again
    EntityId previewShip = EntityId.None;

    /// <summary>
    /// The ship whose picture the route box shows, none before the first.
    /// </summary>
    public EntityId PreviewShip => previewShip;

    /// <inheritdoc cref="ShipShown.ShownShip"/>
    [ModApi]
    public EntityId ShownShip => Shown.ShownShip;

    // the ship picture's texture as the layout gives it
    Texture2D? layoutShip;

    internal override bool ShowsAgain => Content is not null;

    internal override void AfterBuild() =>
        layoutShip = View?.Member("picShip") is UiNode { ShapeNode: { } shape } ? InfoBoxView.ShapeTexture(shape) : null;

    // S 0063c570 when the box opens: the ship picture drawn again, the layout's picture until then
    internal override void Reopened()
    {
        previewShip = EntityId.None;
        if (View?.Member("picShip") is UiNode { ShapeNode: { } shape }) InfoBoxView.SetShapeTexture(shape, layoutShip);
    }

    // InfoBoxShip::Update S 0063c100 / InfoBoxShipRoute::Update S 0063cb70
    public override void Refresh()
    {
        base.Refresh();
        if (View is not { } view || Content is not { } c) return;
        if (!route)
        {
            view.SetEntries("itemContainer", c.Goods);
            view.SetEntries("settlerContainer", c.Settlers);
            if (view.Member("tabControl") is { } shipTabs) shipTabs.Visible = true;
            return;
        }
        if (view.Member("textState") is UiNode { Label: { } state }) state.Text = c.StateKey;
        var picShip = view.Member("picShip");
        var tabs = view.Member("tabControl");
        var exp = view.Member("expCont");
        var military = view.Member("militaryCont");
        if (c.Mode == ShipRouteMode.None)
        {
            // no ship of the local player: the headline !NO SHIP, the picture and the three parts hidden
            if (picShip is not null) picShip.Visible = false;
            if (tabs is not null) tabs.Visible = false;
            if (exp is not null) exp.Visible = false;
            if (military is not null) military.Visible = false;
            return;
        }
        if (c.Ship != previewShip && picShip is UiNode pic && pic.ShapeNode is { } shape)
        {
            // drawn once per ship into a 128 × 128 picture (RenderShipPreview S 0068cb60: the ship's world box framed as the
            // selection picture frames an object), bound to picShip; the cache is reset when the box opens (S 0063c570)
            if (view.Renderer?.Services.Get<ICharacterPlaces>() is { } characters
                && WorldPicks.ShipBounds(characters, c.Ship.Value, view.Renderer.Clock.Game) is { } box
                && view.Preview("ShipPreview", InfoBoxShips.PreviewSize) is { } preview
                && preview.DrawBounds(box, $"ship {c.Ship}"))
                InfoBoxView.SetShapeTexture(shape, preview.GetTexture());
            previewShip = c.Ship;
        }
        var size = view.LayoutSize;
        var (transport, expedition, sea) = view.Element is { } e ? InfoBoxShips.Widths(e, size.X) : (size.X, size.X, size.X);
        switch (c.Mode)
        {
            case ShipRouteMode.Transport:
                view.SetEntries("itemContainer", c.Goods);
                view.SetEntries("settlerContainer", c.Settlers);
                view.SetBoxWidth(transport);
                ShowPart(tabs, exp, military);
                break;
            case ShipRouteMode.Military:
                view.SetEntries("militarySoldiers", c.Soldiers);
                view.SetBoxWidth(sea);
                ShowPart(military, tabs, exp);
                break;
            default:
                view.SetEntries("expGoods", c.ExpeditionGoods);
                view.SetWorker("expSettler", c.ExpeditionSettler);
                view.SetBoxWidth(expedition);
                ShowPart(exp, tabs, military);
                break;
        }
        if (picShip is not null) picShip.Visible = true;
    }

    // the shown part made visible, the two others hidden (vtable +0x24 / +0x28)
    static void ShowPart(Control? shown, Control? hidden1, Control? hidden2)
    {
        if (hidden1 is not null) hidden1.Visible = false;
        if (hidden2 is not null) hidden2.Visible = false;
        if (shown is not null) shown.Visible = true;
    }
}
