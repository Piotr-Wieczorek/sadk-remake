using Core.Game.Map;
using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// How tests and unattended runs drive a match's interface as a player would (docs/development.md, "Unattended runs"): the
/// interface script of <c>core.game.uiscript</c> (intents at their ticks) and the mouse of <c>core.game.pointer</c> (onto a
/// cell's point, a settler, a ship, a sea route's buoy, a widget or a screen point, and a left click there through the
/// viewport's input). No player's input reaches it; the build mode (<see cref="BuildController.Automation"/>) steps its
/// script every frame.
/// </summary>
public sealed class UiAutomation
{
    readonly Node owner;
    readonly MapRenderer renderer;
    readonly ISimHost host;
    readonly IntentEmitter intents;
    readonly int local;
    readonly Queue<(int Tick, string Intent)> script = new();

    /// <param name="owner">the node whose viewport the mouse moves in (the build mode)</param>
    /// <param name="renderer">the match's map renderer (the camera, the map, the characters)</param>
    /// <param name="host">the tick driver whose world's tick and views are read</param>
    /// <param name="intents">where the script's intents go</param>
    /// <param name="local">the local player</param>
    public UiAutomation(Node owner, MapRenderer renderer, ISimHost host, IntentEmitter intents, int local)
    {
        this.owner = owner;
        this.renderer = renderer;
        this.host = host;
        this.intents = intents;
        this.local = local;
    }

    /// <summary>
    /// An unattended run's interface script (<c>core.game.uiscript {file}</c>): one intent per line, <c>&lt;tick&gt; &lt;intent&gt;</c>
    /// (<c>30 core.game.street?x=46&amp;y=55</c>), emitted once the world has run that tick; <c>#</c> starts a comment. The
    /// command line's <c>--emit</c> runs before the first tick, when the session still drops commands. The number of intents
    /// waiting.
    /// </summary>
    public int RunScript(string path)
    {
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(' ', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out int tick)) script.Enqueue((tick, parts[1]));
            else GD.PrintErr($"core.game.uiscript: {path}: not \"<tick> <intent>\": {line}");
        }
        return script.Count;
    }

    /// <summary>
    /// One frame: the script's intents whose tick the world has reached, in order.
    /// </summary>
    public void Step()
    {
        while (script.Count > 0 && host.World.Tick >= script.Peek().Tick)
        {
            var (tick, intent) = script.Dequeue();
            GD.Print($"core.game.uiscript: tick {host.World.Tick} (at {tick}): {intent}");
            intents.Emit(Intent.Parse(intent, "core.game.uiscript"));
        }
    }

    /// <summary>
    /// Moves the mouse onto a point of the world (<c>core.game.pointer {x, y, up, settler}</c>): a cell's point raised by
    /// <paramref name="up"/>, or, with <paramref name="settler"/>, the bounding sphere's centre of the first drawn settler of
    /// the local player of that type. The point on the screen, or null when there is none.
    /// </summary>
    public Vector2? PointAt(MapPos c, float up, SettlerType? settler)
    {
        if (renderer.Map is not { } map || owner.GetViewport().GetCamera3D() is not { } camera) return null;
        Vector3? at = null;
        if (settler is { } type && renderer.Services.Get<Characters.ICharacterPlaces>() is { } characters)
        {
            foreach (var r in characters.Records)
                if (r.Drawn && r.Visual is { } v && v.Look.Levels.Length > 0 && host.World.TryGet<ISettlerView>(new EntityId(r.Id), out var s)
                    && s.Owner == local && s.SettlerType == type)
                {
                    at = r.Transform.Origin + HoverPicks.Sphere(v.Look.Levels[0].Positions).Centre;
                    break;
                }
        }
        else if (!c.IsNone)
        {
            var p = map.Geometry.CellCenter(c);
            p.Y = map.Geometry.HeightAt(p.X, p.Z) + up;
            at = p;
        }
        return at is { } point ? WarpTo(camera, point) : null;
    }

    /// <summary>
    /// Moves the mouse onto a ship (<c>core.game.pointer {ship}</c>): its id, or <c>own</c> for the local player's first ship; the
    /// point is the centre of its hull's box (<see cref="WorldPicks.ShipBounds"/>). The point on the screen, or null.
    /// </summary>
    public Vector2? PointAtShip(string ship)
    {
        if (renderer.Services.Get<Characters.ICharacterPlaces>() is not { } characters || owner.GetViewport().GetCamera3D() is not { } camera) return null;
        foreach (var r in characters.Records)
        {
            if (r.Spec.Family != Characters.CharacterFamily.Ship || r.Visual is not { } v || v.Look.Levels.Length == 0) continue;
            bool wanted = long.TryParse(ship, out var id) ? r.Id == id
                : ship == "own" && host.World.TryGet<IShipView>(new EntityId(r.Id), out var view) && view.Owner == local;
            if (!wanted) continue;
            // the hull's box centre in the world (the ship's drawn place)
            if (WorldPicks.ShipBounds(characters, r.Id, renderer.Clock.Game) is not { } box) return null;
            return WarpTo(camera, box.GetCenter());
        }
        return null;
    }

    /// <summary>
    /// Moves the mouse onto a sea route's buoy (<c>core.game.pointer {route, end}</c>): the centre of its box. The point on the
    /// screen, or null.
    /// </summary>
    public Vector2? PointAtBuoy(EntityId route, int end)
    {
        if (owner.GetViewport().GetCamera3D() is not { } camera
            || WorldPicks.Bounds(renderer, new MapObjectPickList.Entry(MapObjectPickList.BuoyKind, route, end)) is not { } box) return null;
        return WarpTo(camera, box.GetCenter());
    }

    /// <summary>
    /// Moves the mouse onto the centre of the first shown control named <paramref name="name"/> (<c>core.game.pointer {widget}</c>:
    /// a layout member's name, or a build menu button's building key). The point, or null when none is shown.
    /// </summary>
    public Vector2? PointAtWidget(string name)
    {
        if (owner.GetTree().Root.FindChildren(name, "Control", true, false).OfType<Control>().FirstOrDefault(w => w.IsVisibleInTree()) is not { } c)
            return null;
        var centre = c.GetGlobalRect().GetCenter();
        owner.GetViewport().WarpMouse(centre);
        return centre;
    }

    /// <summary>
    /// Moves the mouse onto a point of the screen (<c>core.game.pointer {sx, sy}</c>, the window's pixels).
    /// </summary>
    public Vector2 PointAtScreen(Vector2 at)
    {
        owner.GetViewport().WarpMouse(at);
        return at;
    }

    /// <summary>
    /// A left click at a screen point through the viewport's input (a press and a release), as a player's click arrives.
    /// </summary>
    public void MouseClick(Vector2 at)
    {
        var viewport = owner.GetViewport();
        viewport.WarpMouse(at);
        foreach (bool down in new[] { true, false })
            viewport.PushInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at, ButtonMask = down ? MouseButtonMask.Left : 0,
            });
        GD.Print($"core.game.pointer: left click at {at}");
    }

    Vector2? WarpTo(Camera3D camera, Vector3 point)
    {
        if (camera.IsPositionBehind(point)) return null;
        var screen = camera.UnprojectPosition(point);
        owner.GetViewport().WarpMouse(screen);
        return screen;
    }
}
