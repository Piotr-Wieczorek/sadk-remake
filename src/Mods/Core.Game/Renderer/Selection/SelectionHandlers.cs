using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Engine.Content;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The selection's intents (docs/remake/mods.md §11a.2): how the action buttons' hotkeys reach the match, and how a test or
/// an unattended run drives the world clicks, the buttons and street placement.
/// <list type="bullet">
/// <item><description><c>core.game.select {x, y}</c>: a left click on the cell as the mode takes it (mode 1 selects what lies
/// there or opens the build menu or the create-flag box; mode 3 extends the street).</description></item>
/// <item><description><c>core.game.action {button, confirm?}</c>: action button 1..4 pressed (the hotkeys 1..4); with
/// <c>confirm</c> a confirmation it opens is answered yes.</description></item>
/// <item><description><c>core.game.street {x, y}</c>: the local player's flag on the cell selected and its "build street"
/// action run (street placement starts there).</description></item>
/// <item><description><c>core.game.cancel</c>: a right click on the world.</description></item>
/// <item><description><c>core.game.confirm {yes}</c>: the confirmation answered.</description></item>
/// <item><description><c>core.game.uiscript {file}</c>: these intents at their ticks
/// (<see cref="BuildMode.BuildController.RunScript"/>).</description></item>
/// <item><description><c>core.game.pointer {x, y, up, settler, sx, sy, widget, ship, route, end, click}</c>: moves the mouse onto
/// a cell's point (raised by <c>up</c>), onto the first drawn own settler of a type, onto a screen point, onto the centre of
/// the first shown widget of a name, onto a ship or onto a sea route's buoy (<see cref="PointerParams"/>), for the tooltips in
/// unattended runs; with <c>click</c> it then clicks there with the left button through the viewport's input, as a player's
/// click arrives;</description></item>
/// <item><description><c>core.game.hover {x, y}</c>: the street preview follows this cell instead of the cursor (−1 the
/// cursor again).</description></item>
/// <item><description><c>core.game.infoboxtab {page}</c>: a click on the info box's tab button <c>page</c> (the store's
/// soldier tab is page 1), when the box has that button and it is shown.</description></item>
/// </list>
/// <code><![CDATA[
/// "--emit=core.game.match?map=MP_2P_steinfjord;core.game.street?x=46&y=55;core.game.select?x=50&y=55;core.game.hover?x=52&y=58"
/// ]]></code>
/// </summary>
public sealed class SelectionHandlers
{
    readonly CurrentMatch match;

    public SelectionHandlers(CurrentMatch match) => this.match = match;

    [Handler("core.game.select")]
    void Select(CellParams p)
    {
        if (match.Build is not { } b) return;
        b.Click(new MapPos(p.X, p.Y));
        var s = b.Selection;
        GD.Print($"core.game.select: ({p.X}, {p.Y}): mode {s.Mode}, kind {s.Kind}, target {s.Target.Kind} {s.Target.Id}, actions [{string.Join(", ", s.Actions)}]");
    }

    [Handler("core.game.action")]
    void Action(ActionParams p)
    {
        if (match.Build is not { } b) return;
        int action = b.Selection.Press(p.Button - 1);
        // a mouse click: after the action, Button::OnClicked S 004b12d0's sound and the panel's OnChildClicked S 005f0550
        if (p.Click) b.Panel?.OnChildClicked();
        if (p.Confirm && b.Selection.PendingConfirmation != 0) b.Selection.Confirm(true);
        GD.Print($"core.game.action: button {p.Button}: action {action}, mode {b.Selection.Mode}");
    }

    [Handler("core.game.street")]
    void Street(CellParams p)
    {
        if (match.Build is not { } b) return;
        var s = b.Selection;
        if (s.Mode != 1) b.RightClick();
        b.Click(new MapPos(p.X, p.Y));
        if (s.Kind == SelectionKind.Flag) s.Execute(GameActions.FlagBuildStreet);
        GD.Print($"core.game.street: ({p.X}, {p.Y}): mode {s.Mode}, waypoints {s.Street?.Waypoints.Count ?? 0}");
    }

    [Handler("core.game.cancel")]
    void Cancel() => match.Build?.RightClick();

    [Handler("core.game.confirm")]
    void Confirm(ConfirmParams p) => match.Build?.Selection.Confirm(p.Yes);

    [Handler("core.game.uiscript")]
    void Script(ScriptParams p)
    {
        if (match.Build is not { } b) return;
        try { GD.Print($"core.game.uiscript: {p.File}: {b.RunScript(p.File)} intents"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PrintErr($"core.game.uiscript: {p.File}: {e.Message}"); }
    }

    [Handler("core.game.infoboxtab")]
    void InfoBoxTab(TabParams p)
    {
        bool clicked = match.Build?.Box?.ClickTab(p.Page) ?? false;
        GD.Print($"core.game.infoboxtab: page {p.Page}: {(clicked ? "selected" : "no such shown tab")}");
    }

    [Handler("core.game.hover")]
    void Hover(CellParams p)
    {
        if (match.Build is { } b) b.HoverOverride = p.X >= 0 && p.Y >= 0 ? new MapPos(p.X, p.Y) : MapPos.None;
    }

    [Handler("core.game.pointer")]
    void Pointer(PointerParams p)
    {
        if (match.Build is not { } b) return;
        Vector2? at;
        if (p.Widget.Length > 0)
        {
            // the first shown widget of the name (a layout member's name, or a build menu button's building key)
            if (b.GetTree().Root.FindChildren(p.Widget, "Control", true, false).OfType<Control>().FirstOrDefault(w => w.IsVisibleInTree()) is { } c)
            {
                var centre = c.GetGlobalRect().GetCenter();
                b.GetViewport().WarpMouse(centre);
                GD.Print($"core.game.pointer: widget {p.Widget} at {centre}");
                at = centre;
            }
            else
            {
                GD.Print($"core.game.pointer: no shown widget {p.Widget}");
                return;
            }
        }
        else if (p.Sx >= 0 && p.Sy >= 0)
        {
            at = new Vector2(p.Sx, p.Sy);
            b.GetViewport().WarpMouse(at.Value);
            GD.Print($"core.game.pointer: screen ({p.Sx}, {p.Sy})");
        }
        else if (p.Ship.Length > 0)
        {
            at = b.PointAtShip(p.Ship);
            GD.Print($"core.game.pointer: ship {p.Ship}: {(at is { } s ? s.ToString() : "nothing on the screen")}");
        }
        else if (p.Route >= 0)
        {
            at = b.PointAtBuoy(new EntityId(p.Route), p.End);
            GD.Print($"core.game.pointer: buoy {p.End} of route {p.Route}: {(at is { } s ? s.ToString() : "nothing on the screen")}");
        }
        else
        {
            SettlerType? type = Enum.TryParse<SettlerType>(p.Settler, true, out var t) ? t : null;
            at = b.PointAt(p.X >= 0 && p.Y >= 0 ? new MapPos(p.X, p.Y) : MapPos.None, p.Up, type);
            GD.Print($"core.game.pointer: ({p.X}, {p.Y}) up {p.Up} settler {p.Settler}: {(at is { } s ? s.ToString() : "nothing on the screen")}");
        }
        if (p.Click && at is { } point) b.MouseClick(point);
    }
}

/// <summary>
/// Where <c>core.game.pointer</c> puts the mouse: a cell's point raised by <c>Up</c> world units, the first drawn own settler of
/// the type <c>Settler</c> (<c>worker</c>, <c>constructor</c>, <c>carrier</c>, <c>soldier</c>, <c>specialist</c>), a point of the
/// screen (<c>Sx</c>, <c>Sy</c> in the window's pixels: a widget's tooltip), the centre of the first shown control named
/// <c>Widget</c>, the ship <c>Ship</c> (its id, or <c>own</c> for the local player's first ship) or the buoy <c>End</c> (0 the
/// path's first cell, 1 its last) of the sea route <c>Route</c>; <c>Click</c> clicks there.
/// </summary>
public sealed record PointerParams(int X = -1, int Y = -1, float Up = 0, string Settler = "", float Sx = -1, float Sy = -1, string Widget = "",
    string Ship = "", int Route = -1, int End = 0, bool Click = false);

/// <summary>
/// A tab page of the info box.
/// </summary>
public sealed record TabParams(int Page = 0);

/// <summary>
/// A cell of the map.
/// </summary>
public sealed record CellParams(int X = -1, int Y = -1);

/// <summary>
/// An action button (1..4), whether a confirmation it opens is answered yes, and whether it came from a mouse click on the
/// panel's button (then the click sound and the panel's fade follow the action, <c>ActionButton::OnClick</c> S 006243c0) rather
/// than from a hotkey or a script.
/// </summary>
public sealed record ActionParams(int Button, bool Confirm = false, bool Click = false);

/// <summary>
/// An interface script file.
/// </summary>
public sealed record ScriptParams(string File);

/// <summary>
/// The confirmation's answer.
/// </summary>
public sealed record ConfirmParams(bool Yes = true);
