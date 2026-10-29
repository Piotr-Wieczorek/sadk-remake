using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Fleet;

/// <summary>
/// The fleet's client part (idea 3): the dock and undock buttons (<see cref="FleetClient"/>) and the sea route's box of every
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
            Command = s => ShipOf(s, chosen) is { } ship ? new Dock(ship.Value) : null,
            Shown = s => ShipOf(s, chosen) is { } ship && s.World.TryGet<IShipView>(ship, out var v) && v.State == FleetFerry.Docked
                ? UndockAction : DockAction,
        };
        return new All(
            SelectionActions.Add(Button(DockAction, DockIcon), SelectionKind.Ship, SelectionKind.ShipRoute),
            SelectionActions.Register(Button(UndockAction, UndockIcon)),
            InfoBoxes.Extend(SelectionKind.ShipRoute, part => part is ShipBoxPart ? new RouteShips(chosen) : null));
    }

    /// <summary>
    /// The local player's ships on the selected sea route, in the route's order (core.game's route box,
    /// <see cref="ShipBoxContent.Ships"/>).
    /// </summary>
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
    public static EntityId? ShipOf(MenuSelection s, ChosenShip chosen)
    {
        var w = s.World;
        EntityId id;
        if (s.Target.Kind == GameSelection.Ship) id = s.Target.Id;
        else if (s.Target.Kind == GameSelection.ShipRoute)
        {
            var own = OwnShipsOn(w, s.Target.Id, s.Local);
            if (own.Count == 0) return null;
            id = own.Contains(chosen.Ship) && chosen.Route == s.Target.Id ? chosen.Ship
                : s.SceneTarget.Kind == GameSelection.Ship && own.Contains(s.SceneTarget.Id) ? s.SceneTarget.Id : own[0];
        }
        else return null;
        return w.TryGet<IShipView>(id, out var ship) && ship.Owner == s.Local && ship.Finished ? id : null;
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
/// The ship chosen in a sea route's box, and its route (one per registration: the buttons and the box share it).
/// </summary>
public sealed class ChosenShip
{
    public EntityId Ship { get; set; } = EntityId.None;

    public EntityId Route { get; set; } = EntityId.None;
}

/// <summary>
/// The sea route's box of every ship (an extension of core.game's box, <see cref="InfoBoxes.Extend"/>): with two or more of the
/// local player's ships on the route a row of numbered buttons over the ship's picture, one per ship in the route's order,
/// its tooltip the ship's name and its state; a click shows that ship in the box (<see cref="ShipBoxPart.ShowShip"/>): its
/// picture, its cargo or expedition, and the dock button acts on it. The box first shows the ship clicked in the world.
/// With one ship the box is the original's.
/// </summary>
public sealed class RouteShips(ChosenShip chosen) : InfoBoxExtension
{
    const string Row = "fleetShips";

    /// <summary>
    /// The buttons' size and gap, in pixels.
    /// </summary>
    public const float ButtonSize = 22, Gap = 3;

    readonly List<(EntityId Ship, string Tip)> ships = new();
    List<EntityId> drawn = new();
    EntityId drawnShown = EntityId.None;
    bool opened;

    /// <summary>
    /// The local player's ships on the route, in the route's order.
    /// </summary>
    public IReadOnlyList<EntityId> Ships => ships.Select(s => s.Ship).ToList();

    /// <summary>
    /// The ship the box shows.
    /// </summary>
    public EntityId Shown => (Part as ShipBoxPart)?.Content?.Ship ?? EntityId.None;

    public override void Update(IWorldView world, SelectionTarget target, int local)
    {
        ships.Clear();
        if (Part is not ShipBoxPart { Content: { } content } part || target.Kind != GameSelection.ShipRoute) return;
        if (!opened || chosen.Route != target.Id)
        {
            // a box opened (or a new route): the ship clicked in the world first (the route box opens for a clicked ship's route)
            opened = true;
            chosen.Route = target.Id;
            chosen.Ship = Part.Selection?.SceneTarget is { Kind: GameSelection.Ship } scene ? scene.Id : EntityId.None;
        }
        if (content.Ships.Contains(chosen.Ship) && content.Ship != chosen.Ship) part.ShowShip(world, target, local, chosen.Ship);
        var navy = world.View<INavyQueries>();
        foreach (var id in part.Content!.Ships)
        {
            string name = navy?.ShipNameKey(id) is { } key ? Locale.Fetch(key) : $"{id.Value}";
            string state = world.TryGet<IShipView>(id, out var s) ? InfoBoxShips.StateKey(s) : "";
            ships.Add((id, state.Length > 0 ? $"{name}\n{Locale.Fetch(state)}" : name));
        }
    }

    /// <summary>
    /// Shows ship <paramref name="index"/> of <see cref="Ships"/> in the box (the click on its button).
    /// </summary>
    public void Choose(int index)
    {
        if (index < 0 || index >= ships.Count) return;
        chosen.Ship = ships[index].Ship;
    }

    public override void Refresh()
    {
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
            var button = new Button
            {
                Text = $"{i + 1}", ToggleMode = true, ButtonPressed = ships[i].Ship == drawnShown, FocusMode = Control.FocusModeEnum.None,
                CustomMinimumSize = new Vector2(ButtonSize, ButtonSize), TooltipText = ships[i].Tip,
                ThemeTypeVariation = ThemeVariations.RadialMenuButton,
            };
            button.Pressed += () => Choose(index);
            row.AddChild(button);
        }
    }
}
