using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;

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
/// <item><description><c>core.game.hover {x, y}</c>: the street preview follows this cell instead of the cursor (−1 the
/// cursor again).</description></item>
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

    [Handler("core.game.hover")]
    void Hover(CellParams p)
    {
        if (match.Build is { } b) b.HoverOverride = p.X >= 0 && p.Y >= 0 ? new MapPos(p.X, p.Y) : MapPos.None;
    }
}

/// <summary>
/// A cell of the map.
/// </summary>
public sealed record CellParams(int X = -1, int Y = -1);

/// <summary>
/// An action button (1..4) and whether a confirmation it opens is answered yes.
/// </summary>
public sealed record ActionParams(int Button, bool Confirm = false);

/// <summary>
/// An interface script file.
/// </summary>
public sealed record ScriptParams(string File);

/// <summary>
/// The confirmation's answer.
/// </summary>
public sealed record ConfirmParams(bool Yes = true);
