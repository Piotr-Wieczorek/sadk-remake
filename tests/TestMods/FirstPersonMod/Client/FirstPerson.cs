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
/// The first-person mod's client part (idea 10 of the accessibility pass, the maintainer's: "walk, jump, sprint, swim, dive;
/// fog of war blocks entry"): its keys on the keys tab (<see cref="InputActions.Declare"/>) and its view in every match
/// (<see cref="MatchParts.Register(string, Func{MatchContext, IDisposable?})"/>), on the opened surface only.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx)
    {
        foreach (var (action, key) in FirstPersonView.Keys)
            if (InputActions.Declare(action, new InputEvent[] { new InputEventKey { PhysicalKeycode = key } }))
                ctx.Own(new Removal(action));
        ctx.Own(MatchParts.Register(FirstPersonView.Id, c =>
        {
            var view = new FirstPersonView(c);
            c.Renderer.AddChild(view);
            return view.Installed;
        }));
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
/// trees, stones and buildings (<see cref="MapWalkWorld"/>). The map objects fade near the eye (<see cref="ObjectLayer.NearFade"/>)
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
    /// The distance from the eye within which the map objects fade out while inside (<see cref="ObjectLayer.NearFade"/>).
    /// </summary>
    public const float FadeDistance = 2.5f;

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
        if (c.Renderer.Layer<ObjectLayer>() is { } objects) objects.NearFade = FadeDistance;
        Pose();
        GD.Print($"firstperson: inside at ({at.X:0.0}, {at.Y:0.00}, {at.Z:0.0}), looking {yaw:0.00}");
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
        if (IsInstanceValid(c.Renderer) && c.Renderer.Layer<ObjectLayer>() is { } objects) objects.NearFade = 0;
        pointer?.Dispose();
        hud?.Dispose();
        camera?.Dispose();
        pointer = hud = camera = null;
        GD.Print("firstperson: left");
    }

    /// <summary>
    /// The walker's world in the match: the map's geometry, the fog of war's shown cells, the trees' and stones' posts of
    /// <paramref name="posts"/> (<see cref="PostsOf"/>) and the buildings' boxes (<see cref="IBuildingPlaces.WorldBounds"/>)
    /// near the body.
    /// </summary>
    public static MapWalkWorld WorldOf(MatchContext c, PostIndex posts)
    {
        var g = c.Geometry;
        var fog = c.Renderer.Services.Get<IFogOfWar>();
        var places = c.Renderer.Services.Get<IBuildingPlaces>();
        var near = new List<EntityId>();
        var boxes = new List<Aabb>();
        return new MapWalkWorld(g,
            (x, y) => fog?.ShowsCell(x, y) ?? true,
            (p, distance) => posts.Near(p, distance),
            (p, distance) =>
            {
                boxes.Clear();
                if (places is null || g.CellAt(p.X, p.Z) is not { } cell) return boxes;
                int r = (int)MathF.Ceiling(distance / 6f) + 1;
                near.Clear();
                c.World.Query(EntityKind.Building, new GridRect(cell.X - r, cell.Y - r, cell.X + r, cell.Y + r), near);
                foreach (var id in near)
                    if (places.WorldBounds(id.Value) is { } box) boxes.Add(box);
                return boxes;
            });
    }

    /// <summary>
    /// The posts of the map's objects as the renderer draws them (<see cref="ObjectLayer.Records"/>, <see cref="Post.Of"/>).
    /// </summary>
    public static IEnumerable<Post> PostsOf(ObjectLayer objects)
    {
        foreach (var r in objects.Records)
            if (r.Visual is { } v && Post.Of(r.Kind, r.Transform, v.Bounds) is { } post) yield return post;
    }

    void RefreshPosts(bool force = false)
    {
        postsAge += c.Renderer.Clock.RealDelta;
        if (!force && postsAge < PostsEvery) return;
        postsAge = 0;
        posts.Fill(c.Renderer.Layer<ObjectLayer>() is { } objects ? PostsOf(objects) : Array.Empty<Post>());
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
        if (e.IsAction(CurrentMatch.PauseAction)) return;
        if (e.IsActionPressed("ui_cancel"))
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
