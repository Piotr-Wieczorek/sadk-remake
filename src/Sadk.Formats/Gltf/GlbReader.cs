using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Sadk.Formats.Gltf;

/// <summary>
/// Reads glTF 2.0 into a SadkModel: everything GlbWriter writes, exactly, and the ordinary glTF a modder exports
/// (renderer.md §6; mods replace a <c>.kex</c> by a <c>.glb</c> or <c>.gltf</c> at the same logical path, assets.md §5.2).
/// <para>
/// Accepted: <c>.glb</c> with its binary chunk, <c>.gltf</c> JSON with <c>data:</c> buffers or external files through
/// <c>resolveUri</c>; float and (normalised) integer accessors, sparse accessors; triangle lists with or without
/// UNSIGNED_BYTE / SHORT / INT indices; TRS or matrix nodes; skins; LINEAR and STEP samplers. Without the <c>SADK_kex</c>
/// extension: a mesh is named after its node; a static mesh gets its node's world transform baked in; the skeleton
/// is the union of all skins' joints, parents first; bones below non-joint nodes (an <c>Armature</c> node) get those
/// nodes' transforms folded into their rest pose and keys; key times that are not one evenly spaced series from 0 are
/// resampled (the model's keys are evenly spaced); <c>baseColorTexture</c> becomes the <c>DiffuseColor</c> slot.
/// Refused with NotSupportedException: morph targets, more than four influences (JOINTS_1), points and lines,
/// CUBICSPLINE samplers, scaled bones, scale keys other than 1, required extensions it does not know.
/// Ignored (noted in <c>warnings</c>): cameras, lights, embedded images, attributes it has no use for.
/// </para>
/// </summary>
public static class GlbReader
{
    public static SadkModel Read(ReadOnlySpan<byte> data, Func<string, byte[]>? resolveUri = null, List<string>? warnings = null)
    {
        byte[]? bin = null;
        ReadOnlySpan<byte> json;
        if (data.Length >= 12 && BitConverter.ToUInt32(data) == 0x46546C67u)
        {
            if (BitConverter.ToUInt32(data[4..]) != 2) throw new NotSupportedException($"GLB version {BitConverter.ToUInt32(data[4..])}");
            uint total = BitConverter.ToUInt32(data[8..]);
            if (total > data.Length) throw new InvalidDataException($"GLB of {total} bytes holds only {data.Length}");
            data = data[..(int)total];
            int at = 12;
            json = default;
            for (int chunk = 0; at + 8 <= data.Length; chunk++)
            {
                int length = checked((int)BitConverter.ToUInt32(data[at..]));
                uint type = BitConverter.ToUInt32(data[(at + 4)..]);
                if (at + 8 + length > data.Length) throw new InvalidDataException("GLB chunk runs past the end");
                var body = data.Slice(at + 8, length);
                if (chunk == 0 && type != 0x4E4F534Au) throw new InvalidDataException("GLB without a JSON chunk first");
                if (chunk == 0) json = body;
                else if (chunk == 1 && type == 0x004E4942u) bin = body.ToArray();
                at += 8 + ((length + 3) & ~3);
            }
            if (json.IsEmpty) throw new InvalidDataException("GLB without JSON");
        }
        else json = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? data[3..] : data;

        using var doc = JsonDocument.Parse(json.ToArray());
        return new Reader(doc.RootElement, bin, resolveUri, warnings).Run();
    }

    static readonly HashSet<string> KnownRequired = new(StringComparer.Ordinal) { GlbWriter.ExtensionName, "KHR_mesh_quantization", "KHR_texture_transform" };

    sealed class Reader
    {
        readonly JsonElement root;
        readonly byte[]? glbBin;
        readonly Func<string, byte[]>? resolveUri;
        readonly List<string>? warnings;
        readonly Dictionary<int, byte[]> buffers = new();
        readonly SadkModel model = new();

        // nodes
        int count;
        string[] names = Array.Empty<string>();
        int[] parent = Array.Empty<int>();
        Matrix4x4[] local = Array.Empty<Matrix4x4>(), world = Array.Empty<Matrix4x4>();
        JsonElement[] nodeJson = Array.Empty<JsonElement>();
        readonly List<int> order = new();          // the scene's nodes, parents first
        // bones: node → (skeleton, bone) and the transform folded into a bone's keys (null: none)
        readonly Dictionary<int, Matrix4x4?> boneFold = new();
        readonly Dictionary<int, SadkMaterial?> materials = new();

        public Reader(JsonElement root, byte[]? bin, Func<string, byte[]>? resolveUri, List<string>? warnings)
        {
            this.root = root;
            glbBin = bin;
            this.resolveUri = resolveUri;
            this.warnings = warnings;
        }

        void Warn(string s) => warnings?.Add(s);

        public SadkModel Run()
        {
            var version = Obj(root, "asset") is { } asset ? Str(asset, "version") : null;
            if (version is null || !version.StartsWith("2.")) throw new NotSupportedException($"glTF version {version ?? "(none)"}");
            foreach (var e in Arr(root, "extensionsRequired"))
            {
                var name = e.GetString() ?? "";
                if (!KnownRequired.Contains(name) && !name.StartsWith("KHR_materials_", StringComparison.Ordinal))
                    throw new NotSupportedException($"required extension {name}");
            }
            if (Arr(root, "cameras").Any()) Warn("cameras ignored");

            ReadNodes();
            var ext = Ext(root);
            if (ext is { } x)
            {
                model.Name = Str(x, "name") ?? "";
                if (Obj(x, "source") is { } s)
                    model.Source = new SadkSource
                    {
                        AxisX = Vec3(s, "axisX"), AxisY = Vec3(s, "axisY"), AxisZ = Vec3(s, "axisZ"), Origin = Vec3(s, "origin"),
                        UnitScale = (float)(Num(s, "unitScale") ?? 1),
                    };
            }
            else model.Name = SceneElement() is { } sc ? Str(sc, "name") ?? "" : "";

            ReadSkeletons(ext);
            foreach (int n in order)
                if (Int(nodeJson[n], "mesh") is int mesh) model.Meshes.Add(ReadMesh(n, mesh));
            int ai = 0;
            foreach (var a in Arr(root, "animations")) model.Animations.Add(ReadAnimation(a, ai++));
            if (ext is { } y)
                foreach (var e in Arr(y, "emptyAnimations").OrderBy(e => Int(e, "index") ?? 0))
                {
                    int at = Int(e, "index") ?? 0;
                    if (at > model.Animations.Count) throw new InvalidDataException($"empty animation {at}");
                    model.Animations.Insert(at, new SadkAnimation
                    {
                        Name = Str(e, "name") ?? "", ExportName = Str(e, "exportName") ?? "",
                        Length = (float)(Num(e, "length") ?? 0), KeyCount = Int(e, "keyCount") ?? 0,
                    });
                }
            return model;
        }

        // ── nodes ───────────────────────────────────────────────────────────────────────────────────────────────
        JsonElement? SceneElement()
        {
            var scenes = Arr(root, "scenes").ToList();
            if (scenes.Count == 0) return null;
            int s = Int(root, "scene") ?? 0;
            return s < scenes.Count ? scenes[s] : throw new InvalidDataException($"scene {s} of {scenes.Count}");
        }

        void ReadNodes()
        {
            nodeJson = Arr(root, "nodes").ToArray();
            count = nodeJson.Length;
            names = new string[count];
            parent = Enumerable.Repeat(-1, count).ToArray();
            local = new Matrix4x4[count];
            world = new Matrix4x4[count];
            for (int i = 0; i < count; i++)
            {
                var n = nodeJson[i];
                names[i] = Str(n, "name") ?? "";
                foreach (var c in Arr(n, "children"))
                {
                    int ci = c.GetInt32();
                    if (ci < 0 || ci >= count || parent[ci] >= 0) throw new InvalidDataException($"node {ci} has two parents or does not exist");
                    parent[ci] = i;
                }
                local[i] = Local(n, out _, out _, out _);
                if (n.TryGetProperty("extensions", out var ne) && ne.TryGetProperty("KHR_lights_punctual", out _)) Warn($"light at node {names[i]} ignored");
            }
            IEnumerable<int> roots = SceneElement() is { } scene
                ? Arr(scene, "nodes").Select(e => e.GetInt32())
                : Enumerable.Range(0, count).Where(i => parent[i] < 0);
            var stack = new Stack<int>(roots.Reverse());
            var seen = new bool[count];
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                if (i < 0 || i >= count || seen[i]) throw new InvalidDataException($"node {i} is listed twice or does not exist");
                seen[i] = true;
                order.Add(i);
                world[i] = parent[i] >= 0 ? local[i] * world[parent[i]] : local[i];
                foreach (var c in Arr(nodeJson[i], "children").Select(e => e.GetInt32()).Reverse()) stack.Push(c);
            }
        }

        /// <summary>
        /// The node's local matrix in row-vector form. glTF's column-major array of the column-vector matrix is
        /// the row-major array of the row-vector one.
        /// </summary>
        static Matrix4x4 Local(JsonElement n, out Vector3 t, out Quaternion r, out Vector3 s)
        {
            if (n.TryGetProperty("matrix", out var me))
            {
                var a = me.EnumerateArray().Select(e => (float)e.GetDouble()).ToArray();
                if (a.Length != 16) throw new InvalidDataException("node matrix of " + a.Length);
                var m = new Matrix4x4(a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7], a[8], a[9], a[10], a[11], a[12], a[13], a[14], a[15]);
                if (!Matrix4x4.Decompose(m, out s, out r, out t)) throw new NotSupportedException("node matrix that is no TRS");
                return m;
            }
            t = n.TryGetProperty("translation", out var te) ? Vec3(te) : Vector3.Zero;
            r = n.TryGetProperty("rotation", out var re) ? Quat(re) : Quaternion.Identity;
            s = n.TryGetProperty("scale", out var se) ? Vec3(se) : Vector3.One;
            return Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(t);
        }

        // ── skeletons ───────────────────────────────────────────────────────────────────────────────────────────
        void ReadSkeletons(JsonElement? ext)
        {
            var skins = Arr(root, "skins").ToArray();
            if (ext is { } x && x.TryGetProperty("skeletons", out var list))
            {
                foreach (var s in list.EnumerateArray())
                {
                    var sk = new SadkSkeleton { Name = Str(s, "name") ?? "", ExportName = Str(s, "exportName") ?? "" };
                    if (Int(s, "skin") is int si)
                    {
                        var joints = Arr(skins[si], "joints").Select(e => e.GetInt32()).ToList();
                        var ibm = InverseBinds(skins[si], joints.Count);
                        Bones(sk, joints, joints.Select((_, k) => ibm[k]).ToList());
                    }
                    model.Skeletons.Add(sk);
                }
                return;
            }
            if (skins.Length == 0) return;
            // the union of all skins' joints, in scene order (parents first)
            var ibms = new Dictionary<int, Matrix4x4>();
            foreach (var skin in skins)
            {
                var joints = Arr(skin, "joints").Select(e => e.GetInt32()).ToList();
                var ibm = InverseBinds(skin, joints.Count);
                for (int k = 0; k < joints.Count; k++)
                {
                    if (!ibms.TryGetValue(joints[k], out var have)) ibms[joints[k]] = ibm[k];
                    else if (!Near(have, ibm[k], 1e-4f))
                        throw new NotSupportedException($"bone {names[joints[k]]} has two different inverse bind matrices");
                }
            }
            var all = order.Where(ibms.ContainsKey).ToList();
            var first = skins[0];
            int rootJoint = all.FirstOrDefault(-1);
            var skel = new SadkSkeleton { Name = Str(first, "name") ?? (rootJoint >= 0 ? names[rootJoint] : "") };
            Bones(skel, all, all.Select(j => ibms[j]).ToList());
            model.Skeletons.Add(skel);
        }

        Matrix4x4[] InverseBinds(JsonElement skin, int joints)
        {
            if (Int(skin, "inverseBindMatrices") is not int a) return Enumerable.Repeat(Matrix4x4.Identity, joints).ToArray();
            var m = ReaderAccess.Read(a);
            return m.Length >= joints ? m : throw new InvalidDataException($"skin with {joints} joints has {m.Length} inverse bind matrices");
        }

        void Bones(SadkSkeleton sk, List<int> joints, List<Matrix4x4> ibm)
        {
            var index = new Dictionary<int, int>();
            for (int b = 0; b < joints.Count; b++)
            {
                int node = joints[b];
                if (index.ContainsKey(node)) throw new InvalidDataException($"skin lists node {node} twice");
                index[node] = b;
                int p = parent[node];
                while (p >= 0 && !index.ContainsKey(p) && !joints.Contains(p)) p = parent[p];
                int pb = p >= 0 ? (index.TryGetValue(p, out int v) ? v : throw new InvalidDataException($"bone {names[node]} comes before its parent")) : -1;
                var bone = new SadkBone { Name = names[node], Parent = pb, InverseBind = ibm[b] };
                Local(nodeJson[node], out var t, out var r, out var s);
                Matrix4x4? fold = null;
                int modelParent = pb >= 0 ? joints[pb] : -1;
                if (parent[node] != modelParent)
                {
                    // non-joint nodes between the bone and its parent bone: their transforms go into the bone
                    var f = world[parent[node]];
                    if (modelParent >= 0)
                    {
                        if (!Matrix4x4.Invert(world[modelParent], out var inv)) throw new NotSupportedException($"bone {names[modelParent]} is not invertible");
                        f *= inv;
                    }
                    if (!Rigid(f)) throw new NotSupportedException($"bone {names[node]} sits below a scaled node");
                    fold = f;
                    if (!Matrix4x4.Decompose(local[node] * f, out s, out r, out t)) throw new NotSupportedException($"bone {names[node]}: no TRS");
                }
                if (MathF.Abs(s.X - 1) > 1e-3f || MathF.Abs(s.Y - 1) > 1e-3f || MathF.Abs(s.Z - 1) > 1e-3f)
                    throw new NotSupportedException($"bone {names[node]} is scaled ({s}); the original's bones carry no scale");
                bone.Translation = t;
                bone.Rotation = r;
                boneFold[node] = fold;
                sk.Bones.Add(bone);
            }
        }

        static bool Rigid(Matrix4x4 m)
        {
            if (!Matrix4x4.Decompose(m, out var s, out _, out _)) return false;
            return MathF.Abs(s.X - 1) <= 1e-3f && MathF.Abs(s.Y - 1) <= 1e-3f && MathF.Abs(s.Z - 1) <= 1e-3f;
        }

        // ── meshes ──────────────────────────────────────────────────────────────────────────────────────────────
        SadkMesh ReadMesh(int node, int meshIndex)
        {
            var gm = Arr(root, "meshes").ElementAt(meshIndex);
            var ext = Ext(gm);
            var mesh = new SadkMesh
            {
                Name = names[node].Length > 0 ? names[node] : Str(gm, "name") ?? $"mesh{meshIndex}",
                ExportName = ext is { } e0 ? Str(e0, "exportName") ?? "" : "",
            };
            if (ext is { } e1) mesh.BoneNames.AddRange(Arr(e1, "boneNames").Select(b => b.GetString() ?? ""));

            var prims = Arr(gm, "primitives").ToArray();
            if (prims.Length == 0) throw new InvalidDataException($"mesh {mesh.Name} without primitives");
            var attrs = prims.Select(p => p.GetProperty("attributes").EnumerateObject().ToDictionary(a => a.Name, a => a.Value.GetInt32())).ToArray();
            var keys = attrs[0].Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            foreach (var (p, a) in prims.Zip(attrs))
            {
                int mode = Int(p, "mode") ?? 4;
                if (mode != 4) throw new NotSupportedException($"mesh {mesh.Name}: primitive mode {mode}; only triangle lists");
                if (p.TryGetProperty("targets", out _)) throw new NotSupportedException($"mesh {mesh.Name}: morph targets");
                if (!a.Keys.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(keys))
                    throw new NotSupportedException($"mesh {mesh.Name}: its primitives have different vertex attributes");
            }
            foreach (var k in keys)
                if (k is "JOINTS_1" or "WEIGHTS_1") throw new NotSupportedException($"mesh {mesh.Name}: more than four bone influences per vertex");
                else if (!(k is "POSITION" or "NORMAL" or "TANGENT" or "_TANGENT" or "COLOR_0" or "JOINTS_0" or "WEIGHTS_0" or "_JOINTS_0" or "_WEIGHTS_0")
                         && !k.StartsWith("TEXCOORD_", StringComparison.Ordinal))
                    Warn($"mesh {mesh.Name}: attribute {k} ignored");
            if (!keys.Contains("POSITION")) throw new InvalidDataException($"mesh {mesh.Name} without positions");

            // one vertex set: shared when every primitive uses the same accessors (GlbWriter, most exporters),
            // else the primitives' vertices one after the other
            bool shared = attrs.All(a => keys.All(k => a[k] == attrs[0][k]));
            var groups = shared ? new[] { attrs[0] } : attrs;
            var bases = new int[prims.Length];
            int total = 0;
            for (int g = 0; g < groups.Length; g++)
            {
                if (!shared) bases[g] = total;
                total += ReaderAccess.Count(groups[g]["POSITION"]);
            }

            mesh.Positions = Gather(groups, "POSITION", total, 3, v => new Vector3(v[0], v[1], v[2]))!;
            mesh.Normals = Gather(groups, "NORMAL", total, 3, v => new Vector3(v[0], v[1], v[2]));
            mesh.Tangents = Gather(groups, "_TANGENT", total, 3, v => new Vector3(v[0], v[1], v[2]))
                         ?? Gather(groups, "TANGENT", total, 4, v => new Vector3(v[0], v[1], v[2]));
            mesh.Colors = Gather(groups, "COLOR_0", total, -1, v => new Vector4(v[0], v[1], v[2], v.Length > 3 ? v[3] : 1f));
            for (int k = 0; keys.Contains($"TEXCOORD_{k}"); k++)
                mesh.TexCoords.Add(Gather(groups, $"TEXCOORD_{k}", total, 2, v => new Vector2(v[0], v[1]))!);

            int skinIndex = Int(nodeJson[node], "skin") ?? -1;
            if (keys.Contains("JOINTS_0") && keys.Contains("WEIGHTS_0"))
            {
                if (skinIndex < 0) Warn($"mesh {mesh.Name}: joints without a skin ignored");
                else
                {
                    var skinJoints = Arr(Arr(root, "skins").ElementAt(skinIndex), "joints").Select(e => names[e.GetInt32()]).ToList();
                    int[] map;
                    if (mesh.BoneNames.Count > 0)
                        map = skinJoints.Select(n => mesh.BoneNames.IndexOf(n) is int i and >= 0 ? i
                            : throw new InvalidDataException($"mesh {mesh.Name}: skin joint {n} is not in its bone list")).ToArray();
                    else
                    {
                        mesh.BoneNames.AddRange(skinJoints);
                        map = Enumerable.Range(0, skinJoints.Count).ToArray();
                    }
                    mesh.Joints = Joints(groups, "JOINTS_0", total, map, mesh.Name);
                    mesh.Weights = Gather(groups, "WEIGHTS_0", total, 4, v => new Vector4(v[0], v[1], v[2], v[3]));
                }
            }
            else if (keys.Contains("_JOINTS_0") && keys.Contains("_WEIGHTS_0"))
            {
                if (mesh.BoneNames.Count == 0) Warn($"mesh {mesh.Name}: _JOINTS_0 without bone names ignored");
                else
                {
                    mesh.Joints = Joints(groups, "_JOINTS_0", total, null, mesh.Name);
                    mesh.Weights = Gather(groups, "_WEIGHTS_0", total, 4, v => new Vector4(v[0], v[1], v[2], v[3]));
                }
            }

            // a static mesh gets its node's world transform; glTF ignores it for a skinned one
            bool flip = false;
            if (!mesh.IsSkinned && world[node] != Matrix4x4.Identity) flip = Bake(mesh, world[node]);

            for (int p = 0; p < prims.Length; p++)
            {
                int vertices = ReaderAccess.Count(attrs[p]["POSITION"]);
                uint[] idx = Int(prims[p], "indices") is int ia
                    ? ReaderAccess.UInts(ia, out _)
                    : Enumerable.Range(0, vertices).Select(i => (uint)i).ToArray();
                if (idx.Length % 3 != 0) throw new InvalidDataException($"mesh {mesh.Name}: {idx.Length} indices are no triangle list");
                uint b = (uint)bases[p];
                var tri = new uint[idx.Length];
                for (int t = 0; t < idx.Length; t += 3)
                {
                    // glTF's counter-clockwise front faces to the model's clockwise ones
                    tri[t] = idx[t] + b;
                    tri[t + 1] = idx[t + (flip ? 1 : 2)] + b;
                    tri[t + 2] = idx[t + (flip ? 2 : 1)] + b;
                }
                foreach (var i in tri)
                    if (i >= total) throw new InvalidDataException($"mesh {mesh.Name}: index {i} of {total} vertices");
                mesh.Primitives.Add(new SadkPrimitive { Material = Int(prims[p], "material") is int mi ? Material(mi) : null, Indices = tri });
            }
            if (ext is { } e2)
                foreach (var empty in Arr(e2, "emptyPrimitives").OrderBy(x => Int(x, "index") ?? 0))
                {
                    int at = Int(empty, "index") ?? 0;
                    if (at > mesh.Primitives.Count) throw new InvalidDataException($"mesh {mesh.Name}: empty primitive {at}");
                    mesh.Primitives.Insert(at, new SadkPrimitive { Material = Int(empty, "material") is int mi ? Material(mi) : null });
                }
            return mesh;
        }

        /// <summary>
        /// Puts a world transform into a static mesh; true when it mirrors (the triangles then turn around).
        /// </summary>
        static bool Bake(SadkMesh mesh, Matrix4x4 m)
        {
            for (int i = 0; i < mesh.Positions.Length; i++) mesh.Positions[i] = Vector3.Transform(mesh.Positions[i], m);
            var linear = m with { M41 = 0, M42 = 0, M43 = 0 };
            Matrix4x4.Invert(linear, out var inv);
            var normalMatrix = Matrix4x4.Transpose(inv);
            if (mesh.Normals is { } n)
                for (int i = 0; i < n.Length; i++) n[i] = Unit(Vector3.TransformNormal(n[i], normalMatrix));
            if (mesh.Tangents is { } t)
                for (int i = 0; i < t.Length; i++) t[i] = Unit(Vector3.TransformNormal(t[i], linear));
            return linear.GetDeterminant() < 0;
        }

        static Vector3 Unit(Vector3 v) { float l = v.Length(); return l > 0 ? v / l : v; }

        T[]? Gather<T>(Dictionary<string, int>[] groups, string semantic, int total, int components, Func<float[], T> make)
        {
            if (!groups[0].ContainsKey(semantic)) return null;
            var result = new T[total];
            int at = 0;
            var tmp = new float[4];
            foreach (var g in groups)
            {
                var f = ReaderAccess.Floats(g[semantic], out int c);
                if (components > 0 && c != components) throw new InvalidDataException($"{semantic} has {c} components, not {components}");
                if (components < 0 && c is not (3 or 4)) throw new InvalidDataException($"{semantic} has {c} components");
                var v = new float[c];
                for (int i = 0; i < f.Length / c; i++)
                {
                    Array.Copy(f, i * c, v, 0, c);
                    result[at++] = make(v);
                }
            }
            if (at != total) throw new InvalidDataException($"{semantic}: {at} values for {total} vertices");
            return result;
        }

        ushort[] Joints(Dictionary<string, int>[] groups, string semantic, int total, int[]? map, string mesh)
        {
            var result = new ushort[total * 4];
            int at = 0;
            foreach (var g in groups)
            {
                var j = ReaderAccess.UInts(g[semantic], out int c);
                if (c != 4) throw new InvalidDataException($"{semantic} has {c} components");
                foreach (var v in j)
                {
                    uint x = map is null ? v : v < map.Length ? (uint)map[v] : throw new InvalidDataException($"mesh {mesh}: joint {v} outside its skin");
                    result[at++] = checked((ushort)x);
                }
            }
            if (at != result.Length) throw new InvalidDataException($"{semantic}: {at / 4} values for {total} vertices");
            return result;
        }

        SadkMaterial? Material(int index)
        {
            if (materials.TryGetValue(index, out var m)) return m;
            var gm = Arr(root, "materials").ElementAt(index);
            m = new SadkMaterial { Name = Str(gm, "name") ?? "" };
            if (Ext(gm) is { } ext)
            {
                m.ExportName = Str(ext, "exportName") ?? "";
                foreach (var t in Arr(ext, "textures"))
                    m.Textures.Add(new SadkTexture(Str(t, "usage") ?? "", Str(t, "file") ?? "", Str(t, "path")));
            }
            else if (Obj(gm, "pbrMetallicRoughness") is { } pbr && Obj(pbr, "baseColorTexture") is { } bct && Int(bct, "index") is int ti)
            {
                var tex = Arr(root, "textures").ElementAt(ti);
                if (Int(tex, "source") is int si && Str(Arr(root, "images").ElementAt(si), "uri") is { } uri && !uri.StartsWith("data:", StringComparison.Ordinal))
                {
                    var path = Uri.UnescapeDataString(uri).Replace('\\', '/');
                    m.Textures.Add(new SadkTexture(SadkTextureUsage.DiffuseColor, path[(path.LastIndexOf('/') + 1)..], null));
                }
                else Warn($"material {m.Name}: embedded base colour image ignored; give textures as files");
            }
            return materials[index] = m;
        }

        // ── animations ──────────────────────────────────────────────────────────────────────────────────────────
        sealed class Channel
        {
            public required float[] Times;
            public required float[] Values;
            public required int Components;
            public required bool Step;
        }

        SadkAnimation ReadAnimation(JsonElement a, int index)
        {
            var anim = new SadkAnimation { Name = Str(a, "name") ?? $"animation{index}" };
            var ext = Ext(a);
            var samplers = Arr(a, "samplers").ToArray();
            var byNode = new List<(int Node, Channel? T, Channel? R)>();
            foreach (var c in Arr(a, "channels"))
            {
                var target = c.GetProperty("target");
                if (Int(target, "node") is not int node) { Warn($"animation {anim.Name}: channel without a node ignored"); continue; }
                var path = Str(target, "path") ?? "";
                var s = samplers[c.GetProperty("sampler").GetInt32()];
                var interpolation = Str(s, "interpolation") ?? "LINEAR";
                if (interpolation is not ("LINEAR" or "STEP")) throw new NotSupportedException($"animation {anim.Name}: {interpolation} interpolation");
                var ch = new Channel
                {
                    Times = ReaderAccess.Floats(s.GetProperty("input").GetInt32(), out _),
                    Values = ReaderAccess.Floats(s.GetProperty("output").GetInt32(), out int comps),
                    Components = comps, Step = interpolation == "STEP",
                };
                if (ch.Values.Length != ch.Times.Length * comps) throw new InvalidDataException($"animation {anim.Name}: sampler output count");
                if (path == "scale")
                {
                    if (ch.Values.Any(v => MathF.Abs(v - 1) > 1e-3f)) throw new NotSupportedException($"animation {anim.Name}: scale keys on {names[node]}");
                    continue;
                }
                if (path == "weights") throw new NotSupportedException($"animation {anim.Name}: morph target weights");
                if (path is not ("translation" or "rotation")) { Warn($"animation {anim.Name}: path {path} ignored"); continue; }
                int at = byNode.FindIndex(x => x.Node == node);
                if (at < 0) { byNode.Add((node, null, null)); at = byNode.Count - 1; }
                var entry = byNode[at];
                if (path == "translation") entry.T = ch; else entry.R = ch;
                byNode[at] = entry;
            }

            var all = byNode.SelectMany(x => new[] { x.T, x.R }).OfType<Channel>().ToList();
            if (ext is { } e)
            {
                anim.ExportName = Str(e, "exportName") ?? "";
                anim.Length = (float)(Num(e, "length") ?? 0);
                anim.KeyCount = Int(e, "keyCount") ?? 0;
            }
            else Grid(anim, all);
            if (anim.KeyCount <= 0 || !(anim.Length > 0)) throw new InvalidDataException($"animation {anim.Name}: {anim.KeyCount} keys over {anim.Length} s");
            var grid = Enumerable.Range(0, anim.KeyCount).Select(anim.KeyTime).ToArray();

            foreach (var (node, t, r) in byNode)
            {
                var track = new SadkTrack { Bone = names[node] };
                if (t is not null)
                {
                    var v = OnGrid(t, grid);
                    track.Translations = Enumerable.Range(0, grid.Length).Select(i => new Vector3(v[3 * i], v[3 * i + 1], v[3 * i + 2])).ToArray();
                }
                if (r is not null)
                {
                    var v = OnGrid(r, grid, rotation: true);
                    track.Rotations = Enumerable.Range(0, grid.Length).Select(i => new Quaternion(v[4 * i], v[4 * i + 1], v[4 * i + 2], v[4 * i + 3])).ToArray();
                }
                if (boneFold.TryGetValue(node, out var fold) && fold is { } f)
                {
                    // keys are local to the glTF parent; the model's bone is local to its parent bone
                    Matrix4x4.Decompose(f, out _, out var fr, out var ft);
                    if (track.Translations is { } tr)
                        for (int i = 0; i < tr.Length; i++) tr[i] = Vector3.Transform(tr[i], fr) + ft;
                    if (track.Rotations is { } rr)
                        for (int i = 0; i < rr.Length; i++) rr[i] = Quaternion.Concatenate(rr[i], fr);
                }
                anim.Tracks.Add(track);
            }
            return anim;
        }

        /// <summary>
        /// Without the extension: one evenly spaced series from 0 shared by every channel keeps its keys (key count n,
        /// length n steps: the original's loop blends the last key back to the first over one step); anything else
        /// is resampled at the smallest key interval (at most 120 keys per second).
        /// </summary>
        static void Grid(SadkAnimation anim, List<Channel> all)
        {
            if (all.Count == 0) { anim.KeyCount = 1; anim.Length = 1f / 30; return; }
            var t0 = all[0].Times;
            bool same = all.All(c => !c.Step && c.Times.AsSpan().SequenceEqual(t0));
            if (same && t0.Length == 1 && MathF.Abs(t0[0]) <= 1e-6f) { anim.KeyCount = 1; anim.Length = 1f / 30; return; }
            if (same && t0.Length > 1 && MathF.Abs(t0[0]) <= 1e-6f)
            {
                float step = t0[^1] / (t0.Length - 1);
                if (step > 0 && t0.Select((t, i) => MathF.Abs(t - i * step)).Max() <= 1e-4f * MathF.Max(step, 1e-3f))
                {
                    anim.KeyCount = t0.Length;
                    anim.Length = t0.Length * step;
                    return;
                }
            }
            float end = all.Max(c => c.Times.Length > 0 ? c.Times[^1] : 0);
            float min = float.MaxValue;
            foreach (var c in all)
                for (int i = 1; i < c.Times.Length; i++)
                    if (c.Times[i] - c.Times[i - 1] > 1e-6f) min = MathF.Min(min, c.Times[i] - c.Times[i - 1]);
            float dt = min == float.MaxValue ? 1f / 30 : MathF.Max(min, 1f / 120);
            anim.KeyCount = (int)MathF.Round(end / dt) + 1;
            anim.Length = anim.KeyCount * dt;
        }

        /// <summary>
        /// The channel's values at the grid times: taken as they are when its keys are the grid, else sampled.
        /// </summary>
        static float[] OnGrid(Channel c, float[] grid, bool rotation = false)
        {
            int k = c.Components;
            if (!c.Step && c.Times.Length == grid.Length
                && c.Times.Select((t, i) => MathF.Abs(t - grid[i])).DefaultIfEmpty(0).Max() <= 1e-5f * MathF.Max(1, grid[^1]))
                return c.Values;
            var o = new float[grid.Length * k];
            for (int g = 0; g < grid.Length; g++)
            {
                float t = grid[g];
                int i = Array.BinarySearch(c.Times, t);
                if (i < 0) i = ~i - 1;
                if (i < 0) { Array.Copy(c.Values, 0, o, g * k, k); continue; }
                if (c.Step || i >= c.Times.Length - 1 || c.Times[i] == t) { Array.Copy(c.Values, i * k, o, g * k, k); continue; }
                float u = (t - c.Times[i]) / (c.Times[i + 1] - c.Times[i]);
                if (rotation)
                {
                    var a = new Quaternion(c.Values[i * 4], c.Values[i * 4 + 1], c.Values[i * 4 + 2], c.Values[i * 4 + 3]);
                    var b = new Quaternion(c.Values[i * 4 + 4], c.Values[i * 4 + 5], c.Values[i * 4 + 6], c.Values[i * 4 + 7]);
                    var q = Quaternion.Slerp(a, b, u);
                    o[g * 4] = q.X; o[g * 4 + 1] = q.Y; o[g * 4 + 2] = q.Z; o[g * 4 + 3] = q.W;
                }
                else
                    for (int j = 0; j < k; j++) o[g * k + j] = c.Values[i * k + j] + (c.Values[(i + 1) * k + j] - c.Values[i * k + j]) * u;
            }
            return o;
        }

        // ── accessors ───────────────────────────────────────────────────────────────────────────────────────────
        Access? access;
        Access ReaderAccess => access ??= new Access(this);

        sealed class Access
        {
            readonly Reader r;
            readonly JsonElement[] accessors, views;
            public Access(Reader r)
            {
                this.r = r;
                accessors = Arr(r.root, "accessors").ToArray();
                views = Arr(r.root, "bufferViews").ToArray();
            }

            public int Count(int index) => accessors[index].GetProperty("count").GetInt32();

            static int Components(string type) => type switch
            {
                "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16,
                _ => throw new NotSupportedException($"accessor type {type}"),
            };

            static int Size(int componentType) => componentType switch
            {
                GlbWriter.Byte or GlbWriter.UnsignedByte => 1,
                GlbWriter.Short or GlbWriter.UnsignedShort => 2,
                GlbWriter.UnsignedInt or GlbWriter.Float => 4,
                _ => throw new InvalidDataException($"component type {componentType}"),
            };

            /// <summary>
            /// Every component as a double, element after element, sparse values applied.
            /// </summary>
            double[] Raw(int index, out int components, out int componentType, out bool normalized)
            {
                var a = accessors[index];
                componentType = a.GetProperty("componentType").GetInt32();
                normalized = a.TryGetProperty("normalized", out var ne) && ne.GetBoolean();
                components = Components(Str(a, "type") ?? "");
                int count = a.GetProperty("count").GetInt32();
                int size = Size(componentType);
                if (components == 16 && size != 4) throw new NotSupportedException("matrices of other than floats");
                var o = new double[count * components];
                if (Int(a, "bufferView") is int vi)
                {
                    var (data, start, stride) = View(vi);
                    start += Int(a, "byteOffset") ?? 0;
                    if (stride == 0) stride = size * components;
                    for (int e = 0; e < count; e++)
                        for (int c = 0; c < components; c++)
                            o[e * components + c] = Component(data, start + e * stride + c * size, componentType);
                }
                if (Obj(a, "sparse") is { } sp)
                {
                    int n = sp.GetProperty("count").GetInt32();
                    var ie = sp.GetProperty("indices");
                    var ve = sp.GetProperty("values");
                    var (id, istart, _) = View(ie.GetProperty("bufferView").GetInt32());
                    istart += Int(ie, "byteOffset") ?? 0;
                    int ict = ie.GetProperty("componentType").GetInt32();
                    var (vd, vstart, _) = View(ve.GetProperty("bufferView").GetInt32());
                    vstart += Int(ve, "byteOffset") ?? 0;
                    for (int k = 0; k < n; k++)
                    {
                        int e = (int)Component(id, istart + k * Size(ict), ict);
                        if (e >= count) throw new InvalidDataException("sparse index past the accessor");
                        for (int c = 0; c < components; c++)
                            o[e * components + c] = Component(vd, vstart + (k * components + c) * size, componentType);
                    }
                }
                return o;
            }

            (byte[] Data, int Start, int Stride) View(int index)
            {
                var v = views[index];
                var data = r.Buffer(v.GetProperty("buffer").GetInt32());
                int start = Int(v, "byteOffset") ?? 0, length = v.GetProperty("byteLength").GetInt32();
                if (start + length > data.Length) throw new InvalidDataException($"buffer view {index} runs past its buffer");
                return (data, start, Int(v, "byteStride") ?? 0);
            }

            static double Component(byte[] d, int at, int type) => type switch
            {
                GlbWriter.Float => BitConverter.ToSingle(d, at),
                GlbWriter.UnsignedByte => d[at],
                GlbWriter.Byte => (sbyte)d[at],
                GlbWriter.UnsignedShort => BitConverter.ToUInt16(d, at),
                GlbWriter.Short => BitConverter.ToInt16(d, at),
                GlbWriter.UnsignedInt => BitConverter.ToUInt32(d, at),
                _ => throw new InvalidDataException($"component type {type}"),
            };

            public float[] Floats(int index, out int components)
            {
                var raw = Raw(index, out components, out int type, out bool normalized);
                var o = new float[raw.Length];
                for (int i = 0; i < raw.Length; i++)
                    o[i] = !normalized ? (float)raw[i] : type switch
                    {
                        GlbWriter.UnsignedByte => Unorm.U8((byte)raw[i]),
                        GlbWriter.UnsignedShort => (float)(raw[i] / 65535.0),
                        GlbWriter.Byte => MathF.Max((float)(raw[i] / 127.0), -1f),
                        GlbWriter.Short => MathF.Max((float)(raw[i] / 32767.0), -1f),
                        _ => throw new InvalidDataException("normalised component type " + type),
                    };
                return o;
            }

            public uint[] UInts(int index, out int components)
            {
                var raw = Raw(index, out components, out int type, out _);
                if (type is GlbWriter.Float or GlbWriter.Byte or GlbWriter.Short) throw new InvalidDataException($"integer accessor of type {type}");
                return raw.Select(x => (uint)x).ToArray();
            }

            public Matrix4x4[] Read(int index)
            {
                var f = Floats(index, out int c);
                if (c != 16) throw new InvalidDataException("inverse bind matrices are no MAT4");
                var m = new Matrix4x4[f.Length / 16];
                for (int i = 0; i < m.Length; i++)
                    m[i] = new Matrix4x4(f[i * 16], f[i * 16 + 1], f[i * 16 + 2], f[i * 16 + 3], f[i * 16 + 4], f[i * 16 + 5], f[i * 16 + 6], f[i * 16 + 7],
                        f[i * 16 + 8], f[i * 16 + 9], f[i * 16 + 10], f[i * 16 + 11], f[i * 16 + 12], f[i * 16 + 13], f[i * 16 + 14], f[i * 16 + 15]);
                return m;
            }
        }

        byte[] Buffer(int index)
        {
            if (buffers.TryGetValue(index, out var b)) return b;
            var be = Arr(root, "buffers").ElementAt(index);
            if (Str(be, "uri") is { } uri)
            {
                if (uri.StartsWith("data:", StringComparison.Ordinal))
                {
                    int comma = uri.IndexOf(',');
                    if (comma < 0 || !uri[..comma].EndsWith(";base64", StringComparison.Ordinal)) throw new NotSupportedException("data URI that is not base64");
                    b = Convert.FromBase64String(uri[(comma + 1)..]);
                }
                else if (resolveUri is null) throw new NotSupportedException($"buffer {index} is the file {uri}, and no resolver was given");
                else b = resolveUri(Uri.UnescapeDataString(uri));
            }
            else if (index == 0 && glbBin is not null) b = glbBin;
            else throw new InvalidDataException($"buffer {index} has no data");
            if (b.Length < (Int(be, "byteLength") ?? 0)) throw new InvalidDataException($"buffer {index} is shorter than its byteLength");
            return buffers[index] = b;
        }

        // ── JSON helpers ────────────────────────────────────────────────────────────────────────────────────────
        static JsonElement? Ext(JsonElement e) =>
            e.TryGetProperty("extensions", out var x) && x.TryGetProperty(GlbWriter.ExtensionName, out var s) ? s : null;
        static JsonElement? Obj(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;
        static IEnumerable<JsonElement> Arr(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();
        static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static int? Int(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        static double? Num(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        static Vector3 Vec3(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? Vec3(v) : Vector3.Zero;
        static Vector3 Vec3(JsonElement a)
        {
            var f = a.EnumerateArray().Select(x => (float)x.GetDouble()).ToArray();
            return f.Length == 3 ? new Vector3(f[0], f[1], f[2]) : throw new InvalidDataException("vector of " + f.Length);
        }
        static Quaternion Quat(JsonElement a)
        {
            var f = a.EnumerateArray().Select(x => (float)x.GetDouble()).ToArray();
            return f.Length == 4 ? new Quaternion(f[0], f[1], f[2], f[3]) : throw new InvalidDataException("quaternion of " + f.Length);
        }

        static bool Near(Matrix4x4 a, Matrix4x4 b, float eps)
        {
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    if (MathF.Abs(a[i, j] - b[i, j]) > eps * MathF.Max(1, MathF.Abs(a[i, j]))) return false;
            return true;
        }
    }
}
