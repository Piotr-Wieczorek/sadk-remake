using Core.Game.Rendering.Cinematics;
using Godot;
using Sadk.Engine;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering;

/// <summary>
/// The scripted cutscene camera of a match (<c>ai::camera::CutsceneCamera</c>, camera-input-cutscenes.md §2.2, §3.7): a
/// cinematic page's camera path played on the match's view.
/// </summary>
public sealed partial class MatchView
{
    CutsceneDriver? cutsceneDriver;

    /// <summary>
    /// Plays a camera path (<c>CutsceneCamera::Start</c> S 0078a840) until it ends or <see cref="StopCutscene"/>. Through the
    /// original's camera (the camera-style setting <c>Original</c>) as the original plays it: the cutscene mode 5, the standard
    /// mode on the old focus at the end. Through the free camera the path takes the renderer's camera (<see cref="TakeCamera"/>)
    /// and gives it back where it ends. Nothing while another owner has the camera.
    /// </summary>
    [ModApi]
    public void PlayCutscene(CutscenePath path)
    {
        if (map is null) return;
        if (original is not null && CameraOwner is null)
        {
            original.PlayCutscene(path);
            return;
        }
        if (cutsceneDriver is null && CameraOwner is not null) return;
        if (cutsceneDriver is null)
        {
            cutsceneDriver = new CutsceneDriver(renderer, new Camera.MapCameraTerrain(map.Geometry), () => cutsceneDriver = null);
            cutsceneDriver.Handle = TakeCamera(cutsceneDriver);
            AddChild(cutsceneDriver);
        }
        cutsceneDriver.Play(path);
    }

    /// <summary>
    /// A playing camera path stops (<c>Unk_StopActiveSubAndNotify</c> S 0078a730) and the match camera takes the view back.
    /// </summary>
    [ModApi]
    public void StopCutscene()
    {
        original?.StopCutscene();
        cutsceneDriver?.Finish();
    }

    /// <summary>
    /// A camera path plays.
    /// </summary>
    [ModApi]
    public bool CutscenePlaying => original?.Cutscene is { Playing: true } || cutsceneDriver is not null;
}

/// <summary>
/// A camera path on the free camera's view: the renderer's camera taken (<see cref="MatchView.TakeCamera"/>), moved by the path
/// in real time, given back at its end.
/// </summary>
public sealed partial class CutsceneDriver : Node
{
    readonly WorldRenderer renderer = null!;
    readonly Camera.CameraRules rules = null!;
    readonly Action onEnd = null!;
    CutscenePath? path;

    /// <summary>
    /// The handle of the taken camera.
    /// </summary>
    public IDisposable? Handle { get; set; }

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public CutsceneDriver() { }

    /// <param name="renderer">the renderer whose camera the path moves</param>
    /// <param name="terrain">the map's ground (the view's ground point for the terrain window)</param>
    /// <param name="onEnd">called when the driver ends</param>
    public CutsceneDriver(WorldRenderer renderer, Camera.ICameraTerrain terrain, Action onEnd)
    {
        this.renderer = renderer;
        this.onEnd = onEnd;
        rules = new Camera.CameraRules(terrain);
        Name = "CutsceneDriver";
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = WorldRenderer.CameraProcessPriority;
    }

    /// <summary>
    /// The path plays from its start.
    /// </summary>
    public void Play(CutscenePath p)
    {
        path = p;
        p.Start();
        rules.EnterCutscene();
        renderer.JumpView();
        Apply();
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (path is null) return;
        path.Update((float)renderer.Clock.RealDelta);
        Apply();
        if (path.Finished) Finish();
    }

    void Apply()
    {
        if (path is not { Position: { } eye, LookDirection: { } look }) return;
        rules.SetCutscenePose(eye, look);
        var e = new Vector3(rules.Eye.X, rules.Eye.Y, -rules.Eye.Z);
        var l = new Vector3(rules.LookDir.X, rules.LookDir.Y, -rules.LookDir.Z);
        if (l.LengthSquared() < 1e-12f) return;
        var up = Mathf.Abs(l.Dot(Vector3.Up)) > 0.999f ? Vector3.Forward : Vector3.Up;
        renderer.Camera.LookAtFromPosition(e, e + l, up);
        var p = rules.CutsceneViewPoint();
        var at = new Vector3(p.X, p.Y, -p.Z);
        float d = e.DistanceTo(at);
        renderer.SetView(at, d > 1e-3f ? d : renderer.ReferenceEyeDistance);
    }

    /// <summary>
    /// The path stops and the camera goes back to the match camera.
    /// </summary>
    public void Finish()
    {
        path?.Stop();
        path = null;
        Handle?.Dispose();
        Handle = null;
        onEnd();
        QueueFree();
    }
}
