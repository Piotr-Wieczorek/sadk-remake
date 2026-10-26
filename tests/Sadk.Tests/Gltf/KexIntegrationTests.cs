using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Sadk.Convert;
using Sadk.Formats.Gltf;
using Sadk.Formats.Kex;
using Xunit.Abstractions;

namespace Sadk.Tests.Gltf;

/// <summary>
/// A fact that runs only where the original installation is (<c>SADK_INSTALL</c>, else <c>~/sadk_game</c>).
/// </summary>
public sealed class InstallFactAttribute : FactAttribute
{
    public static string Root => Environment.GetEnvironmentVariable("SADK_INSTALL") is { Length: > 0 } e
        ? e : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sadk_game");

    public InstallFactAttribute()
    {
        if (!Installation.LooksLikeInstall(Root)) Skip = $"no installation at {Root}";
    }
}

public class KexIntegrationTests
{
    readonly ITestOutputHelper output;
    public KexIntegrationTests(ITestOutputHelper output) => this.output = output;

    /// <summary>
    /// Every <c>.kex</c> of the installation through the model jobs into <c>SADK_TEST_OUT</c> (else the test's output folder),
    /// every output read back: equal to a fresh conversion, and written again to the same bytes.
    /// </summary>
    [Heavy]
    [InstallFact]
    public void ConvertsEveryKex()
    {
        var install = Installation.Open(InstallFactAttribute.Root);
        var report = new ConversionReport();
        var jobs = Converter.Plan(install, report).Where(j => j.Kind == "model").ToList();
        var outRoot = Environment.GetEnvironmentVariable("SADK_TEST_OUT") is { Length: > 0 } o ? o : Path.Combine(AppContext.BaseDirectory, "gltf-integration");
        var ctx = new ConversionContext(install, outRoot, report);

        var clock = Stopwatch.StartNew();
        var failures = new ConcurrentBag<string>();
        Parallel.ForEach(jobs, job =>
        {
            try { job.Run(ctx); }
            catch (Exception e) { failures.Add($"{job.Name}: {e.GetType().Name}: {e.Message}"); }
        });
        var convertTime = clock.Elapsed;

        clock.Restart();
        long bytes = 0;
        int meshes = 0, skinnedHere = 0, skinnedElsewhere = 0, skeletons = 0, animations = 0, tracks = 0, resolved = 0, unresolved = 0;
        int bindIsRest = 0, restPoseMeshes = 0;
        float worstRest = 0;
        var readFailures = new ConcurrentBag<string>();
        var stats = new object();
        Parallel.ForEach(jobs, job =>
        {
            var outs = ctx.OutputsOf(job);
            if (outs.Count == 0) return;
            try
            {
                var glb = File.ReadAllBytes(Path.Combine(outRoot, outs[0].Path));
                var back = GlbReader.Read(glb);
                var fresh = KexToModel.Convert(KexReader.Parse(install.Read(job.Sources[0]), bake: true));
                ModelAssert.Equal(fresh, back, ignoreTexturePaths: true);
                if (!GlbWriter.Write(back).AsSpan().SequenceEqual(glb)) throw new Exception("written again, the bytes differ");
                var (rest, worst, restMeshes) = RestPose(back);
                lock (stats)
                {
                    bytes += glb.Length;
                    meshes += back.Meshes.Count;
                    foreach (var m in back.Meshes.Where(m => m.IsSkinned))
                        if (back.Skeletons.Any(s => m.BoneNames.All(b => s.FindBone(b) >= 0))) skinnedHere++; else skinnedElsewhere++;
                    skeletons += back.Skeletons.Count;
                    animations += back.Animations.Count;
                    tracks += back.Animations.Sum(a => a.Tracks.Count);
                    foreach (var t in back.Meshes.SelectMany(m => m.Primitives).Select(p => p.Material).OfType<SadkMaterial>().SelectMany(m => m.Textures))
                        if (t.Path is null) unresolved++; else resolved++;
                    bindIsRest += rest;
                    restPoseMeshes += restMeshes;
                    worstRest = MathF.Max(worstRest, worst);
                }
            }
            catch (Exception e) { readFailures.Add($"{job.Name}: {e.Message}"); }
        });
        var readTime = clock.Elapsed;

        output.WriteLine($"{jobs.Count} model jobs, {failures.Count} failed to convert, {readFailures.Count} failed to read back");
        foreach (var f in failures.Concat(readFailures).Order().Take(40)) output.WriteLine("  " + f);
        output.WriteLine($"output: {bytes / 1e6:F1} MB in {outRoot}");
        output.WriteLine($"time: convert {convertTime.TotalSeconds:F1} s, read back and compare {readTime.TotalSeconds:F1} s ({Environment.ProcessorCount} threads)");
        output.WriteLine($"meshes {meshes} (skinned to the file's skeleton {skinnedHere}, to another file's {skinnedElsewhere}), skeletons {skeletons}, animations {animations}, tracks {tracks}");
        output.WriteLine($"skeletons whose inverse bind matrices are the inverse rest pose: {bindIsRest}; skinned meshes checked in rest pose: {restPoseMeshes}, worst deviation {worstRest:G3}");
        output.WriteLine($"texture references: {resolved} resolved, {unresolved} not");
        foreach (var (topic, lines) in report.Topics.Where(t => t.Topic.StartsWith("model", StringComparison.Ordinal)))
        {
            output.WriteLine($"{topic}: {lines.Count} lines, count {report.Count(topic)}");
            foreach (var l in lines.Take(topic.Contains("replaced") || topic.EndsWith("not found") ? 10 : 3)) output.WriteLine("  " + l);
        }

        Assert.Equal(1639, jobs.Count);
        Assert.Empty(failures);
        Assert.Empty(readFailures);
        // 181 skeletons fit their inverse bind matrices before the bake (animation-models.md §2.6); after it four no
        // longer do (deer_model, elk_model, AO_FishingRod01_Model, PV_R_Ship01Model: their bones carry 3x3
        // matrices that FlattenBoneOrientations folds into the child positions)
        Assert.Equal(177, bindIsRest);
        Assert.True(worstRest < 1e-2f, $"skinned rest pose off by {worstRest}");
        Assert.Equal(6462 + 100, resolved);
        Assert.Equal(1967, unresolved);
        Assert.Equal(100, report.Count("model textures: resolved with the extension swapped to .dds"));
        Assert.Equal(139, report.Count("model textures: resolved through a duplicate file name"));
        var replaced = report.Topics.Single(t => t.Topic.StartsWith("model textures: not found, replaced", StringComparison.Ordinal)).Lines;
        Assert.Equal(new[] { "game/character/meshes: 808", "lobby/avatars: 1155" }, replaced);
        Assert.Equal(4, report.Count("model textures: not found"));
    }

    /// <summary>
    /// Skeletons whose inverse bind matrices undo the rest pose (to two decimals, animation-models.md §2.6), and
    /// for the meshes of the same file skinned to them, the largest distance between a skinned rest vertex and the
    /// mesh vertex.
    /// </summary>
    static (int Skeletons, float Worst, int Meshes) RestPose(SadkModel model)
    {
        int rest = 0, meshes = 0;
        float worst = 0;
        foreach (var s in model.Skeletons)
        {
            var world = s.RestWorld();
            bool identity = true;
            for (int b = 0; b < s.Bones.Count && identity; b++)
            {
                var m = s.Bones[b].InverseBind * world[b];
                for (int i = 0; i < 4; i++)
                    for (int j = 0; j < 4; j++)
                        if (MathF.Abs(m[i, j] - (i == j ? 1 : 0)) > 5e-3f * (i == 3 ? MathF.Max(1, world[b].Translation.Length()) : 1)) identity = false;
            }
            if (!identity) continue;
            rest++;
            foreach (var mesh in model.Meshes.Where(m => m.IsSkinned && m.BoneNames.All(b => s.FindBone(b) >= 0)))
            {
                meshes++;
                float scale = 1;
                foreach (var p in mesh.Positions) scale = MathF.Max(scale, p.Length());
                for (int v = 0; v < mesh.VertexCount; v++)
                {
                    var skinned = Vector3.Zero;
                    var w = mesh.Weights![v];
                    float[] ws = { w.X, w.Y, w.Z, w.W };
                    for (int k = 0; k < 4; k++)
                    {
                        if (ws[k] == 0) continue;
                        int bone = s.FindBone(mesh.BoneNames[mesh.Joints![4 * v + k]]);
                        skinned += ws[k] * Vector3.Transform(mesh.Positions[v], s.Bones[bone].InverseBind * world[bone]);
                    }
                    worst = MathF.Max(worst, Vector3.Distance(skinned, mesh.Positions[v]) / scale);
                }
            }
        }
        return (rest, worst, meshes);
    }
}
