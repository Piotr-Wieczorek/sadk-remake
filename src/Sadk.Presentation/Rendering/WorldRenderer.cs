using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Presentation.Simulation;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// One part of a world's picture (a map's terrain, water, environment, objects; the lobby's zones and avatars; anything a
/// mod adds): made when the renderer shows its world, updated every frame, taken away before the next world. A layer
/// adds its nodes under the renderer (or its instances to <c>renderer.GetWorld3D().Scenario</c>), feeds the renderer's
/// <see cref="WorldRenderer.Environment"/> where it is the world's environment, and asks for the mirror picture through
/// <see cref="WorldRenderer.Mirror"/> where its materials read it.
/// </summary>
[ModApi]
public interface IWorldLayer
{
    /// <summary>
    /// The layer's name in reports.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Offers what the layer serves to the renderer's other layers (<see cref="WorldRenderer.Services"/>, renderer.md §2.2),
    /// before any layer of the world is shown: <c>services.Provide&lt;IFogOfWar&gt;(this)</c>. A layer offers nothing by default.
    /// </summary>
    void ProvideServices(RenderServices services) { }

    /// <summary>
    /// Builds the layer's picture of the world the renderer shows (a world-specific renderer hands its world out, as
    /// <c>MapRenderer.Map</c> does).
    /// </summary>
    void Show(WorldRenderer renderer);

    /// <summary>
    /// Takes the layer's picture away (before the next world, or when the renderer goes).
    /// </summary>
    void Clear();

    /// <summary>
    /// Every frame while the world is shown, before the environment applies the frame's light and fog; also while the
    /// game is paused. <c>delta</c> is the presentation clock's step (<see cref="PresentationClock.GameDelta"/>): scaled
    /// by the game speed, 0 while paused; what the player drives reads <see cref="PresentationClock.RealDelta"/>.
    /// </summary>
    void Frame(double delta) { }

    /// <summary>
    /// Whether the layer still makes the first picture of the shown world in the background (a bake on a worker, objects
    /// that come in over the first frames): a loading screen stays over the world until no layer does
    /// (<see cref="WorldRenderer.Preparing"/>). Later work of the same kind, after a change in a running world, is not
    /// reported.
    /// </summary>
    bool Preparing => false;

    /// <summary>
    /// The renderer's settings changed.
    /// </summary>
    void ApplySettings() { }

    /// <summary>
    /// Lines for the load report: what was drawn, and what was missing and left out.
    /// </summary>
    void Report(List<string> lines) { }
}

/// <summary>
/// The layers every world renderer of a kind is made with, in order (docs/remake/mods.md §14.5): a map renderer gets the layers
/// registered for maps, a lobby renderer those for the lobby village. Each world kind has a registry of its own
/// (<see cref="Of"/>) whose entries make a layer; a lower order is shown, updated and reported first, and an entry under a
/// name the kind has already replaces that layer (a mod's own terrain for <c>core.game.terrain</c>) while it stands. A layer
/// that has to come after or before another names it (<c>after:</c>, <c>before:</c>): the registry places by constraints of
/// the order (<see cref="RegistryAnchors.Constraints"/>), so a layer named without an order of its own stands right beside the
/// one it names, and one with an order moves past the named one only as far as it must. A mod registers in its
/// <c>OnLoad</c>, or marks the layer's class (<see cref="WorldLayerAttribute"/>); the entry goes with the mod:
/// <code><![CDATA[
/// ctx.Register(WorldLayers.Of("core.game.map"), "mymod.grid", () => new GridLayer(), after: "core.game.terrain");
/// ]]></code>
/// A constraint on a name nobody registers, or a cycle of them, is reported in the renderer's load report and in the set's
/// problems; the layers concerned stand at their orders. A renderer made before a registration does not get the layer;
/// <see cref="WorldRenderer.AddLayer"/> adds one to a single renderer.
/// </summary>
[ModApi(Since = "0.4")]
public static class WorldLayers
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, RegistryKey<Func<IWorldLayer>>> keys = new(StringComparer.Ordinal);

    /// <summary>
    /// The registry of a world kind's layers (<see cref="WorldRenderer.WorldKind"/>): <c>engine.worldLayers.&lt;kind&gt;</c>, placing
    /// by constraints of the order.
    /// </summary>
    public static RegistryKey<Func<IWorldLayer>> Of(string world) =>
        keys.GetOrAdd(world, w => new RegistryKey<Func<IWorldLayer>>("engine.worldLayers." + w) { Anchors = RegistryAnchors.Constraints });

    /// <summary>
    /// What the registrations for a world kind leave unsaid or contradict (<see cref="Registry{T}.Problems"/>): a layer after or
    /// before one nobody registers, a cycle of such constraints.
    /// </summary>
    public static IReadOnlyList<string> Problems(string world) => RegistrySet.Current.Get(Of(world)).Problems;

    /// <summary>
    /// A new layer of every entry registered for a world kind, in order.
    /// </summary>
    public static IReadOnlyList<IWorldLayer> CreateAll(string world) =>
        RegistrySet.Current.Get(Of(world)).Entries.Select(e => e.Value()).ToList();

    /// <summary>
    /// What is registered for a world kind: layer name and order (each name's layer in effect), in order.
    /// </summary>
    public static IReadOnlyList<(string Name, int Order)> Registered(string world) =>
        RegistrySet.Current.Get(Of(world)).Entries.Select(e => (e.Name, e.Order)).ToList();
}

/// <summary>
/// Registers the class as a layer of a world kind's renderers (<see cref="WorldLayers"/>) for the mod it belongs to, when the
/// mod set is loaded: the class implements <see cref="IWorldLayer"/> and has a constructor the mod's objects can fill. It
/// stands at its <see cref="RegistryEntryAttribute.Order"/>, or after or before a named layer (<see cref="After"/>,
/// <see cref="Before"/>; without an order right beside it).
/// <code><![CDATA[
/// [WorldLayer("core.game.map", "mymod.grid", After = "core.game.terrain")]
/// public sealed class GridLayer : IMapLayer { … }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public class WorldLayerAttribute(string world, string name) : RegistryEntryAttribute
{
    /// <summary>
    /// The world kind (<see cref="WorldRenderer.WorldKind"/>).
    /// </summary>
    public string World { get; } = world;

    /// <summary>
    /// The layer's name.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// The name of a layer this one comes after, or null.
    /// </summary>
    public string? After { get; set; }

    /// <summary>
    /// The name of a layer this one comes before, or null.
    /// </summary>
    public string? Before { get; set; }

    public override void Register(RegistrySet scope, Type type, string owner, Func<object> create)
    {
        if (!typeof(IWorldLayer).IsAssignableFrom(type)) throw new InvalidOperationException("the class is not an IWorldLayer");
        scope.Register(WorldLayers.Of(World), Name, () => (IWorldLayer)create(), owner, GivenOrder, After, Before);
    }
}

/// <summary>
/// The engine's world renderer (docs/remake/renderer.md §2, §3): a node that draws one 3D world through a camera of its
/// own, out of layers (<see cref="IWorldLayer"/>), with what every world shares — the environment (sun, sky, fog, the
/// mirror view; <see cref="EnvironmentRig"/>), the mirror requests and the render settings. A world-specific renderer
/// derives from it (core.game's <c>MapRenderer</c> for match maps, later the lobby's village), shows its world and calls
/// <see cref="ShowLayersStepwise"/> and <see cref="ClearLayers"/>; any mod may draw with it.
/// <para>
/// Time is the renderer's <see cref="Clock"/>, the game's <see cref="PresentationClock"/> by default. The renderer keeps working while the game is paused
/// (<c>ProcessMode.Always</c>), so the player can look around: the environment, the fog and the mirror follow the
/// camera. Nodes a layer adds inherit that; what Godot animates for a layer (an <c>AnimationPlayer</c>, particles, a
/// tween) goes under <see cref="Animated"/>, which pauses with the game.
/// </para>
/// </summary>
public partial class WorldRenderer : Node3D
{
    readonly List<IWorldLayer> layers = new();

    /// <summary>
    /// The kind of world drawn (<c>core.game.map</c>): the key of the layers registered for it in <see cref="WorldLayers"/>.
    /// </summary>
    public string WorldKind { get; } = "";

    public RenderContext Context { get; } = null!;
    public RenderSettings Settings { get; } = null!;

    /// <summary>
    /// The main camera, made current when the renderer enters the tree: by default the original's projection, a horizontal
    /// field of view of 50° at every aspect and near plane 1 (renderer.md §8.1); a world-specific renderer may change it.
    /// Its far plane follows the fog (renderer.md §11.1); its pose belongs to whoever moves it.
    /// </summary>
    [ModApi]
    public Camera3D Camera { get; } = null!;

    /// <summary>
    /// The world's light, fog, sky, sun and mirror view.
    /// </summary>
    public EnvironmentRig Environment { get; } = null!;

    /// <summary>
    /// Who needs the mirror picture where.
    /// </summary>
    public MirrorRequests Mirror { get; } = new();

    /// <summary>
    /// The looks drawn once while the world's first picture is made, so their pipelines exist before play
    /// (<see cref="PipelineWarmup"/>): a layer adds what its world does not show yet but can.
    /// </summary>
    [ModApi(Since = "0.3")]
    public PipelineWarmup Warmup { get; } = new();

    /// <summary>
    /// The renderer's layers, in the order they are shown.
    /// </summary>
    public IReadOnlyList<IWorldLayer> Layers => layers;

    /// <summary>
    /// Whether a layer still makes the first picture of the shown world in the background
    /// (<see cref="IWorldLayer.Preparing"/>), or the mirror still draws its first pictures
    /// (<see cref="MirrorView.Warming"/>), or looks are still drawn ahead of their use (<see cref="PipelineWarmup.Pending"/>).
    /// </summary>
    [ModApi]
    public bool Preparing
    {
        get
        {
            foreach (var l in layers)
                if (l.Preparing) return true;
            return Environment.Mirror.Warming || Warmup.Pending;
        }
    }

    /// <summary>
    /// What the layers offer one another while a world is shown (renderer.md §2.2): a layer resolves the services it uses in
    /// its <c>Show</c>, by interface, never another layer by its type.
    /// </summary>
    [ModApi]
    public RenderServices Services { get; } = new();

    /// <summary>
    /// The clock the renderer and its layers run on: the layers' frame step, the clips' and effects' times. The game's
    /// presentation clock by default, which <see cref="ClockDriver"/> advances; a renderer on a clock of its own (a gallery's,
    /// a test's) is advanced by whoever made it. The shaders' time globals (<c>sadk_time</c>) stay the game clock's, so what a
    /// shader times by itself (the characters' skinning) follows the game clock in any renderer.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IPresentationClock Clock { get; init; } = PresentationClock.Current;

    /// <summary>
    /// Whether a world is shown.
    /// </summary>
    public bool IsShowing { get; private set; }

    /// <summary>
    /// The eye distance up to which the world's fog keeps its own distances; beyond it the fog follows the zoom
    /// (<see cref="FogMode.Dynamic"/>, renderer.md §11.1). For a match map the original's farthest eye distance.
    /// </summary>
    [ModApi]
    public float ReferenceEyeDistance { get; }

    /// <summary>
    /// The ground point the camera looks at (the environment and the fog are measured from it).
    /// </summary>
    [ModApi]
    public Vector3 Focus { get; private set; }

    /// <summary>
    /// The camera's distance from <see cref="Focus"/>.
    /// </summary>
    public float EyeDistance { get; private set; }

    /// <summary>
    /// The parent of what Godot animates for the layers (animation players, particles, tweens): it pauses with the game
    /// (<c>ProcessMode.Pausable</c>), while the renderer itself keeps running.
    /// </summary>
    public Node3D Animated { get; } = null!;

    /// <summary>
    /// Raised after a world is shown.
    /// </summary>
    public event Action? Shown;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases; a renderer is always made with its context.
    /// </summary>
    public WorldRenderer() { }

    /// <summary>
    /// The <see cref="Node.ProcessPriority"/> of the camera controllers (<see cref="OrbitCamera"/>, the match's camera).
    /// Godot runs <c>_Process</c> in ascending priority, ties in tree order: a controller below the default 0 moves
    /// the camera before any node that reads its transform in the same frame (the renderer's layers, the screen
    /// overlays that project world points through <see cref="Camera3D.UnprojectPosition"/>), so none of them works
    /// from the previous frame's camera and trails the scene while it moves. Stays above the presentation clock's
    /// <c>int.MinValue</c>.
    /// </summary>
    [ModApi]
    public const int CameraProcessPriority = -1000;

    /// <param name="worldKind">the kind of world, the key of its registered layers</param>
    /// <param name="context">what the renderer reads from the mod set</param>
    /// <param name="settings">the switches</param>
    /// <param name="referenceEyeDistance">see <see cref="ReferenceEyeDistance"/></param>
    public WorldRenderer(string worldKind, RenderContext context, RenderSettings settings, float referenceEyeDistance)
    {
        WorldKind = worldKind;
        Context = context;
        Settings = settings;
        ReferenceEyeDistance = referenceEyeDistance;
        // what the shaders compile against, before a layer loads one
        ShaderSettings.Apply(settings);
        EyeDistance = referenceEyeDistance;
        Name = "WorldRenderer";
        Camera = new Camera3D
        {
            Name = "Camera", Fov = 50, KeepAspect = Camera3D.KeepAspectEnum.Width, Near = 1, Far = 3000,
            CullMask = RenderLayers.MainView,
        };
        AddChild(Camera);
        ProcessMode = ProcessModeEnum.Always;
        Animated = new Node3D { Name = "Animated", ProcessMode = ProcessModeEnum.Pausable };
        AddChild(Animated);
        Environment = new EnvironmentRig(this);
        AddChild(Environment);
        layers.AddRange(WorldLayers.CreateAll(worldKind));
        settings.Changed += ApplySettings;
    }

    public override void _Ready()
    {
        ClockDriver.Ensure(this);
        Camera.MakeCurrent();
        ApplyViewport();
        Environment.ApplySettings();
        // a world shown before the renderer entered the tree: the layers' first uploads (an object layer's batches reach
        // the rendering server only in its Frame) go into the first picture drawn, not the one after it
        Step(0);
    }

    /// <summary>
    /// The anisotropic filtering level of <see cref="RenderSettings.Anisotropy"/>.
    /// </summary>
    public static Viewport.AnisotropicFiltering Anisotropy(RenderSettings s) => s.Anisotropy switch
    {
        >= 16 => Viewport.AnisotropicFiltering.Anisotropy16X,
        >= 8 => Viewport.AnisotropicFiltering.Anisotropy8X,
        >= 4 => Viewport.AnisotropicFiltering.Anisotropy4X,
        >= 2 => Viewport.AnisotropicFiltering.Anisotropy2X,
        _ => Viewport.AnisotropicFiltering.Disabled,
    };

    /// <summary>
    /// The quality settings of the viewport the renderer draws into (anti-aliasing, scaling, texture filtering): the
    /// window's for a view that fills it, a sub-viewport's for a renderer drawn into one.
    /// </summary>
    void ApplyViewport()
    {
        if (!IsInsideTree()) return;
        var s = Settings;
        var vp = GetViewport();
        vp.Msaa3D = s.Msaa switch
        {
            MsaaLevel.X2 => Viewport.Msaa.Msaa2X,
            MsaaLevel.X4 => Viewport.Msaa.Msaa4X,
            MsaaLevel.X8 => Viewport.Msaa.Msaa8X,
            _ => Viewport.Msaa.Disabled,
        };
        vp.ScreenSpaceAA = s.ScreenSpaceAA switch
        {
            ScreenSpaceAA.Fxaa => Viewport.ScreenSpaceAAEnum.Fxaa,
            ScreenSpaceAA.Smaa => Viewport.ScreenSpaceAAEnum.Smaa,
            _ => Viewport.ScreenSpaceAAEnum.Disabled,
        };
        vp.UseTaa = s.Taa;
        vp.Scaling3DMode = s.Upscaler switch
        {
            Upscaler.Fsr => Viewport.Scaling3DModeEnum.Fsr,
            Upscaler.Fsr2 => Viewport.Scaling3DModeEnum.Fsr2,
            _ => Viewport.Scaling3DModeEnum.Bilinear,
        };
        vp.Scaling3DScale = s.RenderScale;
        vp.FsrSharpness = s.FsrSharpness;
        vp.AnisotropicFilteringLevel = Anisotropy(s);
        vp.TextureMipmapBias = s.MipmapBias;
    }

    public override void _ExitTree()
    {
        Settings.Changed -= ApplySettings;
        ClearLayers();
    }

    /// <summary>
    /// Adds a layer to this renderer only; it is shown at once when a world is shown already (what it offers then reaches the
    /// layers shown after it: the others resolved theirs when the world was shown).
    /// </summary>
    public void AddLayer(IWorldLayer layer)
    {
        layers.Add(layer);
        if (!IsShowing) return;
        layer.ProvideServices(Services);
        layer.Show(this);
    }

    /// <summary>
    /// Takes a layer away from this renderer (what it offered stays the service until a world is shown again).
    /// </summary>
    public void RemoveLayer(IWorldLayer layer)
    {
        if (!layers.Remove(layer)) return;
        if (IsShowing) layer.Clear();
        Mirror.Remove(layer);
    }

    /// <summary>
    /// The first layer of a type, or null: for the code that made the renderer and drives its layers (a match, a gallery).
    /// A layer finds what it needs of another through <see cref="Services"/>.
    /// </summary>
    public T? Layer<T>() where T : class, IWorldLayer
    {
        // a loop over the list itself: the feeds ask for their layers per tick record, and OfType would allocate each time
        foreach (var layer in layers)
            if (layer is T found) return found;
        return null;
    }

    /// <summary>
    /// Shows the world: the layers' services offered (theirs, then the world kind's registrations, <see cref="WorldServices"/>),
    /// every layer shown in order, then the settings applied. A world-specific renderer runs this to its end once
    /// its world is set. It yields each layer before its <c>Show</c> runs, so a caller can draw a frame between them (the
    /// loading panel's bar; the original reports a step before it does the work); nothing is shown until the enumeration
    /// is moved on.
    /// </summary>
    protected IEnumerable<IWorldLayer> ShowLayersStepwise()
    {
        ClearLayers();
        IsShowing = true;
        foreach (var l in layers) l.ProvideServices(Services);
        WorldServices.ApplyAll(WorldKind, this, Services);
        foreach (var l in layers)
        {
            yield return l;
            l.Show(this);
        }
        Environment.ApplySettings();
        // inside the tree already: the new world's first uploads go into the next picture (else _Ready does it)
        if (IsInsideTree()) Step(0);
        Shown?.Invoke();
    }

    /// <summary>
    /// Takes the world's picture away: every layer in reverse order, the services, the mirror requests, the environment back to
    /// neutral.
    /// </summary>
    protected void ClearLayers()
    {
        if (!IsShowing) return;
        for (int i = layers.Count - 1; i >= 0; i--) layers[i].Clear();
        Services.Clear();
        Mirror.Clear();
        Warmup.Clear();
        Environment.Reset();
        IsShowing = false;
    }

    /// <summary>
    /// Where the camera looks: the ground focus point and the eye's distance from it. A camera controller calls this
    /// whenever it moves the camera.
    /// </summary>
    [ModApi]
    public void SetView(Vector3 focus, float eyeDistance)
    {
        Focus = focus;
        EyeDistance = eyeDistance;
    }

    /// <summary>
    /// Whether the camera jumped to another place since the layers' last frame (<see cref="JumpView"/>): a layer that keeps
    /// state for the place in view makes it for the new place before the frame is drawn. Cleared
    /// once the layers have had their frame.
    /// </summary>
    public bool ViewJumped { get; private set; }

    /// <summary>
    /// A camera controller calls this when it puts the camera at another place at once (a minimap click, a message, a good
    /// button, the home key), not when it scrolls, turns or zooms (<see cref="ViewJumped"/>).
    /// </summary>
    public void JumpView() => ViewJumped = true;

    /// <summary>
    /// The height of the ground (or a surface above it, such as water) at a Godot (x, z): where a camera keeps above and
    /// what it focuses on. 0 by default.
    /// </summary>
    public virtual float GroundHeight(float x, float z) => 0;

    /// <summary>
    /// The world's extent in Godot's x and z (x0, x1, z0, z1), which a camera keeps its focus in; null when unbounded.
    /// </summary>
    public virtual (float X0, float X1, float Z0, float Z1)? Bounds => null;

    /// <summary>
    /// The world point under a screen position, or null.
    /// </summary>
    public virtual Vector3? Pick(Vector2 screen) => null;

    /// <summary>
    /// The load report: what was drawn and what could not be.
    /// </summary>
    public List<string> Report()
    {
        var lines = new List<string>();
        if (IsShowing)
        {
            ReportWorld(lines);
            foreach (var problem in WorldLayers.Problems(WorldKind)) lines.Add("layers: " + problem);
            foreach (var l in layers) l.Report(lines);
            Environment.Report(lines);
            ReportWorldProblems(lines);
        }
        lines.AddRange(Context.Log);
        return lines;
    }

    /// <summary>
    /// The report's first lines: what world is shown.
    /// </summary>
    protected virtual void ReportWorld(List<string> lines) { }

    /// <summary>
    /// The world's own problems, after the layers' lines.
    /// </summary>
    protected virtual void ReportWorldProblems(List<string> lines) { }

    public override void _Process(double delta) => Step(Clock.GameDelta);

    /// <summary>
    /// The layers' per-frame work, then the environment's: every frame with the clock's game step, and once with 0 when
    /// a world appears (in the tree, or shown while in it), so the first picture of a world holds all of it.
    /// </summary>
    void Step(double gameDelta)
    {
        if (!IsShowing) return;
        foreach (var l in layers)
            using (FrameProfile.Time(l, "Frame")) l.Frame(gameDelta);
        using (FrameProfile.Time("Environment.Frame")) Environment.Frame();
        if (IsInsideTree()) Warmup.Frame(GetWorld3D().Scenario, Camera);
        ViewJumped = false;
    }

    void ApplySettings()
    {
        RenderGlobals.Set("sadk_pixel_light", Settings.PixelLight);
        ApplyViewport();
        Environment.ApplySettings();
        foreach (var l in layers) l.ApplySettings();
    }
}
