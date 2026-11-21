using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Presentation.Lobby;
using Sadk.Presentation.Rendering;

namespace Core.MainMenu;

/// <summary>
/// <c>core.mainmenu.lobbyview {preset?, zone?, details?, time?, stats?, x?, y?, z?, pitch?, yaw?, distance?}</c>: the 3D village
/// behind the original's main menu (lobby-world-client.md) shown alone, from the menu camera's preset (0..2, 0 by default) in
/// zone <c>zone</c> (0, the village, by default), with the option "object details" <c>details</c> (0..2, 2 by default). A
/// later phase puts the same <see cref="LobbyWorldView"/> behind the menu; this is how it is looked at unattended:
/// <code><![CDATA[
/// --emit=core.mainmenu.lobbyview?preset=0&time=0 --shot-after=12 --shot=lobby.png
/// --emit=core.mainmenu.lobbyview?x=-24.7&y=2.4&z=-55.9&pitch=0.6&yaw=-6.08&distance=40&stats=true --shot-after=12 --shot=above.png
/// ]]></code>
/// <c>time</c> fixes the sway's clock in seconds (without it the application clock runs it). <c>x</c>, <c>y</c>, <c>z</c> (the
/// engine's axes, as the presets) with <c>pitch</c> and <c>yaw</c> in radians and <c>distance</c> replace the preset's pose.
/// <c>stats=true</c> prints the frame's draw calls, objects and time every two seconds.
/// </summary>
[Mode("core.mainmenu.lobbyview")]
public sealed class LobbyViewMode : Mode<LobbyViewParams>
{
    readonly ModContext ctx;
    LobbyPreview? view;

    public LobbyViewMode(ModContext ctx) => this.ctx = ctx;

    protected override object? Enter(LobbyViewParams p)
    {
        view = new LobbyPreview(new RenderContext(ctx), p);
        return view;
    }

    public override void Exit() => view = null;
}

public sealed record LobbyViewParams(int Preset = 0, int Zone = 0, int Details = 2, float? Time = null, bool Stats = false,
    float? X = null, float? Y = null, float? Z = null, float? Pitch = null, float? Yaw = null, float? Distance = null);

/// <summary>
/// The preview's node: the world view and the menu camera, and the frame statistics when asked for.
/// </summary>
public sealed partial class LobbyPreview : Node3D
{
    readonly LobbyWorldView world = null!;
    readonly LobbyMenuCamera camera = null!;
    readonly bool stats;
    double since;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public LobbyPreview() { }

    public LobbyPreview(RenderContext rc, LobbyViewParams p)
    {
        Name = "LobbyPreview";
        stats = p.Stats;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        world = LobbyWorldView.Load(rc);
        AddChild(world);
        world.SetCategories(LobbyObjectRules.CategoriesAtDetails(p.Details));
        world.ShowZone(p.Zone);
        camera = new LobbyMenuCamera { FixedTime = p.Time, Current = true };
        AddChild(camera);
        camera.Preset = p.Preset;
        if (p.X is not null || p.Y is not null || p.Z is not null || p.Pitch is not null || p.Yaw is not null || p.Distance is not null)
        {
            var preset = Sadk.Presentation.Lobby.LobbyCameraMath.Presets[p.Preset is >= 0 and < 3 ? p.Preset : 0];
            camera.Override = (new System.Numerics.Vector3(p.X ?? preset.Target.X, p.Y ?? preset.Target.Y, p.Z ?? preset.Target.Z),
                p.Pitch ?? preset.Pitch, p.Yaw ?? preset.BaseYaw, p.Distance ?? LobbyCameraMath.Distance);
        }
        GD.Print($"lobbyview: zone {p.Zone}, preset {p.Preset}: {world.Placed.Count} objects placed, {world.NodeCount} nodes in the zone, built in {clock.ElapsedMilliseconds} ms");
        foreach (var line in world.Problems) GD.Print($"lobbyview: {line}");
    }

    public override void _Process(double delta)
    {
        if (!stats) return;
        since += delta;
        if (since < 2) return;
        since = 0;
        var vp = GetViewport().GetViewportRid();
        double draws = RenderingServer.ViewportGetRenderInfo(vp, RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
        double objects = RenderingServer.ViewportGetRenderInfo(vp, RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.ObjectsInFrame);
        double primitives = RenderingServer.ViewportGetRenderInfo(vp, RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.PrimitivesInFrame);
        GD.Print($"lobbyview: {Engine.GetFramesPerSecond()} fps, process {Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000:F2} ms, " +
                 $"{draws:F0} draw calls, {objects:F0} objects, {primitives:F0} primitives in the frame");
    }
}
