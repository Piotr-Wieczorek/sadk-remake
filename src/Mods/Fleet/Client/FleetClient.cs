using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Fleet;

/// <summary>
/// The fleet's client part: the dock and undock buttons (<see cref="FleetClient"/>) and the sea route's box of every
/// ship of the player on the route (<see cref="RouteShips"/>), all on core.game's opened surface.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx) => ctx.Own(FleetClient.Register());

    public void OnUnload(ModContext ctx) { }
}

/// <summary>
/// The fleet's buttons: <c>fleet.dock</c> on the ship box (a ship off the routes) and the sea route's box (the ship the box
/// shows), which sends the mod's command <see cref="Dock"/>; on a docked ship the button shows <c>fleet.undock</c>, which sends
/// the same command (it undocks a docked ship). Only the local player's finished ships.
/// </summary>
public static class FleetClient
{
    /// <summary>
    /// The buttons' names (and the texts of their tooltips, <c>!fleet.dock</c>, <c>!fleet.undock</c>).
    /// </summary>
    public const string DockAction = "fleet.dock", UndockAction = "fleet.undock";

    /// <summary>
    /// Their icons in core.game's action table (<c>&lt;actionbuttons&gt;</c>): the lighthouse (dock) and the ship (sail out).
    /// </summary>
    public static readonly (int Column, int Row) DockIcon = (0, 2), UndockIcon = (4, 2);

    /// <summary>
    /// Registers the buttons and the route box's extension; dispose the result to take all of it away.
    /// </summary>
    public static IDisposable Register()
    {
        var chosen = new ChosenShip();
        SelectionAction Button(string name, (int, int) icon) => new(name)
        {
            Tooltip = "!" + name, Icon = icon,
            Availability = s => ShipOf(s, chosen) is { } ship ? (true, 0) : (false, 1),
            // the ship asked of the thread that holds the world when the button is pressed
            Run = s =>
            {
                var (target, scene, local) = (s.Target, s.SceneTarget, s.Local);
                s.Ask(w => ShipOf(w, target, scene, local, chosen), ship =>
                {
                    if (ship is { } id) s.Send(new Dock(id.Value));
                });
            },
            Shown = s => ShipOf(s, chosen) is { } ship && s.World.TryGet<IShipView>(ship, out var v) && v.State == FleetFerry.Docked
                ? UndockAction : DockAction,
        };
        return new All(
            SelectionActions.Add(Button(DockAction, DockIcon), SelectionKind.Ship, SelectionKind.ShipRoute),
            SelectionActions.Register(Button(UndockAction, UndockIcon)),
            InfoBoxes.ExtendContent(SelectionKind.ShipRoute, (world, target, local, content) => RouteShips.Read(world, target, local, content, chosen)),
            InfoBoxes.Extend(SelectionKind.ShipRoute, part => part is ShipBoxPart ? new RouteShips(chosen) : null));
    }

    /// <summary>
    /// The local player's ships on the selected sea route, in the route's order (core.game's route box,
    /// <see cref="ShipBoxContent.Ships"/>).
    /// </summary>
    [ReadsWorld]
    public static List<EntityId> OwnShipsOn(IWorldView world, EntityId route, int local)
    {
        var own = new List<EntityId>();
        if (!world.TryGet<IShipRouteView>(route, out var r)) return own;
        foreach (var id in r.Ships)
            if (world.TryGet<IShipView>(id, out var s) && s.Owner == local) own.Add(id);
        return own;
    }

    /// <summary>
    /// The ship a button acts on: the selected ship (the ship box); on a sea route the ship its box shows: the one chosen in
    /// the box, else the one clicked in the world (<see cref="MenuSelection.SceneTarget"/>), else the first; null when it is no
    /// finished ship of the local player.
    /// </summary>
    [ReadsWorld]
    public static EntityId? ShipOf(MenuSelection s, ChosenShip chosen) => ShipOf(s.World, s.Target, s.SceneTarget, s.Local, chosen);

    /// <summary>
    /// <see cref="ShipOf(MenuSelection, ChosenShip)"/> for a selection given by its values: the selected object, the object
    /// clicked in the world and the local player. It reads the world: for the thread that holds it (a button's availability,
    /// a question).
    /// </summary>
    [ReadsWorld]
    public static EntityId? ShipOf(IWorldView w, SelectionTarget target, SelectionTarget scene, int local, ChosenShip chosen)
    {
        EntityId id;
        if (target.Kind == GameSelection.Ship) id = target.Id;
        else if (target.Kind == GameSelection.ShipRoute)
        {
            var own = OwnShipsOn(w, target.Id, local);
            if (own.Count == 0) return null;
            var (ship, route) = chosen.Both;
            id = own.Contains(ship) && route == target.Id ? ship
                : scene.Kind == GameSelection.Ship && own.Contains(scene.Id) ? scene.Id : own[0];
        }
        else return null;
        return w.TryGet<IShipView>(id, out var v) && v.Owner == local && v.Finished ? id : null;
    }

    // disposes its handles once, the last first
    sealed class All(params IDisposable[] handles) : IDisposable
    {
        IDisposable[]? handles = handles;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref handles, null) is not { } h) return;
            for (int i = h.Length - 1; i >= 0; i--) h[i].Dispose();
        }
    }
}

/// <summary>
/// The ship chosen in a sea route's box, and its route (one per registration: the buttons and the box share it). The main
/// thread sets it (a click in the box) and the thread that holds the world reads it (the buttons' availability, the box's
/// content): both values change together.
/// </summary>
public sealed class ChosenShip
{
    sealed record Pair(EntityId Ship, EntityId Route);

    volatile Pair pair = new(EntityId.None, EntityId.None);

    public EntityId Ship => pair.Ship;

    public EntityId Route => pair.Route;

    /// <summary>
    /// The ship and its route as they were set together.
    /// </summary>
    public (EntityId Ship, EntityId Route) Both => pair is var p ? (p.Ship, p.Route) : default;

    /// <summary>
    /// Chooses <paramref name="ship"/> on <paramref name="route"/>.
    /// </summary>
    public void Set(EntityId ship, EntityId route) => pair = new Pair(ship, route);
}

/// <summary>
/// What the sea route's box knows of the route's ships, read with the box's content on the thread that holds the world
/// (<see cref="RouteShips.Read"/>): the local player's ships on the route in the route's order, each with the text keys of
/// its name and its state.
/// </summary>
public sealed class RouteShipsShown
{
    public List<(EntityId Ship, string? NameKey, string StateKey)> Ships { get; } = new();
}

/// <summary>
/// The sea route's box of every ship (an extension of core.game's box, <see cref="InfoBoxes.Extend"/>, with a reader of its
/// content, <see cref="InfoBoxes.ExtendContent"/>): with two or more of the local player's ships on the route a row of
/// numbered buttons over the ship's picture, one per ship in the route's order, its tooltip the ship's name and its state; a
/// click shows that ship in the box (<see cref="ShipShown.ShowShip"/>): its picture, its cargo or expedition, and the dock
/// button acts on it. The box first shows the ship clicked in the world. With one ship the box is the original's.
/// </summary>
public sealed class RouteShips(ChosenShip chosen) : InfoBoxExtension
{
    const string Row = "fleetShips";

    /// <summary>
    /// The buttons' size and gap, in pixels.
    /// </summary>
    public const float ButtonSize = 22, Gap = 3;

    List<EntityId> drawn = new();
    EntityId drawnShown = EntityId.None;
    bool opened;

    List<(EntityId Ship, string? NameKey, string StateKey)> ShipsShown => Part.Shown.Extra<RouteShipsShown>().Ships;

    /// <summary>
    /// The local player's ships on the route, in the route's order.
    /// </summary>
    public IReadOnlyList<EntityId> Ships => ShipsShown.Select(s => s.Ship).ToList();

    /// <summary>
    /// The ship the box shows.
    /// </summary>
    public EntityId Shown => (Part as ShipBoxPart)?.Content?.Ship ?? EntityId.None;

    /// <summary>
    /// The content's reader, on the thread that holds the world: the chosen ship shown in the box when it is on the route, and
    /// the route's ships with their names and states.
    /// </summary>
    [ReadsWorld]
    public static void Read(IWorldView world, SelectionTarget target, int local, BoxContent content, ChosenShip chosen)
    {
        var ships = content.Extra<RouteShipsShown>().Ships;
        ships.Clear();
        if (content is not ShipShown { Content: { } shown } part || target.Kind != GameSelection.ShipRoute) return;
        var (ship, route) = chosen.Both;
        if (route == target.Id && shown.Ships.Contains(ship) && shown.Ship != ship) part.ShowShip(world, target, local, ship);
        var navy = world.View<INavyQueries>();
        foreach (var id in part.Content!.Ships)
            ships.Add((id, navy?.ShipNameKey(id), world.TryGet<IShipView>(id, out var s) ? InfoBoxShips.StateKey(s) : ""));
    }

    public override void Opened() => Follow();

    // a box opened (or a new route): the ship clicked in the world first (the route box opens for a clicked ship's route)
    void Follow()
    {
        var target = Part.Selection?.Target ?? Part.Shown.Target;
        if (target.Kind != GameSelection.ShipRoute || opened && chosen.Route == target.Id) return;
        opened = true;
        chosen.Set(Part.Selection?.SceneTarget is { Kind: GameSelection.Ship } scene ? scene.Id : EntityId.None, target.Id);
    }

    /// <summary>
    /// Shows ship <paramref name="index"/> of <see cref="Ships"/> in the box (the click on its button).
    /// </summary>
    public void Choose(int index)
    {
        var ships = ShipsShown;
        if (index < 0 || index >= ships.Count) return;
        chosen.Set(ships[index].Ship, chosen.Route);
    }

    public override void Refresh()
    {
        Follow();
        var ships = ShipsShown;
        if (Part.View is not { } view || view.Member("picShip") is not { } picture) return;
        var row = picture.GetNodeOrNull<HBoxContainer>(Row);
        var ids = ships.Select(s => s.Ship).ToList();
        if (row is not null && ids.SequenceEqual(drawn) && Shown == drawnShown) return;
        drawn = ids;
        drawnShown = Shown;
        if (row is null)
        {
            row = new HBoxContainer { Name = Row, MouseFilter = Control.MouseFilterEnum.Ignore, Position = new Vector2(Gap, Gap) };
            row.AddThemeConstantOverride("separation", (int)Gap);
            picture.AddChild(row);
        }
        foreach (var c in row.GetChildren()) c.QueueFree();
        row.Visible = ships.Count > 1;
        for (int i = 0; i < ships.Count && ships.Count > 1; i++)
        {
            int index = i;
            string name = ships[i].NameKey is { } key ? Locale.Fetch(key) : $"{ships[i].Ship.Value}";
            string state = ships[i].StateKey;
            var button = new Button
            {
                Text = $"{i + 1}", ToggleMode = true, ButtonPressed = ships[i].Ship == drawnShown, FocusMode = Control.FocusModeEnum.None,
                CustomMinimumSize = new Vector2(ButtonSize, ButtonSize), TooltipText = state.Length > 0 ? $"{name}\n{Locale.Fetch(state)}" : name,
                ThemeTypeVariation = ThemeVariations.RadialMenuButton,
            };
            button.Pressed += () => Choose(index);
            row.AddChild(button);
        }
    }
}
