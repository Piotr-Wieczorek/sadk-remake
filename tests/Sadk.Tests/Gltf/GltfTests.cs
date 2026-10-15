using System.Numerics;
using System.Text;
using System.Text.Json;
using Sadk.Formats.Gltf;
using Sadk.Formats.Kex;

namespace Sadk.Tests.Gltf;

public class GltfTests
{
    static string? Resolve(string bare) => bare.EndsWith(".tga", StringComparison.OrdinalIgnoreCase) ? null : "game/buildings/" + bare;

    static SadkModel Convert(KexFile kex, List<string>? log = null) => KexToModel.Convert(kex, Resolve, log);

    [Fact]
    public void RoundTrip()
    {
        var model = Convert(SampleKex.Build());
        var back = GlbReader.Read(GlbWriter.Write(model));
        ModelAssert.Equal(model, back);
        // and once more: the read model writes the same bytes
        Assert.Equal(GlbWriter.Write(model), GlbWriter.Write(back));
    }

    [Fact]
    public void RoundTripAnimationOnly()
    {
        var model = Convert(SampleKex.AnimationOnly());
        var glb = GlbWriter.Write(model);
        var back = GlbReader.Read(glb);
        ModelAssert.Equal(model, back);
        Assert.Empty(back.Skeletons);
        Assert.Empty(back.Meshes);
        using var doc = Json(glb);
        var nodes = doc.RootElement.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("name").GetString()).ToList();
        Assert.Equal(new[] { "Bip01", "Bip01 Spine" }, nodes);
    }

    [Fact]
    public void Deterministic()
    {
        var a = GlbWriter.Write(Convert(SampleKex.Build()));
        var b = GlbWriter.Write(Convert(SampleKex.Build()));
        Assert.Equal(a, b);
        Assert.Equal(0, a.Length % 4);
        Assert.Equal((uint)a.Length, BitConverter.ToUInt32(a, 8));
    }

    [Fact]
    public void AxesScaleAndWinding()
    {
        foreach (float unit in new[] { 1f, 100f })
        {
            var kex = SampleKex.Build(unit);
            var model = Convert(kex);
            var house = model.Meshes[0];
            for (int i = 0; i < SampleKex.HousePositions.Length; i++)
            {
                var p = SampleKex.HousePositions[i];
                var want = new Vector3(-p.Y, p.Z, -p.X) / unit;
                Assert.True(Vector3.Distance(want, house.Positions[i]) < 1e-6f, $"{p} → {house.Positions[i]}, want {want}");
            }
            // each triangle reversed for Godot: file (0, 1, 2) → (0, 2, 1)
            Assert.Equal(new uint[] { 0, 2, 1, 0, 3, 2 }, house.Primitives[0].Indices);
            Assert.Empty(house.Primitives[1].Indices);
            Assert.Equal(new uint[] { 1, 2, 4, 3, 0, 5 }, house.Primitives[2].Indices);
        }
        // the glb holds glTF's counter-clockwise order: the file's own
        var glb = GlbWriter.Write(Convert(SampleKex.Build()));
        Assert.Equal(new uint[] { 0, 1, 2, 0, 2, 3 }, Indices(glb, mesh: 0, primitive: 0));
    }

    [Fact]
    public void FrontFacesAgreeWithNormals()
    {
        // a file triangle whose stored normal agrees with its counter-clockwise order (as 1,483,561 shipped ones do)
        var kex = SampleKex.Build();
        var tri = new KexMesh { Name = "t", VertexCount = 3, Indices = new uint[] { 0, 1, 2 } };
        var pos = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) };
        var n = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ };
        tri.Streams.Add(new KexStream { Type = KexStreamType.Position, Data = System.Runtime.InteropServices.MemoryMarshal.AsBytes(pos.AsSpan()).ToArray() });
        tri.Streams.Add(new KexStream { Type = KexStreamType.Normal, Data = System.Runtime.InteropServices.MemoryMarshal.AsBytes(n.AsSpan()).ToArray() });
        kex.Meshes.Clear();
        kex.Meshes.Add(tri);
        var m = Convert(kex).Meshes[0];
        var i = m.Primitives[0].Indices;
        var g = Vector3.Cross(m.Positions[i[1]] - m.Positions[i[0]], m.Positions[i[2]] - m.Positions[i[0]]);
        Assert.True(Vector3.Dot(g, m.Normals![0]) < 0, "the model's order is clockwise seen from the front (Godot)");
        Assert.True(Vector3.Distance(m.Normals[0], new Vector3(0, 1, 0)) < 1e-6f, "file +Z is Godot's +Y");
    }

    [Fact]
    public void SkinnedRestPoseIsTheMesh()
    {
        foreach (float unit in new[] { 1f, 39.37008f })
        {
            var model = Convert(SampleKex.Build(unit));
            var sk = model.Skeletons[0];
            var world = sk.RestWorld();
            for (int b = 0; b < sk.Bones.Count; b++)
                Assert.True(Near(sk.Bones[b].InverseBind * world[b], Matrix4x4.Identity, 1e-5f), $"bone {b}: inverse bind * rest ≠ identity");
            var house = model.Meshes[0];
            for (int v = 0; v < house.VertexCount; v++)
            {
                var skinned = Vector3.Zero;
                var w = house.Weights![v];
                float[] ws = { w.X, w.Y, w.Z, w.W };
                for (int k = 0; k < 4; k++)
                {
                    int bone = sk.FindBone(house.BoneNames[house.Joints![4 * v + k]]);
                    skinned += ws[k] * Vector3.Transform(house.Positions[v], sk.Bones[bone].InverseBind * world[bone]);
                }
                Assert.True(Vector3.Distance(skinned, house.Positions[v]) < 1e-5f, $"vertex {v}: {skinned} ≠ {house.Positions[v]}");
            }
        }
    }

    [Fact]
    public void AnimatedPoseMatchesTheFile()
    {
        // pose at each key, built in the file's space and in the model's, must agree through the import transform
        var kex = SampleKex.Build(100f);
        var model = Convert(kex);
        var tf = new ImportTransform(kex.AxisX, kex.AxisY, kex.AxisZ, kex.Origin, kex.UnitScale);
        var fsk = kex.Skeletons[0];
        var msk = model.Skeletons[0];
        var fa = kex.Animations[0];
        var ma = model.Animations[0];
        var p = new Vector3(0.3f, -2, 7);
        for (int key = 0; key < fa.KeyCount; key++)
        {
            var fw = new Matrix4x4[fsk.Bones.Count];
            var mw = new Matrix4x4[msk.Bones.Count];
            for (int b = 0; b < fsk.Bones.Count; b++)
            {
                // the original: a track's missing channel is position 0 / rotation identity, not the rest value
                var ft = fa.Tracks.Find(t => t.Bone == fsk.Bones[b].Name && (t.Positions ?? (object?)t.Rotations) is not null);
                var fl = ft is null
                    ? Local(fsk.Bones[b].Key.Rotation, fsk.Bones[b].Key.Position)
                    : Local(ft.Rotations?[key] ?? Quaternion.Identity, ft.Positions?[key] ?? Vector3.Zero);
                fw[b] = fsk.Bones[b].Parent >= 0 ? fl * fw[fsk.Bones[b].Parent] : fl;
                var mt = ma.Tracks.Find(t => t.Bone == msk.Bones[b].Name);
                var ml = mt is null ? msk.Bones[b].Local : Local(mt.Rotations![key], mt.Translations![key]);
                mw[b] = msk.Bones[b].Parent >= 0 ? ml * mw[msk.Bones[b].Parent] : ml;
            }
            for (int b = 0; b < 3; b++)
            {
                var want = tf.Point(Vector3.Transform(p, fw[b]));
                var got = Vector3.Transform(tf.Point(p), mw[b]);
                Assert.True(Vector3.Distance(want, got) < 1e-5f, $"key {key} bone {b}: {got} ≠ {want}");
            }
        }
        // rotation keys made sign-continuous (key 2 of `root` was stored negated)
        var r = ma.Tracks[0].Rotations!;
        for (int i = 1; i < r.Length; i++) Assert.True(Quaternion.Dot(r[i], r[i - 1]) >= 0);
        Assert.Equal(1.2f / 4, ma.KeyTime(1), 6);
    }

    [Fact]
    public void WeightsAndNormalsAsTheOriginalUsesThem()
    {
        var log = new List<string>();
        var model = Convert(SampleKex.Build(), log);
        var house = model.Meshes[0];
        for (int v = 0; v < house.VertexCount; v++)
        {
            var w = house.Weights![v];
            Assert.Equal(1f, w.X + w.Y + w.Z + w.W, 5);
            float[] ws = { w.X, w.Y, w.Z, w.W };
            var used = new HashSet<int>();
            for (int k = 0; k < 4; k++)
            {
                Assert.True(ws[k] >= 0);
                int j = house.Joints![4 * v + k];
                if (ws[k] == 0) Assert.Equal(0, j);
                else Assert.True(used.Add(j), $"vertex {v}: joint {j} twice");
                Assert.NotEqual(2, j);   // "child" is listed twice: its first index is used
            }
        }
        // vertex 0: weights 2, 1, 1 over child, root, child → child 0.75, root 0.25
        Assert.Equal(new Vector4(0.75f, 0.25f, 0, 0), house.Weights![0]);
        foreach (var n in house.Normals!) Assert.Equal(1f, n.Length(), 5);
        // the helper's zero normal takes its face's normal (file +Z → Godot +Y)
        var helper = model.Meshes[1];
        Assert.True(Vector3.Distance(helper.Normals![1], Vector3.UnitY) < 1e-6f);
        Assert.Contains(log, l => l.Contains("Box01") && l.Contains("normals"));
        Assert.Contains(log, l => l.Contains("1 tracks without a channel"));
        // a missing channel is written out as the original samples it
        var child = model.Animations[0].Tracks.Find(t => t.Bone == "child")!;
        Assert.All(child.Translations!, t => Assert.Equal(Vector3.Zero, t));
        var grandchild = model.Animations[0].Tracks.Find(t => t.Bone == "grandchild")!;
        Assert.All(grandchild.Rotations!, q => Assert.Equal(Quaternion.Identity, q));
    }

    [Fact]
    public void TexturesAndSkinsInTheGlb()
    {
        var model = Convert(SampleKex.Build());
        var mat = model.Meshes[0].Primitives[0].Material!;
        Assert.Equal(new SadkTexture("DiffuseColor", "PB_B_House01.tga", null), mat.Textures[0]);
        Assert.Equal(new SadkTexture("Self-Illumination", "PB_B_House01_light.dds", "game/buildings/PB_B_House01_light.dds"), mat.Textures[1]);
        using var doc = Json(GlbWriter.Write(model));
        var root = doc.RootElement;
        var meshes = root.GetProperty("meshes").EnumerateArray().ToList();
        var nodes = root.GetProperty("nodes").EnumerateArray().ToList();
        // house: skinned through a skin of its own distinct bones; settler: application-specific attributes
        var houseAttrs = meshes[0].GetProperty("primitives")[0].GetProperty("attributes");
        Assert.True(houseAttrs.TryGetProperty("JOINTS_0", out _));
        Assert.True(houseAttrs.TryGetProperty("TEXCOORD_2", out _));
        Assert.True(houseAttrs.TryGetProperty("_TANGENT", out _));
        var skin = root.GetProperty("skins")[nodes[0].GetProperty("skin").GetInt32()];
        Assert.Equal(new[] { "child", "root", "grandchild" }, skin.GetProperty("joints").EnumerateArray().Select(j => nodes[j.GetInt32()].GetProperty("name").GetString()));
        var settlerAttrs = meshes[2].GetProperty("primitives")[0].GetProperty("attributes");
        Assert.True(settlerAttrs.TryGetProperty("_JOINTS_0", out _));
        Assert.False(settlerAttrs.TryGetProperty("JOINTS_0", out _));
        Assert.False(nodes[2].TryGetProperty("skin", out _));
        // the zero-triangle material is kept in the extension
        Assert.Equal(1, meshes[0].GetProperty("extensions").GetProperty("SADK_kex").GetProperty("emptyPrimitives")[0].GetProperty("index").GetInt32());
        // the two `door` tracks animate the two `door` bones; `missing` gets a node of its own
        var anim = root.GetProperty("animations")[0];
        var targets = anim.GetProperty("channels").EnumerateArray().Select(c => c.GetProperty("target").GetProperty("node").GetInt32()).ToList();
        var doors = targets.Where(t => nodes[t].GetProperty("name").GetString() == "door").Distinct().ToList();
        Assert.Equal(2, doors.Count);
        Assert.Single(nodes, n => n.GetProperty("name").GetString() == "missing");
    }

    [Fact]
    public void ReadsOrdinaryGltf()
    {
        var warnings = new List<string>();
        var model = GlbReader.Read(Encoding.UTF8.GetBytes(GenericGltf.Json()), warnings: warnings);
        // skeleton: the joints, the Armature's quarter turn about X folded into the root bone
        var sk = Assert.Single(model.Skeletons);
        Assert.Equal(new[] { "Hips", "Spine" }, sk.Bones.Select(b => b.Name));
        Assert.Equal(-1, sk.Bones[0].Parent);
        Assert.Equal(0, sk.Bones[1].Parent);
        Assert.True(Vector3.Distance(sk.Bones[0].Translation, new Vector3(0, 0, 1)) < 1e-6f);
        var world = sk.RestWorld();
        for (int b = 0; b < 2; b++) Assert.True(Near(sk.Bones[b].InverseBind * world[b], Matrix4x4.Identity, 1e-5f));
        // the skinned mesh keeps its vertices; the static one gets its node's transform; triangles turned to clockwise
        var body = model.FindMesh("Body")!;
        Assert.Equal(new[] { "Hips", "Spine" }, body.BoneNames);
        Assert.Equal(GenericGltf.Positions, body.Positions);
        Assert.Equal(new ushort[] { 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0 }, body.Joints);
        Assert.Equal(new Vector4(128 / 255f, 127 / 255f, 0, 0), body.Weights![1]);
        Assert.Equal(new uint[] { 0, 2, 1 }, body.Primitives[0].Indices);
        var rock = model.FindMesh("Rock")!;
        Assert.Equal(GenericGltf.Positions.Select(p => p * 2 + new Vector3(5, 0, 0)), rock.Positions);
        Assert.Equal(new uint[] { 0, 2, 1 }, rock.Primitives[0].Indices);
        Assert.Equal("rock.png", rock.Primitives[0].Material!.Texture(SadkTextureUsage.DiffuseColor)!.File);
        // animation: a STEP channel and uneven keys are resampled at the smallest interval (0.3 s)
        var anim = Assert.Single(model.Animations);
        Assert.Equal(4, anim.KeyCount);
        Assert.Equal(1.2f, anim.Length, 5);
        var spine = anim.Tracks.Find(t => t.Bone == "Spine")!;
        Assert.Equal(new[] { new Vector3(0, 1, 0), new Vector3(0, 2, 0), new Vector3(0, 2, 0), new Vector3(0, 2, 0) }, spine.Translations);
        Assert.Null(spine.Rotations);
        var hips = anim.Tracks.Find(t => t.Bone == "Hips")!;
        // key 0: the glTF key (identity) followed by the Armature's turn = the rest rotation
        Assert.True(MathF.Abs(Quaternion.Dot(hips.Rotations![0], sk.Bones[0].Rotation)) > 0.99999f);
        Assert.Contains(warnings, w => w.Contains("COLOR_1"));
    }

    [Fact]
    public void RefusesWhatTheModelCannotHold()
    {
        Assert.Throws<NotSupportedException>(() => GlbReader.Read(Encoding.UTF8.GetBytes(GenericGltf.Json(interpolation: "CUBICSPLINE"))));
        Assert.Throws<NotSupportedException>(() => GlbReader.Read(Encoding.UTF8.GetBytes(GenericGltf.Json(morph: true))));
        Assert.Throws<NotSupportedException>(() => GlbReader.Read(Encoding.UTF8.GetBytes(GenericGltf.Json(required: "KHR_draco_mesh_compression"))));
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────────────────────────────────
    static Matrix4x4 Local(Quaternion q, Vector3 t) { var m = Matrix4x4.CreateFromQuaternion(q); m.Translation = t; return m; }

    static bool Near(Matrix4x4 a, Matrix4x4 b, float eps)
    {
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++)
                if (MathF.Abs(a[i, j] - b[i, j]) > eps) return false;
        return true;
    }

    internal static JsonDocument Json(byte[] glb)
    {
        int length = (int)BitConverter.ToUInt32(glb, 12);
        return JsonDocument.Parse(glb.AsMemory(20, length));
    }

    static uint[] Indices(byte[] glb, int mesh, int primitive)
    {
        using var doc = Json(glb);
        var r = doc.RootElement;
        int acc = r.GetProperty("meshes")[mesh].GetProperty("primitives")[primitive].GetProperty("indices").GetInt32();
        var a = r.GetProperty("accessors")[acc];
        var v = r.GetProperty("bufferViews")[a.GetProperty("bufferView").GetInt32()];
        int binAt = 20 + (int)BitConverter.ToUInt32(glb, 12) + 8;
        int offset = binAt + (v.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0);
        int count = a.GetProperty("count").GetInt32();
        Assert.Equal(5123, a.GetProperty("componentType").GetInt32());
        return Enumerable.Range(0, count).Select(i => (uint)BitConverter.ToUInt16(glb, offset + 2 * i)).ToArray();
    }
}
