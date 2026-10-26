using Core.Game.Rendering;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Lua;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The ground's baked ambient occlusion (<see cref="GroundOcclusion"/>, docs/remake/renderer.md §25 item 1): planes stay open,
/// a valley is darker at its bottom, a window after a height change or an object equals a whole bake, an occluder that goes
/// leaves the texels as they were; on MP_2P_steinfjord the bake times are reported.
/// </summary>
public sealed class GroundOcclusionTests
{
    readonly Xunit.Abstractions.ITestOutputHelper output;
    public GroundOcclusionTests(Xunit.Abstractions.ITestOutputHelper output) => this.output = output;

    const float Side = 120, Texel = 0.75f;

    static GroundOcclusion Of(Func<float, float, float> height) => new(0, 0, Side, Side, Texel, height);

    // the G channel (the terrain alone) of a texel as 0..1
    static float Terrain(GroundOcclusion o, int i, int j) => o.Texels[(j * o.Width + i) * 2 + 1] / 255f;
    static float Ground(GroundOcclusion o, int i, int j) => o.Texels[(j * o.Width + i) * 2] / 255f;

    [Fact]
    public void PlanesStayOpenSlopedOrNot()
    {
        foreach (var plane in new Func<float, float, float>[] { (x, z) => 5, (x, z) => 0.4f * x - 0.25f * z })
        {
            var o = Of(plane);
            o.Bake(Array.Empty<Occluder>());
            // away from the map's sides, where the clamped heights stop following the plane
            int margin = (int)MathF.Ceiling(o.Radius / Texel) + 2;
            for (int j = margin; j < o.Height - margin; j += 7)
                for (int i = margin; i < o.Width - margin; i += 7)
                    Assert.True(Terrain(o, i, j) >= 0.99f, $"texel {i}, {j}: {Terrain(o, i, j)}");
        }
    }

    [Fact]
    public void AValleyIsDarkerAtItsBottomThanOnItsSlopeAndRidge()
    {
        // a valley along z at x = 60, 10 units deep, 30 units wide
        var o = Of((x, z) => 10 * MathF.Min(1, MathF.Abs(x - 60) / 15));
        o.Bake(Array.Empty<Occluder>());
        int j = o.Height / 2;
        float bottom = Terrain(o, (int)(60 / Texel), j), slope = Terrain(o, (int)(52 / Texel), j), ridge = Terrain(o, (int)(90 / Texel), j);
        output.WriteLine($"bottom {bottom:0.000}, slope {slope:0.000}, ridge {ridge:0.000}");
        Assert.True(bottom < slope && slope < ridge, $"{bottom} {slope} {ridge}");
        Assert.True(bottom < 0.85f);
        Assert.True(ridge >= 0.99f);
        // without objects the ground's channel is the terrain's
        Assert.Equal(Terrain(o, 80, j), Ground(o, 80, j));
    }

    [Fact]
    public void AWindowAfterAHeightChangeEqualsAWholeBake()
    {
        float[] bump = { 0 };
        float Height(float x, float z) => 4 * MathF.Sin(x * 0.11f) * MathF.Cos(z * 0.07f) + bump[0] * MathF.Max(0, 6 - MathF.Sqrt((x - 40) * (x - 40) + (z - 70) * (z - 70)));
        var occluders = new[] { new Occluder(45, 72, 3, 5), new Occluder(90, 20, 4, 3) };
        var patched = Of(Height);
        patched.Bake(occluders);
        var before = (byte[])patched.Texels.Clone();
        bump[0] = 2;
        // the changed area as the layer takes it: sampled, its reach computed and composed
        var rect = patched.TexelsOf(34, 64, 46, 76);
        patched.SetHeights(rect, patched.SampleHeights(rect));
        var reached = patched.Reached(rect);
        patched.ComputeTerrain(reached);
        patched.Compose(reached, occluders);

        var whole = Of(Height);
        whole.Bake(occluders);
        Assert.Equal(whole.Texels, patched.Texels);
        Assert.NotEqual(before, patched.Texels);
        Assert.True(reached.Count < patched.Width * patched.Height / 2);
    }

    [Fact]
    public void AnOccluderDarkensOnlyItsReachAndLeavesNoTraceWhenItGoes()
    {
        var o = Of((x, z) => 0);
        o.Bake(Array.Empty<Occluder>());
        var open = (byte[])o.Texels.Clone();
        var tree = new Occluder(60, 60, 3, 5);
        var reach = o.TexelsOf(tree);
        o.Compose(reach, new[] { tree });
        int c = (int)(60 / Texel);
        // under the tree and beside it darker, the terrain's channel untouched, nothing beyond its reach changed
        Assert.True(Ground(o, c, c) < 0.9f);
        Assert.True(Ground(o, c + (int)(4 / Texel), c) < Ground(o, c + (int)(8 / Texel), c));
        Assert.Equal(1f, Terrain(o, c, c));
        for (int j = 0; j < o.Height; j++)
            for (int i = 0; i < o.Width; i++)
                if (i < reach.I0 || i > reach.I1 || j < reach.J0 || j > reach.J1)
                    Assert.Equal(open[(j * o.Width + i) * 2], o.Texels[(j * o.Width + i) * 2]);
        // the occluder goes: its texels composed again without it
        o.Compose(reach, Array.Empty<Occluder>());
        Assert.Equal(open, o.Texels);
    }

    [Fact]
    public void AnObjectBoxBecomesASphereOverItsFootprint()
    {
        // a tree: 6 × 6 crown, 10 high, standing at ground 2
        var tree = Occluder.Of(new Aabb(new Vector3(7, 2, 7), new Vector3(6, 10, 6)), 2)!.Value;
        Assert.Equal((10f, 10f, 3f, 5f), (tree.X, tree.Z, tree.Radius, tree.Centre));
        // low or flat things occlude nothing; a rising site by its share of the height
        Assert.Null(Occluder.Of(new Aabb(new Vector3(0, 0, 0), new Vector3(4, 0.5f, 4)), 0));
        Assert.Null(Occluder.Of(new Aabb(new Vector3(0, 0, 0), new Vector3(8, 8, 8)), 0, grown: 0));
        Assert.Equal(2f, Occluder.Of(new Aabb(new Vector3(0, 0, 0), new Vector3(8, 8, 8)), 0, grown: 0.5f)!.Value.Centre);
        // a wide, low rock is no dome reaching into the ground
        Assert.Equal(1.5f, Occluder.Of(new Aabb(new Vector3(0, 0, 0), new Vector3(10, 2, 10)), 0)!.Value.Radius);
        // the share of the sky falls with the distance and is gone at the reach
        Assert.True(tree.Occlusion(0) > tree.Occlusion(4) && tree.Occlusion(4) > tree.Occlusion(8));
        Assert.Equal(0f, tree.Occlusion(tree.Reach));
    }

    /// <summary>
    /// MP_2P_steinfjord on the smooth surface (the default terrain detail): the whole bake, a building plot's height change
    /// and a tree's arrival, timed (reported, not asserted). With <c>SADK_OCCLUSION_DUMP=&lt;file.pgm&gt;</c> the R channel is
    /// written as a picture.
    /// </summary>
    [Heavy]
    [InstallationFact]
    public void SteinfjordBakeTimes()
    {
        var data = Path.Combine(InstallationFactAttribute.Root, "data");
        var settings = GameSettings.Load(data);
        var map = S2mReader.Load(Path.Combine(data, "game", "maps", "Freegamemaps", "MP_2P_steinfjord.s2m"), _ => false);
        var g = new MapGeometry(map, settings.MapScaling!.Value) { HeightMode = SurfaceMode.Smooth };
        var (ex0, ex1, ez0, ez1) = g.Extent;
        // occluders as a forest would give: one every 6 units over a band of the map
        var rng = new Random(5);
        var trees = Enumerable.Range(0, 3000).Select(_ => new Occluder(ex0 + (float)rng.NextDouble() * (ex1 - ex0),
            ez0 + (float)rng.NextDouble() * (ez1 - ez0), 2.5f, 4.5f)).ToArray();
        _ = g.HeightAt(0, 0);
        var o = GroundOcclusion.For(g);
        // wall and processor time (the machine may be shared with other jobs)
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var cpu = process.TotalProcessorTime;
        (double Wall, double Cpu) Lap()
        {
            process.Refresh();
            var r = (sw.Elapsed.TotalMilliseconds, (process.TotalProcessorTime - cpu).TotalMilliseconds);
            sw.Restart();
            cpu = process.TotalProcessorTime;
            return r;
        }
        var all = o.SampleHeights(o.All, parallel: true);
        var sample = Lap();
        o.SetHeights(o.All, all);
        o.ComputeTerrain(o.All);
        var terrain = Lap();
        o.Compose(o.All, trees);
        var compose = Lap();
        // a guard house's plot: the simulation's rectangle of about 10 × 10 vertices plus the relay's margin of 4
        var (bx0, bz0, bx1, bz1) = g.VertexBox(new Sadk.Engine.Simulation.GridRect(200, 200, 218, 218));
        Lap();
        var rect = o.TexelsOf(bx0, bz0, bx1, bz1);
        var heights = o.SampleHeights(rect);
        var editSample = Lap();
        o.SetHeights(rect, heights);
        var reached = o.Reached(rect);
        o.ComputeTerrain(reached);
        o.Compose(reached, trees);
        var edit = Lap();
        var tree = new Occluder((ex0 + ex1) / 2, (ez0 + ez1) / 2, 3, 5);
        o.Compose(o.TexelsOf(tree), trees.Append(tree).ToArray());
        var add = Lap();
        output.WriteLine($"{o.Width} x {o.Height} texels, wall / processor ms: whole bake: heights {sample.Wall:0} / {sample.Cpu:0}, terrain "
            + $"{terrain.Wall:0} / {terrain.Cpu:0}, {trees.Length} occluders {compose.Wall:0} / {compose.Cpu:0}; height edit: sampled on the main "
            + $"thread {editSample.Wall:0.00} ms ({rect.Count} texels), worker {edit.Wall:0.0} / {edit.Cpu:0} ({reached.Count} texels); "
            + $"a tree {add.Wall:0.00} / {add.Cpu:0} ({o.TexelsOf(tree).Count} texels)");
        if (System.Environment.GetEnvironmentVariable("SADK_OCCLUSION_DUMP") is { Length: > 0 } dump)
        {
            using var f = File.Create(dump);
            var header = System.Text.Encoding.ASCII.GetBytes($"P5\n{o.Width} {o.Height}\n255\n");
            f.Write(header);
            // rows from the largest z first, so north is up as on the minimap
            for (int j = o.Height - 1; j >= 0; j--)
                for (int i = 0; i < o.Width; i++) f.WriteByte(o.Texels[(j * o.Width + i) * 2]);
        }
    }
}
