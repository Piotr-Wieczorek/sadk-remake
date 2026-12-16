using Core.Game;
using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Terrain;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Gltf;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Rendering;

/// <summary>
/// A house's ground decal laid on its levelled plot at every terrain detail (<see cref="DecalMeshes.Lay"/>): what it holds and
/// what a lay allocates, which a height change nearby pays again on a worker (renderer.md §13.1). The output's hash is printed:
/// a change of the laying that should keep the decal keeps it (2026-12-16, Linux x64: Faithful <c>b84074c7a0bbb090</c>, Low
/// <c>c2ba55ab373e98d0</c>, High <c>9cd4adac7f869307</c>, Very high <c>95e0d8cc7a1e3cb8</c>).
/// </summary>
public class DecalLayTests(ITestOutputHelper output)
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    [Heavy]
    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.Low)]
    [InlineData(TerrainDetail.High)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void ASawmillsDecal(TerrainDetail detail)
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var glb = Path.Combine(conversion, "data/game/buildings/PB_B_Sawmill01.glb");
        if (!File.Exists(glb)) return;
        var ground = DecalMeshes.Read(GlbReader.Read(File.ReadAllBytes(glb)))!.Value;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var cell = new MapPos(47, 58);
        world.MapBatch.Begin();
        world.System<VillageSystem>().PlaceBuilding(world.System<PlayerTable>()[0], world.Registry!.Get(BaseKinds.Building, "sawMill"), cell);
        world.MapBatch.End();
        var v = world.Map!;
        var g = new MapGeometry(new S2mMap
        {
            Width = v.Width, Height = v.Height, VertexWidth = v.VertexWidth, VertexHeight = v.VertexHeight,
            Heights = v.Heights.ToArray(), Patterns = Enumerable.Repeat(1, v.Width * v.Height).ToArray(),
        }, Scaling);
        var chain = TerrainLodChain.For(detail, 50, g.StepX, g.StepZ);
        var toWorld = new Transform3D(Basis.Identity, g.CellCenter(new Sadk.Formats.Map.Cell(cell.X, cell.Y)));
        var placed = ground.Positions.Select(p => toWorld * p).ToArray();
        var turned = ground.Normals.Select(n => toWorld.Basis * n).ToArray();
        var box = GroundDecal.WorldBox(ground.Positions, toWorld);

        DecalMeshes.Lay(g, chain, DecalClipMode.Original, placed, ground.Uvs, turned, box);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var laid = DecalMeshes.Lay(g, chain, DecalClipMode.Original, placed, ground.Uvs, turned, box);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        var times = new double[5];
        for (int i = 0; i < times.Length; i++)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            DecalMeshes.Lay(g, chain, DecalClipMode.Original, placed, ground.Uvs, turned, box);
            times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
        Array.Sort(times);

        int vertices = laid.Positions.Length, corners = laid.Indices.Length;
        Assert.True(vertices > 0);
        var levels = laid.Levels!;
        Assert.Equal(vertices, levels.Vertices);
        // FNV-1a over every float's bits, the triangles expanded through the index (positions, texture coordinates, normals,
        // then the 16 level floats of each corner in the custom arrays' order): the same triangles give the same hash in every
        // process, indexed or not
        ulong hash = 14695981039346656037;
        void Add(float f)
        {
            hash ^= (uint)BitConverter.SingleToInt32Bits(f);
            hash *= 1099511628211;
        }
        foreach (int i in laid.Indices) { var p = laid.Positions[i]; Add(p.X); Add(p.Y); Add(p.Z); }
        foreach (int i in laid.Indices) { var u = laid.Uvs[i]; Add(u.X); Add(u.Y); }
        foreach (int i in laid.Indices) { var n = laid.Normals[i]; Add(n.X); Add(n.Y); Add(n.Z); }
        foreach (int i in laid.Indices)
            foreach (var custom in new[] { levels.Custom0, levels.Custom1, levels.Custom2, levels.Custom3 })
                for (int k = 0; k < 4; k++) Add(custom[4 * i + k]);
        output.WriteLine($"{detail}: {corners / 3} triangles, {vertices} vertices ({(double)corners / vertices:0.00} corners a vertex), {bytes / 1024} KB a lay ({(double)bytes / vertices:0} bytes a vertex), output hash {hash:x16}, {times[2]:0.0} ms a lay");
        // the finished arrays take 96 bytes a vertex (position, texture coordinate, normal, 16 level floats) and 4 bytes a
        // corner (1.9 to 5 corners a vertex); the clip, the cut and the vertex map reuse their lists per thread (2026-12-16:
        // 116 to 125 bytes a vertex)
        Assert.True(bytes <= 140L * vertices, $"{bytes} bytes for {vertices} vertices");
    }
}
