using Godot;
using Core.Game.Logic;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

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
public sealed record ShipBoxContent
{
    /// <summary>
    /// The ship shown: the selected ship, or the local player's first ship in the route's list; none for a route without one.
    /// </summary>
    public EntityId Ship { get; init; } = EntityId.None;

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
    /// The content of the ship box (kind 1) or the ship-route box (kind 0) for the selected ship or route; the headline is the
    /// shown ship's name key (<c>NNavy::Ship::GetNameKey</c> S 005bb8b0), <c>!NO SHIP</c> for a route without one of the local
    /// player's.
    /// </summary>
    public static InfoBoxContent Content(IWorldView world, int kind, SelectionTarget target, string headline, int local)
    {
        var navy = world.View<INavyQueries>();
        var empty = Array.Empty<(RegistryEntry, int)>();
        if (kind == SelectionKind.Ship)
        {
            var content = new InfoBoxContent(kind, headline, ShipHelp, null, null, empty);
            if (target.Kind != GameSelection.Ship || !world.TryGet<IShipView>(target.Id, out var ship)) return content;
            return content with
            {
                Headline = navy?.ShipNameKey(target.Id) ?? headline,
                Ship = new ShipBoxContent
                {
                    Ship = target.Id, Goods = CountGoods(world, ship.Packages), Settlers = CountSettlers(world, ship.CargoSettlers),
                },
            };
        }
        var routeContent = new InfoBoxContent(kind, headline, RouteHelp, null, null, empty);
        // the route: the selected one, or the route of a selected ship
        var routeId = target.Kind == GameSelection.ShipRoute ? target.Id
            : target.Kind == GameSelection.Ship && world.TryGet<IShipView>(target.Id, out var selected) ? selected.Route : EntityId.None;
        if (!world.TryGet<IShipRouteView>(routeId, out var route)) return routeContent;
        foreach (var id in route.Ships)
        {
            if (!world.TryGet<IShipView>(id, out var s) || s.Owner != local) continue;
            var mode = s.ExpeditionActive ? ShipRouteMode.Expedition : s.MilitaryActive ? ShipRouteMode.Military : ShipRouteMode.Transport;
            var box = new ShipBoxContent { Ship = id, Mode = mode, StateKey = StateKey(s) };
            box = mode switch
            {
                ShipRouteMode.Transport => box with { Goods = CountGoods(world, s.Packages), Settlers = CountSettlers(world, s.CargoSettlers) },
                ShipRouteMode.Military => box with { Soldiers = CountSettlers(world, s.MilitarySoldiers) },
                _ => box with { ExpeditionGoods = ExpeditionGoods(world, s, navy?.ShipRequests(id)), ExpeditionSettler = ExpeditionSettler(world, s) },
            };
            return routeContent with { Headline = navy?.ShipNameKey(id) ?? headline, Ship = box };
        }
        return routeContent with { Headline = NoShip, Ship = new ShipBoxContent() };
    }

    /// <summary>
    /// The route box's state text (S 0063cdb6..S 0063ce1d): lying still (<c>Movement +0x20</c> below 0 and the route state 0 or 4)
    /// <c>!LOADING</c> in the ship state 2, <c>!UNLOADING</c> in 3, else nothing; moving <c>!EXPEDITION</c> while its expedition is
    /// active, else <c>!TRANSPORT</c>.
    /// </summary>
    public static string StateKey(IShipView s) => s.LyingStill
        ? s.State switch { 2 => "!LOADING", 3 => "!UNLOADING", _ => "" }
        : s.ExpeditionActive ? "!EXPEDITION" : "!TRANSPORT";

    /// <summary>
    /// <c>GoodList::SetFromGoodObjects</c> S 0064ab50 on a list that counts: the packages' goods counted in a map keyed by the
    /// good's id (<c>std::map&lt;int, int&gt;</c>, so in signed-id order), then one entry per good with its number
    /// (<c>SetFromGoodCountMap</c> S 00649e80 with no type filter).
    /// </summary>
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

// the ship boxes' members
public sealed partial class InfoBoxView
{
    /// <summary>
    /// The members of the ship box (<c>InfoBoxShip::ctor</c> S 0063c360: the tab control with two pages, the cargo's goods and
    /// settlers with 20 buttons each on its pages, counting; bound by <c>BindChildControls</c> S 0063c090) and of the ship-route
    /// box (<c>InfoBoxShipRoute::ctor</c> S 0063d280, read from its disassembly: <c>picShip</c>, then <c>textState</c> and
    /// <c>textShip</c> under it, the tab control with <c>itemContainer</c> and <c>settlerContainer</c> (14 buttons each) on its
    /// pages, <c>expCont</c> with <c>expGoods</c> (3 buttons), <c>expSettler</c>, <c>expTextBuildGoods</c> and
    /// <c>expTextSettlers</c> under it, <c>militaryCont</c> with <c>militarySoldiers</c> (6 buttons) under it).
    /// </summary>
    static IReadOnlyList<BoxMember>? ShipMembers(int kind) => kind switch
    {
        SelectionKind.Ship => new BoxMember[]
        {
            new("tabControl", "tabcontrol", null),
            new("itemContainer", GoodListKind, "tabControl:0", Items: InfoBoxShips.ShipListButtons) { Counts = true },
            new("settlerContainer", GoodListKind, "tabControl:1", Items: InfoBoxShips.ShipListButtons) { Counts = true },
        },
        SelectionKind.ShipRoute => new BoxMember[]
        {
            new("picShip", "picture", null), new("textState", "label", "picShip"), new("textShip", "label", "picShip"),
            new("tabControl", "tabcontrol", null),
            new("itemContainer", GoodListKind, "tabControl:0", Items: InfoBoxShips.RouteListButtons) { Counts = true },
            new("settlerContainer", GoodListKind, "tabControl:1", Items: InfoBoxShips.RouteListButtons) { Counts = true },
            new("expCont", "picture", null),
            new("expGoods", GoodListKind, "expCont", Items: InfoBoxShips.ExpeditionGoodButtons) { Counts = true },
            new("expSettler", "goodbutton", "expCont"), new("expTextBuildGoods", "label", "expCont"),
            new("expTextSettlers", "label", "expCont"), new("militaryCont", "picture", null),
            new("militarySoldiers", GoodListKind, "militaryCont", Items: InfoBoxShips.SoldierButtons) { Counts = true },
        },
        _ => null,
    };

    readonly Dictionary<string, string> shipListKeys = new(StringComparer.Ordinal);
    EntityId previewShip = EntityId.None;
    CatapultTargetPreview? shipPreview;

    /// <summary>
    /// The ship the route box's picture shows (<c>InfoBoxShipRoute +0x1b08</c>), none before the first.
    /// </summary>
    public EntityId PreviewShip => previewShip;

    // InfoBoxShip::Update S 0063c100 / InfoBoxShipRoute::Update S 0063cb70
    void RefreshShips(InfoBoxContent content)
    {
        if (content.Ship is not { } c) return;
        if (content.Kind == SelectionKind.Ship)
        {
            SetCountedList("itemContainer", c.Goods);
            SetCountedList("settlerContainer", c.Settlers);
            if (members.GetValueOrDefault("tabControl") is { } shipTabs) shipTabs.Visible = true;
            return;
        }
        if (members.GetValueOrDefault("textState") is UiNode { Label: { } state }) state.Text = c.StateKey;
        var picShip = members.GetValueOrDefault("picShip");
        var tabs = members.GetValueOrDefault("tabControl");
        var exp = members.GetValueOrDefault("expCont");
        var military = members.GetValueOrDefault("militaryCont");
        if (c.Mode == ShipRouteMode.None)
        {
            // no ship of the local player: the headline !NO SHIP, the picture and the three parts hidden
            foreach (var m in new[] { picShip, tabs, exp, military })
                if (m is not null) m.Visible = false;
            return;
        }
        if (c.Ship != previewShip && picShip is UiNode pic && pic.ShapeNode is { } shape)
        {
            // drawn once per ship into a 128 × 128 picture (RenderShipPreview S 0068cb60: the ship's world box framed as the
            // selection picture frames an object), bound to picShip; the cache is reset when the box opens (S 0063c570)
            if (Renderer?.Layer<CharacterLayer>() is { } characters
                && WorldPicks.ShipBounds(characters, c.Ship.Value, Sadk.Presentation.Rendering.PresentationClock.Current.Game) is { } box)
            {
                if (shipPreview is null)
                {
                    shipPreview = new CatapultTargetPreview(Renderer, InfoBoxShips.PreviewSize) { Name = "ShipPreview" };
                    AddChild(shipPreview);
                }
                if (shipPreview.DrawBounds(box, $"ship {c.Ship}")) SetShapeTexture(shape, shipPreview.GetTexture());
            }
            previewShip = c.Ship;
        }
        var (transport, expedition, sea) = element is { } e ? InfoBoxShips.Widths(e, layoutSize.X) : (layoutSize.X, layoutSize.X, layoutSize.X);
        switch (c.Mode)
        {
            case ShipRouteMode.Transport:
                SetCountedList("itemContainer", c.Goods);
                SetCountedList("settlerContainer", c.Settlers);
                SetBoxWidth(transport);
                ShowPart(tabs, exp, military);
                break;
            case ShipRouteMode.Military:
                SetCountedList("militarySoldiers", c.Soldiers);
                SetBoxWidth(sea);
                ShowPart(military, tabs, exp);
                break;
            default:
                SetCountedList("expGoods", c.ExpeditionGoods);
                if (members.GetValueOrDefault("expSettler") is UiGoodButton settler)
                {
                    if (c.ExpeditionSettler is { } s)
                    {
                        var (icon, tip) = Look(s);
                        settler.Set(s, false, icon, tip);
                    }
                    else settler.Clear();
                }
                SetBoxWidth(expedition);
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

    // a list written in full when its entries change (GoodList::SetEntries S 00649100), one key per list
    void SetCountedList(string name, IReadOnlyList<GoodSlot> entries)
    {
        if (members.GetValueOrDefault(name) is not UiGoodList list) return;
        var key = string.Join(",", entries.Select(e => $"{e.Good?.Key}:{e.Amount}:{e.Max}:{e.Arrow}:{e.NotAvailable}:{e.Moving}:{e.Unit?.Value}"));
        if (shipListKeys.TryGetValue(name, out var old) && old == key) return;
        shipListKeys[name] = key;
        list.SetEntries(entries, Look);
    }
}
