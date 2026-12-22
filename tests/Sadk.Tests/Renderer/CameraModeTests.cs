using System.Runtime.CompilerServices;
using Core.Game.Rendering;
using Core.Game.Rendering.Camera;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Tests.Mods;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The match camera's modes by name (docs/remake/mods.md §14.5, <see cref="CameraModes"/>): core.game's entries are the
/// original's steps, so a camera with them moves as one without them (a tool's, a test's); the camera test mod
/// (<c>tests/TestMods/CameraModeMod</c>) enters a mode of its own by name and wraps the standard mode, and after it unloads clean
/// a camera left in its mode is back in the standard mode.
/// </summary>
public sealed class CameraModeTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    const string Id = "cameramodemod";

    // a map of 8 × 8 cells, 32 × 32 vertices, with the original's scaling and a hill in the middle
    static MapGeometry Map()
    {
        var m = new Sadk.Formats.Map.S2mMap { Width = 8, Height = 8, VertexWidth = 32, VertexHeight = 32, Heights = new int[32 * 32] };
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++) m.Heights[y * 32 + x] = Math.Max(0, 4000 - 300 * (Math.Abs(x - 16) + Math.Abs(y - 16)));
        return new MapGeometry(m, (1.5f, 0.001f, 1.2990375f));
    }

    static CameraRules Camera(MapGeometry g)
    {
        var c = new CameraRules(new MapCameraTerrain(g));
        var v = g.Vertex(14, 18);
        c.FocusOn(new Vector3(v.X, v.Y, -v.Z));
        return c;
    }

    static CameraInput Frame(bool up = false, bool right = false, bool look = false, Vector2 delta = default) => new()
    {
        Dt = 0.04f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768), Up = up, Right = right, RightButton = look, MouseDelta = delta,
    };

    // a run through the standard mode (arrows, the wheel, a turn), the look-around (the right button held and the mouse
    // moved) and free flight, the state after each step
    static List<string> Run(CameraRules c)
    {
        var states = new List<string>();
        void Note() => states.Add($"{c.Mode} {c.ModeName} {c.Focus} {c.Eye} {c.LookDir} {c.ZoomTarget} {c.ZoomCurrent} {c.YawCurrent}");
        for (int i = 0; i < 20; i++) { c.Update(Frame(up: i % 3 == 0, right: i % 4 == 0)); Note(); }
        c.WheelUp(0.04f);
        c.WheelUp(0.04f);
        c.TurnDelete();
        for (int i = 0; i < 20; i++) { c.Update(Frame()); Note(); }
        for (int i = 0; i < 10; i++) { c.Update(Frame(look: true, up: true, delta: new Vector2(0.01f, -0.005f))); Note(); }
        c.Update(Frame());
        Note();
        c.WheelDown(0.04f);
        Assert.True(c.ToggleFreeFlight());
        for (int i = 0; i < 10; i++) { c.Update(Frame(up: true)); Note(); }
        c.WheelUp(0.04f, shift: true);
        c.Update(Frame());
        Note();
        return states;
    }

    [Fact]
    public void TheOriginalsModesGoByNameAndKeepTheirSteps()
    {
        var g = Map();
        List<string> without, with;
        using (var bare = new RegistrySet("bare"))
        using (RegistrySet.Use(bare))
            without = Run(Camera(g));
        using (var scope = new RegistrySet("core"))
        using (RegistrySet.Use(scope))
        {
            CameraModes.Register(new Registrar(scope, "core.game"));
            Assert.Equal([CameraModes.Standard, CameraModes.LookAround, CameraModes.FreeFlight, CameraModes.Cutscene],
                scope.Get(CameraModes.Registry).Entries.Select(e => e.Name));
            with = Run(Camera(g));
            // the original's names enter their modes as they stand; an unknown name changes nothing
            var c = Camera(g);
            Assert.Equal(CameraModes.Standard, c.ModeName);
            Assert.True(c.Enter(CameraModes.FreeFlight));
            Assert.Equal((CameraRules.CameraMode.FreeFlight, CameraModes.FreeFlight), (c.Mode, c.ModeName));
            Assert.False(c.Enter("nobody.mode"));
            Assert.Equal(CameraRules.CameraMode.FreeFlight, c.Mode);
            c.ResetToStandardMode();
            c.EnterCutscene();
            Assert.Equal(CameraModes.Cutscene, c.ModeName);
        }
        Assert.Equal(without, with);
        Assert.Contains(without, s => s.StartsWith("LookAround core.game.camera.lookAround", StringComparison.Ordinal));
        Assert.Contains(without, s => s.StartsWith("FreeFlight core.game.camera.freeFlight", StringComparison.Ordinal));
    }

    [Fact]
    public void AModsModeIsEnteredByNameAndGoesWithTheMod()
    {
        var dir = kit.Mod(Id, extra: "<Assemblies><Client>bin/CameraModeMod.dll</Client></Assemblies>");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", "CameraModeMod", "bin", "CameraModeMod.dll"), Path.Combine(dir, "bin", "CameraModeMod.dll"));
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        CameraModes.Register(new Registrar(scope, "core.game"));
        var camera = Camera(Map());
        var set = Load(scope);
        InTheModsMode(camera, scope);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        // the mod's mode and its wrap are gone: the camera left in its mode is in the standard mode at the next frame, and the
        // standard mode is the original's again
        Assert.Equal(CameraRules.CameraMode.Named, camera.Mode);
        camera.Update(Frame());
        Assert.Equal((CameraRules.CameraMode.Standard, CameraModes.Standard), (camera.Mode, camera.ModeName));
        Assert.IsType<CoreGameCameraMode>(scope.Get(CameraModes.Registry).Find(CameraModes.Standard)!.Value);
        Assert.Null(scope.Get(CameraModes.Registry).Find("cameramodemod.orbit"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(RegistrySet scope)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { Id });
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = new AssetLoaders(), Log = kit.Log.Add, LoadClientCode = true, Registries = scope }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        Assert.Equal(Id, scope.Get(CameraModes.Registry).Find("cameramodemod.orbit")!.Owner);
        return set;
    }

    // the mod's mode and wrap at work, in a frame of its own so that nothing of the mod stays referenced by the test's
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void InTheModsMode(CameraRules camera, RegistrySet scope)
    {
        // the wrap of the standard mode sees the wheel and hands it on: the original's zoom a step nearer
        float zoom = camera.ZoomTarget;
        camera.WheelUp(0.04f);
        Assert.Equal(zoom - 1f, camera.ZoomTarget);
        var wrap = scope.Get(CameraModes.Registry).Find(CameraModes.Standard)!.Value;
        Assert.Equal(1, (int)wrap.GetType().GetProperty("Notches")!.GetValue(wrap)!);
        // the mod's own mode by name: entered, it turns the view and takes the wheel by its own rule
        Assert.True(camera.Enter("cameramodemod.orbit"));
        Assert.Equal((CameraRules.CameraMode.Named, "cameramodemod.orbit"), (camera.Mode, camera.ModeName));
        float yaw = camera.YawTarget;
        for (int i = 0; i < 10; i++) camera.Update(Frame());
        Assert.Equal(yaw + 10 * 0.04f * 0.2f, camera.YawTarget, 4);
        camera.WheelDown(0.04f);
        Assert.Equal(zoom, camera.ZoomTarget);
        Assert.Equal(1, (int)wrap.GetType().GetProperty("Notches")!.GetValue(wrap)!);
        // not a mode of the original's: the cheat's toggle and the home key's standard-mode rules do nothing in it
        Assert.False(camera.ToggleFreeFlight());
        Assert.Equal(CameraRules.CameraMode.Named, camera.Mode);
    }
}
