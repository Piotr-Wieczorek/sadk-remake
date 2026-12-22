using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.FogOfWar;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace FirstPersonMod;

/// <summary>
/// The first-person mod's client part (walk, jump, sprint, swim and dive; the fog of war blocks entry): its keys on the keys
/// tab (<see cref="InputActions.Declare"/>) and its view in every match
/// (<see cref="MatchParts.Registry"/>), on the opened surface only.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx)
    {
        foreach (var (action, key) in FirstPersonView.Keys)
            if (InputActions.Declare(action, new InputEvent[] { new InputEventKey { PhysicalKeycode = key } }))
                ctx.Own(new Removal(action));
        ctx.Register(MatchParts.Registry, FirstPersonView.Id, c =>
        {
            var view = new FirstPersonView(c);
            c.Renderer.AddChild(view);
            return view.Installed;
        });
    }

    public void OnUnload(ModContext ctx) { }

    sealed class Removal(string action) : IDisposable
    {
        public void Dispose() => InputActions.Remove(action);
    }
}

/// <summary>
/// The first person in a match: <see cref="Toggle"/> (F7) enters at the ground point in view when the fog of war shows its cell,
/// and leaves again (as Esc does). Inside, the mod has the renderer's camera (<see cref="MatchView.TakeCamera"/>), the HUD is
/// hidden (<see cref="MatchView.HideHud"/>) and the mouse pointer captured for the mouse look
/// (<see cref="CursorMode.Request"/>); W, A, S, D walk, Shift sprints, Space jumps (rises in the water), C dives, F takes off
/// and drops (in flight Space rises and C sinks); the body is the <see cref="Walker"/> on the map's heights, stopped by the
/// trees, stones and buildings (<see cref="MapWalkWorld"/>). The map objects fade near the eye (<see cref="IObjectPlaces.NearFade"/>)
/// instead of being cut by the near plane. Under the water the screen is tinted.
/// The pause key still pauses; every other key and button is the mod's while it is inside. The end of the game or the
/// settings panel showing the HUD again (<see cref="MatchView.HudRevealed"/>) leaves the first person.
/// </summary>
public sealed partial class FirstPersonView : Node
{
    /// <summary>
    /// The mod's id: the reason of its requests and the name of its match part.
    /// </summary>
    public const string Id = "firstperson";

    public const string Toggle = "firstperson.toggle", Forward = "firstperson.forward", Back = "firstperson.back",
        Left = "firstperson.left", Right = "firstperson.right", Jump = "firstperson.jump", Sprint = "firstperson.sprint",
        Dive = "firstperson.dive", Fly = "firstperson.fly";

    /// <summary>
    /// The mod's keys with their defaults (rebindable on the keys tab).
    /// </summary>
    public static IReadOnlyList<(string Action, Key Key)> Keys => new[]
    {
        (Toggle, Key.F7), (Forward, Key.W), (Back, Key.S), (Left, Key.A), (Right, Key.D), (Jump, Key.Space), (Sprint, Key.Shift),
        (Dive, Key.C), (Fly, Key.F),
    };

    /// <summary>
    /// The mouse look's radians per pixel, the view's field of view (degrees, across) and near plane inside.
    /// </summary>
    public const float LookPerPixel = 0.003f, FieldOfView = 75f, Near = 0.05f;

    /// <summary>
    /// The distance from the eye within which the map objects fade out while inside (<see cref="IObjectPlaces.NearFade"/>): the
    /// body's reach, so what pokes into the eye (a branch, a bush) dissolves and a trunk the body stands against stays.
    /// </summary>
    public const float FadeDistance = Walker.Radius;

    /// <summary>
    /// The heights above the feet at which the body feels for walls (knee, chest and the eye), and the directions it feels in.
    /// </summary>
    static readonly float[] WallHeights = { 0.4f, 1.2f, Walker.EyeHeight + 0.1f };

    static readonly Vector3[] WallDirections = Enumerable.Range(0, 8)
        .Select(i => new Vector3(MathF.Cos(i * MathF.PI / 4), 0, MathF.Sin(i * MathF.PI / 4))).ToArray();

    /// <summary>
    /// How often the trees' and stones' posts are taken again from the map's objects (seconds of real time): trees grow and
    /// are felled.
    /// </summary>
    public const double PostsEvery = 1.0;

    readonly MatchContext c = null!;
    readonly CanvasLayer screen = new() { Name = "FirstPersonScreen", Layer = 90 };
    readonly ColorRect underwater = new() { Color = new Color(0.08f, 0.22f, 0.3f, 0.6f), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    MapWalkWorld? world;
    Walker? walker;
    readonly PostIndex posts = new();
    SolidRules? solids;
    double postsAge = double.MaxValue;
    IDisposable? camera, hud, pointer;
    float yaw, pitch;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public FirstPersonView() { }

    public FirstPersonView(MatchContext match)
    {
        c = match;
        Name = "FirstPerson";
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = WorldRenderer.CameraProcessPriority;
        underwater.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        screen.AddChild(underwater);
        AddChild(screen);
        Installed = new Removal(this);
    }

    /// <summary>
    /// What the match disposes when it closes: the first person left and the node gone.
    /// </summary>
    public IDisposable Installed { get; } = null!;

    /// <summary>
    /// Whether the first person is active.
    /// </summary>
    public bool Inside => walker is not null;

    /// <summary>
    /// The body while inside.
    /// </summary>
    public Walker? Body => walker;

    /// <summary>
    /// Enters at the free place nearest to the ground point in view (<see cref="WorldRenderer.Focus"/>,
    /// <see cref="Walker.FreePlaceNear"/>); false when the fog of war hides its cell, nothing near it is free or another owner
    /// has the camera.
    /// </summary>
    public bool Enter()
    {
        if (Inside || c.View.CameraOwner is not null) return false;
        var w = world = WorldOf(c, posts);
        RefreshPosts(force: true);
        var focus = c.Renderer.Focus;
        if (!w.MayEnter(focus.X, focus.Z))
        {
            GD.Print("firstperson: the fog of war hides the place in view");
            return false;
        }
        // the place in view may be a building's: the free place nearest to it
        if (Walker.FreePlaceNear(w, focus) is not { } at)
        {
            GD.Print("firstperson: no free place near the place in view");
            return false;
        }
        camera = c.View.TakeCamera(this);
        hud = c.View.HideHud(Id);
        pointer = CursorMode.Request(Id, CursorState.Captured);
        c.View.HudRevealed += Leave;
        var cam = c.Renderer.Camera;
        // the view looks the way the match camera looked, level
        var look = -cam.GlobalTransform.Basis.Z;
        yaw = MathF.Atan2(-look.X, -look.Z);
        pitch = 0;
        cam.Near = Near;
        cam.KeepAspect = Camera3D.KeepAspectEnum.Width;
        cam.Fov = FieldOfView;
        walker = new Walker(at, w);
        if (c.Renderer.Services.Get<IObjectPlaces>() is { } objects) objects.NearFade = FadeDistance;
        Pose();
        GD.Print($"firstperson: inside at ({at.X:0.0}, {at.Y:0.00}, {at.Z:0.0}), looking {yaw:0.00}; {posts.Count} solid objects ({solids?.Count ?? 0} rules)");
        return true;
    }

    /// <summary>
    /// Leaves the first person: the HUD, the pointer and the match camera back as they were.
    /// </summary>
    public void Leave()
    {
        if (!Inside) return;
        if (IsInstanceValid(c.View)) c.View.HudRevealed -= Leave;
        walker = null;
        underwater.Visible = false;
        if (IsInstanceValid(c.Renderer) && c.Renderer.Services.Get<IObjectPlaces>() is { } objects) objects.NearFade = 0;
        pointer?.Dispose();
        hud?.Dispose();
        camera?.Dispose();
        pointer = hud = camera = null;
        GD.Print("firstperson: left");
    }

    /// <summary>
    /// The walker's world in the match: the map's geometry, the fog of war's shown cells, the solid objects' posts of
    /// <paramref name="posts"/> (<see cref="PostsOf"/>) and the buildings' walls near the body (<see cref="WallsOf"/>).
    /// </summary>
    public static MapWalkWorld WorldOf(MatchContext c, PostIndex posts) =>
        new(c.Geometry, (x, y) => c.Renderer.Services.Get<IFogOfWar>()?.ShowsCell(x, y) ?? true, (p, distance) => posts.Near(p, distance),
            WallsOf(c));

    /// <summary>
    /// The buildings' walls (<see cref="IBuildingPlaces"/>): a body near a building (inside its turned box grown by the
    /// body's radius) overlaps it when its middle or its eye lies inside the building's pick mesh
    /// (<see cref="IBuildingPlaces.Contains"/>: the model's hollow rooms), when the pick mesh lies above its feet within its
    /// height (under eaves too low for the head), or when a ray at knee, chest or eye
    /// height in one of eight directions meets the pick mesh within the radius (<see cref="IBuildingPlaces.HitDistance"/>), so
    /// the body walks along the walls themselves and between buildings, and the eye never enters a building's mesh.
    /// </summary>
    public static WallTest WallsOf(MatchContext c)
    {
        var g = c.Geometry;
        var near = new List<EntityId>();
        return (feet, radius, height) =>
        {
            if (c.Renderer.Services.Get<IBuildingPlaces>() is not { } places || g.CellAt(feet.X, feet.Z) is not { } cell) return false;
            // the buildings whose anchor cells lie near, from the grid mirror (the main thread reads no live world)
            near.Clear();
            if (c.World.Map is { } map)
                for (int y = cell.Y - 3; y <= cell.Y + 3; y++)
                    for (int x = cell.X - 3; x <= cell.X + 3; x++)
                        if (new MapPos(x, y) is var at && map.InMap(at) && map.ObjectAt(at, EntityKind.Building) is { IsValid: true } id) near.Add(id);
            foreach (var id in near)
            {
                if (places.TurnedBounds(id.Value) is not var (world, box)) continue;
                var local = world.AffineInverse() * feet;
                float scale = world.Basis.Scale.X > 0 ? world.Basis.Scale.X : 1f, reach = radius / scale;
                if (local.Y >= box.End.Y || local.Y + height / scale <= box.Position.Y) continue;
                if (local.X < box.Position.X - reach || local.X > box.End.X + reach
                    || local.Z < box.Position.Z - reach || local.Z > box.End.Z + reach) continue;
                // inside the building's model (its hollow rooms): at the body's middle or its eye
                if (places.Contains(id.Value, feet + new Vector3(0, height * 0.5f, 0))
                    || places.Contains(id.Value, feet + new Vector3(0, MathF.Min(Walker.EyeHeight, height), 0))) return true;
                // the head's room: nothing of the building (a roof's eaves, a wall's top) above the feet within the body's height,
                // so the eye is never inside the building's mesh
                if (places.HitDistance(id.Value, feet + new Vector3(0, 0.05f, 0), Vector3.Up, height + 0.1f) is not null) return true;
                foreach (float h in WallHeights)
                {
                    if (h >= height) continue;
                    var from = feet + new Vector3(0, h, 0);
                    foreach (var dir in WallDirections)
                        if (places.HitDistance(id.Value, from, dir, radius) is not null) return true;
                }
            }
            return false;
        };
    }

    /// <summary>
    /// The posts of the map's solid objects as the renderer draws them (<see cref="IObjectPlaces.Records"/>, by
    /// <paramref name="solids"/>, <see cref="Post.Of"/>).
    /// </summary>
    public static IEnumerable<Post> PostsOf(IObjectPlaces objects, SolidRules solids)
    {
        foreach (var r in objects.Records)
            if (r.Visual is { } v && solids.ShapeOf(r.Kind, r.Element) is { } shape && Post.Of(shape, r.Transform, v.Bounds) is { } post)
                yield return post;
    }

    void RefreshPosts(bool force = false)
    {
        postsAge += c.Renderer.Clock.RealDelta;
        if (!force && postsAge < PostsEvery) return;
        postsAge = 0;
        solids ??= SolidRules.Parse(c.Render.Document(SolidRules.File));
        posts.Fill(c.Renderer.Services.Get<IObjectPlaces>() is { } objects ? PostsOf(objects, solids) : Array.Empty<Post>());
    }

    public override void _Input(InputEvent e)
    {
        if (e.IsActionPressed(Toggle) && !e.IsEcho())
        {
            GetViewport().SetInputAsHandled();
            if (Inside) Leave();
            else Enter();
            return;
        }
        if (!Inside) return;
        // the pause key stays the game's
        if (e.IsAction(InputActions.Name(CurrentMatch.PauseAction))) return;
        if (e.IsActionPressed(InputActions.Name("ui_cancel")))
        {
            GetViewport().SetInputAsHandled();
            Leave();
            return;
        }
        if (e.IsActionPressed(Fly) && !e.IsEcho() && walker is not null)
        {
            walker.Flying = !walker.Flying;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is InputEventMouseMotion m)
        {
            yaw -= m.Relative.X * LookPerPixel;
            pitch = Math.Clamp(pitch - m.Relative.Y * LookPerPixel, -1.45f, 1.45f);
        }
        // every other key and button is the mod's: none reaches the HUD, the build mode or the match camera
        if (e is InputEventMouse or InputEventKey) GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (walker is null || world is null) return;
        RefreshPosts();
        var input = new WalkInput(
            new Vector2(Strength(Right) - Strength(Left), Strength(Forward) - Strength(Back)), yaw,
            Jump: Input.IsActionPressed(Jump), Sprint: Input.IsActionPressed(Sprint), Dive: Input.IsActionPressed(Dive));
        // real time, as the match camera's: the game's speed does not hurry the walker
        walker.Step(world, input, (float)Math.Min(c.Renderer.Clock.RealDelta, 0.25));
        Pose();
    }

    static float Strength(string action) => Input.IsActionPressed(action) ? 1f : 0f;

    void Pose()
    {
        if (walker is null) return;
        if (!float.IsFinite(walker.Eye.X + walker.Eye.Y + walker.Eye.Z + yaw + pitch))
        {
            GD.PrintErr($"firstperson: the body left the world (feet {walker.Feet}, yaw {yaw}, pitch {pitch}); leaving");
            Leave();
            return;
        }
        var basis = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch);
        c.Renderer.Camera.GlobalTransform = new Transform3D(basis, walker.Eye);
        // the fog, the shadows' range and the levels of detail measure from the feet; the original's eye distance keeps the
        // fog at the world's own distances
        c.Renderer.SetView(walker.Feet, c.Renderer.ReferenceEyeDistance);
        underwater.Visible = walker.Eye.Y < world!.WaterY;
    }

    public override void _ExitTree() => Leave();

    sealed class Removal(FirstPersonView view) : IDisposable
    {
        public void Dispose()
        {
            if (!IsInstanceValid(view)) return;
            view.Leave();
            view.QueueFree();
        }
    }
}
