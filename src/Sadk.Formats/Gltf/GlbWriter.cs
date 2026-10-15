using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Sadk.Formats.Gltf;

/// <summary>
/// A SadkModel as glTF 2.0 binary (assets.md §6.1, §6.3). The bytes depend on the model alone: fixed property order,
/// no time stamps, invariant number text, every buffer view 4-byte aligned. Layout:
/// <list type="bullet">
/// <item><description>one node per mesh (scene roots, no transform, as glTF wants skinned meshes), then the skeletons' bone nodes
/// (rest pose as translation and rotation), then nodes that animations target but no skeleton of the file has
/// (animation-only files: one flat node per bone name, which only names the target; hierarchy and rest pose live
/// in the skeleton's file);</description></item>
/// <item><description>one glTF mesh per mesh, one primitive per non-empty SadkPrimitive, all sharing the mesh's vertex accessors;
/// triangles in glTF's counter-clockwise order (the model's order with the second and third index swapped);</description></item>
/// <item><description>per skeleton a skin over all its bones (the file's inverse bind matrices; it may be used by no mesh);
/// a skinned mesh whose bones the file's skeleton holds gets a skin over its own bone list (JOINTS_0 / WEIGHTS_0
/// then index that skin, as glTF requires);</description></item>
/// <item><description>a skinned mesh whose skeleton is in another file (settler, animal and ship meshes: 381 meshes) keeps its joints
/// and weights in the application-specific attributes <c>_JOINTS_0</c> (indices into the mesh's bone name list) and
/// <c>_WEIGHTS_0</c>: standard JOINTS_0 needs a skin, and a skin needs joint nodes this file does not have;</description></item>
/// <item><description>animations: LINEAR samplers, input = the key times i * length / keyCount, outputs as stored (nothing
/// resampled). Standard players stop at the last key; the original blends it back to key 0 over one more step
/// when looping (<c>length</c> in the extension).</description></item>
/// </list>
/// <para>
/// The extension <c>SADK_kex</c> keeps what glTF has no place for. Root: <c>name</c> (the KEX name field), <c>source</c> (the
/// file's axes, origin and unitScale, already applied), <c>skeletons</c> [{name, exportName, skin}], <c>emptyAnimations</c>
/// [{index, name, exportName, length, keyCount}] (animations without channels). Mesh: <c>exportName</c>,
/// <c>boneNames</c> (the mesh's own list, duplicates included), <c>emptyPrimitives</c> [{index, material}] (materials of zero
/// triangles, which glTF primitives cannot hold). Material: <c>exportName</c>, <c>textures</c> [{usage, file, path}]
/// (<c>path</c> absent when the original finds nothing). Animation: <c>exportName</c>, <c>length</c>, <c>keyCount</c>.
/// UV sets go to TEXCOORD_0..3, vertex colours to COLOR_0 (unsigned bytes, normalised, the D3DCOLOR values
/// unconverted), the KEX tangent (no handedness, so not glTF's TANGENT) to <c>_TANGENT</c>.
/// </para>
/// </summary>
public static class GlbWriter
{
    public const string ExtensionName = "SADK_kex";

    internal const int UnsignedByte = 5121, UnsignedShort = 5123, UnsignedInt = 5125, Float = 5126;
    internal const int Byte = 5120, Short = 5122;
    const int ArrayBuffer = 34962, ElementArrayBuffer = 34963;

    public static byte[] Write(SadkModel model)
    {
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("glTF buffers are little-endian");
        return new Writer(model).Run();
    }

    sealed class Acc
    {
        public int View, ComponentType, Count;
        public bool Normalized;
        public string Type = "";
        public float[]? Min, Max;
    }

    sealed class NodeOut
    {
        public string Name = "";
        public int Mesh = -1, Skin = -1;
        public readonly List<int> Children = new();
        public Vector3 Translation;
        public Quaternion Rotation = Quaternion.Identity;
    }

    sealed class PrimOut
    {
        public required List<(string Semantic, int Accessor)> Attributes;
        public int Indices, Material = -1;
    }

    sealed class MeshOut
    {
        public required SadkMesh Source;
        public readonly List<PrimOut> Primitives = new();
        public readonly List<(int Index, int Material)> Empty = new();
    }

    sealed class SkinOut
    {
        public string? Name;
        public int InverseBind, Skeleton = -1;
        public required List<int> Joints;
    }

    sealed class AnimOut
    {
        public required SadkAnimation Source;
        public readonly List<(int Sampler, int Node, string Path)> Channels = new();
        public readonly List<(int Input, int Output)> Samplers = new();
    }

    sealed class Writer
    {
        readonly SadkModel model;
        readonly MemoryStream bin = new();
        readonly List<(int Offset, int Length, int Target)> views = new();
        readonly List<Acc> accessors = new();
        readonly List<NodeOut> nodes = new();
        readonly List<int> roots = new();
        readonly List<MeshOut> meshes = new();
        readonly List<SadkMaterial> materials = new();
        readonly Dictionary<SadkMaterial, int> materialIndex = new(ReferenceEqualityComparer.Instance);
        readonly List<SkinOut> skins = new();
        readonly List<AnimOut> animations = new();
        readonly List<(int Index, SadkAnimation Animation)> emptyAnimations = new();
        readonly List<int[]> boneNodes = new();
        readonly List<int> skeletonSkins = new();
        readonly Dictionary<string, List<int>> targetsByName = new(StringComparer.Ordinal);

        public Writer(SadkModel model) => this.model = model;

        public byte[] Run()
        {
            for (int i = 0; i < model.Meshes.Count; i++)
            {
                roots.Add(nodes.Count);
                nodes.Add(new NodeOut { Name = model.Meshes[i].Name, Mesh = i });
            }
            foreach (var s in model.Skeletons) AddSkeleton(s);
            for (int i = 0; i < model.Meshes.Count; i++) AddMesh(i, model.Meshes[i]);
            for (int i = 0; i < model.Animations.Count; i++) AddAnimation(i, model.Animations[i]);
            return Glb(Json());
        }

        // ── binary ──────────────────────────────────────────────────────────────────────────────────────────────
        int View(ReadOnlySpan<byte> data, int target)
        {
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            int offset = (int)bin.Length;
            bin.Write(data);
            views.Add((offset, data.Length, target));
            return views.Count - 1;
        }

        int Accessor(ReadOnlySpan<byte> data, int target, int componentType, string type, int count,
            bool normalized = false, float[]? min = null, float[]? max = null)
        {
            accessors.Add(new Acc
            {
                View = View(data, target), ComponentType = componentType, Type = type, Count = count,
                Normalized = normalized, Min = min, Max = max,
            });
            return accessors.Count - 1;
        }

        static ReadOnlySpan<byte> Bytes<T>(T[] a) where T : struct => MemoryMarshal.AsBytes(a.AsSpan());

        // ── nodes and skins ─────────────────────────────────────────────────────────────────────────────────────
        void AddSkeleton(SadkSkeleton s)
        {
            var ids = new int[s.Bones.Count];
            for (int b = 0; b < s.Bones.Count; b++)
            {
                var bone = s.Bones[b];
                if (bone.Parent >= b) throw new InvalidDataException($"skeleton {s.Name}: bone {bone.Name} has parent {bone.Parent}");
                ids[b] = nodes.Count;
                nodes.Add(new NodeOut { Name = bone.Name, Translation = bone.Translation, Rotation = bone.Rotation });
                if (bone.Parent >= 0) nodes[ids[bone.Parent]].Children.Add(ids[b]);
                else roots.Add(ids[b]);
                if (!targetsByName.TryGetValue(bone.Name, out var list)) targetsByName[bone.Name] = list = new List<int>();
                list.Add(ids[b]);
            }
            boneNodes.Add(ids);
            skeletonSkins.Add(s.Bones.Count > 0 ? AddSkin(s, ids, Enumerable.Range(0, s.Bones.Count).ToList(), s.Name) : -1);
        }

        int AddSkin(SadkSkeleton s, int[] ids, List<int> bones, string? name)
        {
            var ibm = bones.Select(b => s.Bones[b].InverseBind).ToArray();
            var joints = bones.Select(b => ids[b]).ToList();
            // the skeleton's root is the joints' common root when the skeleton has one root (every shipped one)
            int root = s.Bones.Count(b => b.Parent < 0) == 1 ? ids[s.Bones.FindIndex(b => b.Parent < 0)] : -1;
            skins.Add(new SkinOut
            {
                Name = name, Joints = joints, Skeleton = root,
                InverseBind = Accessor(Bytes(ibm), 0, Float, "MAT4", ibm.Length),
            });
            return skins.Count - 1;
        }

        // ── meshes ──────────────────────────────────────────────────────────────────────────────────────────────
        void AddMesh(int index, SadkMesh m)
        {
            int n = m.VertexCount;
            if (n == 0) throw new InvalidDataException($"mesh {m.Name}: no vertices");
            var attrs = new List<(string, int)>();
            var min = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
            var max = new float[] { float.MinValue, float.MinValue, float.MinValue };
            foreach (var p in m.Positions)
            {
                if (!float.IsFinite(p.X + p.Y + p.Z)) throw new InvalidDataException($"mesh {m.Name}: position {p}");
                min[0] = MathF.Min(min[0], p.X); min[1] = MathF.Min(min[1], p.Y); min[2] = MathF.Min(min[2], p.Z);
                max[0] = MathF.Max(max[0], p.X); max[1] = MathF.Max(max[1], p.Y); max[2] = MathF.Max(max[2], p.Z);
            }
            attrs.Add(("POSITION", Accessor(Bytes(m.Positions), ArrayBuffer, Float, "VEC3", n, min: min, max: max)));
            if (m.Normals is not null)
                attrs.Add(("NORMAL", Accessor(Bytes(Check(m.Normals, n, m, "normals")), ArrayBuffer, Float, "VEC3", n)));
            if (m.Tangents is not null)
                attrs.Add(("_TANGENT", Accessor(Bytes(Check(m.Tangents, n, m, "tangents")), ArrayBuffer, Float, "VEC3", n)));
            if (m.Colors is not null) attrs.Add(("COLOR_0", Colors(Check(m.Colors, n, m, "colours"))));
            for (int k = 0; k < m.TexCoords.Count; k++)
                attrs.Add(($"TEXCOORD_{k}", Accessor(Bytes(Check(m.TexCoords[k], n, m, "UVs")), ArrayBuffer, Float, "VEC2", n)));

            int skin = -1;
            if (m.IsSkinned)
            {
                if (m.Joints!.Length != 4 * n) throw new InvalidDataException($"mesh {m.Name}: {m.Joints.Length} joints for {n} vertices");
                Check(m.Weights!, n, m, "weights");
                var joints = m.Joints;
                skin = FindSkin(m, out var map);
                if (map is not null)
                {
                    joints = new ushort[joints.Length];
                    for (int i = 0; i < joints.Length; i++) joints[i] = (ushort)map[m.Joints[i]];
                }
                else if (joints.Any(j => j >= m.BoneNames.Count)) throw new InvalidDataException($"mesh {m.Name}: joint outside the bone list");
                string prefix = skin >= 0 ? "" : "_";
                attrs.Add((prefix + "JOINTS_0", Joints(joints)));
                attrs.Add((prefix + "WEIGHTS_0", Accessor(Bytes(m.Weights!), ArrayBuffer, Float, "VEC4", n)));
            }
            nodes[index].Skin = skin;

            var mo = new MeshOut { Source = m };
            uint top = 0;
            foreach (var p in m.Primitives)
                foreach (var i in p.Indices)
                {
                    if (i >= n) throw new InvalidDataException($"mesh {m.Name}: index {i} of {n} vertices");
                    top = Math.Max(top, i);
                }
            bool shortIndices = top < ushort.MaxValue;   // 65535 is reserved (primitive restart)
            for (int k = 0; k < m.Primitives.Count; k++)
            {
                var p = m.Primitives[k];
                int material = p.Material is null ? -1 : Material(p.Material);
                if (p.Indices.Length == 0) { mo.Empty.Add((k, material)); continue; }
                if (p.Indices.Length % 3 != 0) throw new InvalidDataException($"mesh {m.Name}: {p.Indices.Length} indices are no triangle list");
                int acc;
                if (shortIndices)
                {
                    var idx = new ushort[p.Indices.Length];
                    for (int t = 0; t < idx.Length; t += 3)
                    {
                        idx[t] = (ushort)p.Indices[t]; idx[t + 1] = (ushort)p.Indices[t + 2]; idx[t + 2] = (ushort)p.Indices[t + 1];
                    }
                    acc = Accessor(Bytes(idx), ElementArrayBuffer, UnsignedShort, "SCALAR", idx.Length);
                }
                else
                {
                    var idx = new uint[p.Indices.Length];
                    for (int t = 0; t < idx.Length; t += 3)
                    {
                        idx[t] = p.Indices[t]; idx[t + 1] = p.Indices[t + 2]; idx[t + 2] = p.Indices[t + 1];
                    }
                    acc = Accessor(Bytes(idx), ElementArrayBuffer, UnsignedInt, "SCALAR", idx.Length);
                }
                mo.Primitives.Add(new PrimOut { Attributes = attrs, Indices = acc, Material = material });
            }
            if (mo.Primitives.Count == 0) throw new InvalidDataException($"mesh {m.Name}: no triangles");
            meshes.Add(mo);
        }

        static T[] Check<T>(T[] a, int n, SadkMesh m, string what) =>
            a.Length == n ? a : throw new InvalidDataException($"mesh {m.Name}: {a.Length} {what} for {n} vertices");

        int Colors(Vector4[] c)
        {
            var q = new byte[c.Length * 4];
            bool exact = true;
            for (int i = 0; i < c.Length && exact; i++)
            {
                for (int k = 0; k < 4; k++)
                {
                    float v = k switch { 0 => c[i].X, 1 => c[i].Y, 2 => c[i].Z, _ => c[i].W };
                    q[4 * i + k] = (byte)Math.Clamp(MathF.Round(v * 255f), 0, 255);
                }
                exact = Unorm.U8(q[4 * i], q[4 * i + 1], q[4 * i + 2], q[4 * i + 3]) == c[i];
            }
            return exact
                ? Accessor(q, ArrayBuffer, UnsignedByte, "VEC4", c.Length, normalized: true)
                : Accessor(Bytes(c), ArrayBuffer, Float, "VEC4", c.Length);
        }

        int Joints(ushort[] j)
        {
            if (j.All(x => x < 256))
                return Accessor(j.Select(x => (byte)x).ToArray(), ArrayBuffer, UnsignedByte, "VEC4", j.Length / 4);
            return Accessor(Bytes(j), ArrayBuffer, UnsignedShort, "VEC4", j.Length / 4);
        }

        /// <summary>
        /// The skin of a mesh whose bones are all in one skeleton of this file, over its distinct bone names in list
        /// order; <c>map</c> turns the mesh's joint values into that skin's. -1 and null when no skeleton holds them.
        /// </summary>
        int FindSkin(SadkMesh m, out int[]? map)
        {
            map = null;
            for (int s = 0; s < model.Skeletons.Count; s++)
            {
                var sk = model.Skeletons[s];
                if (m.BoneNames.Any(b => sk.FindBone(b) < 0)) continue;
                var distinct = m.BoneNames.Distinct().ToList();
                map = m.BoneNames.Select(b => distinct.IndexOf(b)).ToArray();
                var bones = distinct.Select(sk.FindBone).ToList();
                var joints = bones.Select(b => boneNodes[s][b]).ToList();
                for (int k = 0; k < skins.Count; k++)
                    if (skins[k].Joints.SequenceEqual(joints)) return k;
                return AddSkin(sk, boneNodes[s], bones, null);
            }
            return -1;
        }

        int Material(SadkMaterial m)
        {
            if (materialIndex.TryGetValue(m, out int i)) return i;
            materials.Add(m);
            return materialIndex[m] = materials.Count - 1;
        }

        // ── animations ──────────────────────────────────────────────────────────────────────────────────────────
        void AddAnimation(int index, SadkAnimation a)
        {
            if (a.KeyCount <= 0 || !(a.Length > 0)) throw new InvalidDataException($"animation {a.Name}: {a.KeyCount} keys over {a.Length} s");
            // 15 shipped files hold an animation without a track that has a channel (map stones, GO_Water01, two
            // ship clips); glTF animations need one, so these stay in the extension
            if (a.Tracks.All(t => t.Translations is null && t.Rotations is null)) { emptyAnimations.Add((index, a)); return; }
            var times = new float[a.KeyCount];
            for (int i = 0; i < times.Length; i++)
            {
                times[i] = a.KeyTime(i);
                if (i > 0 && !(times[i] > times[i - 1])) throw new InvalidDataException($"animation {a.Name}: key times do not increase");
            }
            var ao = new AnimOut { Source = a };
            int input = Accessor(Bytes(times), 0, Float, "SCALAR", times.Length, min: new[] { times[0] }, max: new[] { times[^1] });
            // The k-th track of a bone name targets the k-th node of that name: two shipped door clips animate both
            // `ee_door1` bones of PB_E_Castle01, and glTF allows one channel per node and path.
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in a.Tracks)
            {
                int k = seen.GetValueOrDefault(t.Bone);
                seen[t.Bone] = k + 1;
                if (!targetsByName.TryGetValue(t.Bone, out var list)) targetsByName[t.Bone] = list = new List<int>();
                while (list.Count <= k)
                {
                    roots.Add(nodes.Count);
                    list.Add(nodes.Count);
                    nodes.Add(new NodeOut { Name = t.Bone });
                }
                int node = list[k];
                if (t.Translations is not null)
                {
                    if (t.Translations.Length != a.KeyCount) throw new InvalidDataException($"animation {a.Name}: track {t.Bone} has {t.Translations.Length} keys");
                    ao.Samplers.Add((input, Accessor(Bytes(t.Translations), 0, Float, "VEC3", a.KeyCount)));
                    ao.Channels.Add((ao.Samplers.Count - 1, node, "translation"));
                }
                if (t.Rotations is not null)
                {
                    if (t.Rotations.Length != a.KeyCount) throw new InvalidDataException($"animation {a.Name}: track {t.Bone} has {t.Rotations.Length} keys");
                    ao.Samplers.Add((input, Accessor(Bytes(t.Rotations), 0, Float, "VEC4", a.KeyCount)));
                    ao.Channels.Add((ao.Samplers.Count - 1, node, "rotation"));
                }
            }
            animations.Add(ao);
        }

        // ── JSON ────────────────────────────────────────────────────────────────────────────────────────────────
        string Json()
        {
            var j = new JsonOut();
            j.BeginObject();
            j.Name("asset").BeginObject().Prop("generator", "Sadk.Formats GlbWriter").Prop("version", "2.0").EndObject();
            j.Prop("extensionsUsed", new[] { ExtensionName });
            j.Name("extensions").BeginObject().Name(ExtensionName).BeginObject();
            j.Prop("name", model.Name);
            if (model.Source is { } src)
            {
                j.Name("source").BeginObject();
                j.Prop("axisX", V(src.AxisX)).Prop("axisY", V(src.AxisY)).Prop("axisZ", V(src.AxisZ)).Prop("origin", V(src.Origin));
                j.Prop("unitScale", src.UnitScale).EndObject();
            }
            if (model.Skeletons.Count > 0)
            {
                j.Name("skeletons").BeginArray();
                for (int s = 0; s < model.Skeletons.Count; s++)
                {
                    j.BeginObject().Prop("name", model.Skeletons[s].Name).Prop("exportName", model.Skeletons[s].ExportName);
                    if (skeletonSkins[s] >= 0) j.Prop("skin", skeletonSkins[s]);
                    j.EndObject();
                }
                j.EndArray();
            }
            if (emptyAnimations.Count > 0)
            {
                j.Name("emptyAnimations").BeginArray();
                foreach (var (index, a) in emptyAnimations)
                    j.BeginObject().Prop("index", index).Prop("name", a.Name).Prop("exportName", a.ExportName)
                     .Prop("length", a.Length).Prop("keyCount", a.KeyCount).EndObject();
                j.EndArray();
            }
            j.EndObject().EndObject();

            j.Prop("scene", 0);
            j.Name("scenes").BeginArray().BeginObject();
            if (model.Name.Length > 0) j.Prop("name", model.Name);
            if (roots.Count > 0) j.Prop("nodes", roots);
            j.EndObject().EndArray();

            if (nodes.Count > 0)
            {
                j.Name("nodes").BeginArray();
                foreach (var n in nodes)
                {
                    j.BeginObject().Prop("name", n.Name);
                    if (n.Children.Count > 0) j.Prop("children", n.Children);
                    if (n.Mesh >= 0) j.Prop("mesh", n.Mesh);
                    if (n.Skin >= 0) j.Prop("skin", n.Skin);
                    if (n.Rotation != Quaternion.Identity) j.Prop("rotation", Q(n.Rotation));
                    if (n.Translation != Vector3.Zero) j.Prop("translation", V(n.Translation));
                    j.EndObject();
                }
                j.EndArray();
            }

            if (meshes.Count > 0)
            {
                j.Name("meshes").BeginArray();
                foreach (var m in meshes)
                {
                    j.BeginObject().Prop("name", m.Source.Name);
                    j.Name("primitives").BeginArray();
                    foreach (var p in m.Primitives)
                    {
                        j.BeginObject().Name("attributes").BeginObject();
                        foreach (var (sem, acc) in p.Attributes) j.Prop(sem, acc);
                        j.EndObject().Prop("indices", p.Indices);
                        if (p.Material >= 0) j.Prop("material", p.Material);
                        j.EndObject();
                    }
                    j.EndArray();
                    j.Name("extensions").BeginObject().Name(ExtensionName).BeginObject();
                    j.Prop("exportName", m.Source.ExportName);
                    if (m.Source.BoneNames.Count > 0) j.Prop("boneNames", m.Source.BoneNames);
                    if (m.Empty.Count > 0)
                    {
                        j.Name("emptyPrimitives").BeginArray();
                        foreach (var (index, material) in m.Empty)
                        {
                            j.BeginObject().Prop("index", index);
                            if (material >= 0) j.Prop("material", material);
                            j.EndObject();
                        }
                        j.EndArray();
                    }
                    j.EndObject().EndObject().EndObject();
                }
                j.EndArray();
            }

            if (materials.Count > 0)
            {
                j.Name("materials").BeginArray();
                foreach (var m in materials)
                {
                    j.BeginObject().Prop("name", m.Name);
                    // shown as a plain diffuse surface by other tools; the renderer reads the extension
                    j.Name("pbrMetallicRoughness").BeginObject().Prop("metallicFactor", 0f).EndObject();
                    j.Name("extensions").BeginObject().Name(ExtensionName).BeginObject();
                    j.Prop("exportName", m.ExportName);
                    j.Name("textures").BeginArray();
                    foreach (var t in m.Textures)
                    {
                        j.BeginObject().Prop("usage", t.Usage).Prop("file", t.File);
                        if (t.Path is not null) j.Prop("path", t.Path);
                        j.EndObject();
                    }
                    j.EndArray().EndObject().EndObject().EndObject();
                }
                j.EndArray();
            }

            if (skins.Count > 0)
            {
                j.Name("skins").BeginArray();
                foreach (var s in skins)
                {
                    j.BeginObject();
                    if (s.Name is not null) j.Prop("name", s.Name);
                    j.Prop("inverseBindMatrices", s.InverseBind);
                    if (s.Skeleton >= 0) j.Prop("skeleton", s.Skeleton);
                    j.Prop("joints", s.Joints).EndObject();
                }
                j.EndArray();
            }

            if (animations.Count > 0)
            {
                j.Name("animations").BeginArray();
                foreach (var a in animations)
                {
                    j.BeginObject().Prop("name", a.Source.Name);
                    j.Name("channels").BeginArray();
                    foreach (var (sampler, node, path) in a.Channels)
                        j.BeginObject().Prop("sampler", sampler).Name("target").BeginObject().Prop("node", node).Prop("path", path).EndObject().EndObject();
                    j.EndArray();
                    j.Name("samplers").BeginArray();
                    foreach (var (input, output) in a.Samplers)
                        j.BeginObject().Prop("input", input).Prop("interpolation", "LINEAR").Prop("output", output).EndObject();
                    j.EndArray();
                    j.Name("extensions").BeginObject().Name(ExtensionName).BeginObject();
                    j.Prop("exportName", a.Source.ExportName).Prop("length", a.Source.Length).Prop("keyCount", a.Source.KeyCount);
                    j.EndObject().EndObject().EndObject();
                }
                j.EndArray();
            }

            if (accessors.Count > 0)
            {
                j.Name("accessors").BeginArray();
                foreach (var a in accessors)
                {
                    j.BeginObject().Prop("bufferView", a.View).Prop("componentType", a.ComponentType);
                    if (a.Normalized) j.Prop("normalized", true);
                    j.Prop("count", a.Count).Prop("type", a.Type);
                    if (a.Min is not null) j.Prop("min", a.Min);
                    if (a.Max is not null) j.Prop("max", a.Max);
                    j.EndObject();
                }
                j.EndArray();
                j.Name("bufferViews").BeginArray();
                foreach (var (offset, length, target) in views)
                {
                    j.BeginObject().Prop("buffer", 0);
                    if (offset > 0) j.Prop("byteOffset", offset);
                    j.Prop("byteLength", length);
                    if (target != 0) j.Prop("target", target);
                    j.EndObject();
                }
                j.EndArray();
                j.Name("buffers").BeginArray().BeginObject().Prop("byteLength", bin.Length).EndObject().EndArray();
            }
            j.EndObject();
            return j.ToString();
        }

        static float[] V(Vector3 v) => new[] { v.X, v.Y, v.Z };
        static float[] Q(Quaternion q) => new[] { q.X, q.Y, q.Z, q.W };

        byte[] Glb(string json)
        {
            var text = Encoding.UTF8.GetBytes(json);
            int jsonLength = (text.Length + 3) & ~3;
            int binLength = (int)((bin.Length + 3) & ~3);
            int total = 12 + 8 + jsonLength + (bin.Length > 0 ? 8 + binLength : 0);
            var o = new byte[total];
            var s = o.AsSpan();
            BitConverter.TryWriteBytes(s[0..], 0x46546C67u);           // "glTF"
            BitConverter.TryWriteBytes(s[4..], 2u);
            BitConverter.TryWriteBytes(s[8..], (uint)total);
            BitConverter.TryWriteBytes(s[12..], (uint)jsonLength);
            BitConverter.TryWriteBytes(s[16..], 0x4E4F534Au);          // "JSON"
            text.CopyTo(s[20..]);
            s.Slice(20 + text.Length, jsonLength - text.Length).Fill((byte)' ');
            if (bin.Length > 0)
            {
                int at = 20 + jsonLength;
                BitConverter.TryWriteBytes(s[at..], (uint)binLength);
                BitConverter.TryWriteBytes(s[(at + 4)..], 0x004E4942u);  // "BIN\0"
                bin.GetBuffer().AsSpan(0, (int)bin.Length).CopyTo(s[(at + 8)..]);
            }
            return o;
        }
    }
}

/// <summary>
/// glTF's normalised unsigned byte: c / 255 (glTF 2.0 §3.11), the same expression wherever a model value comes
/// from bytes, so a byte survives a write and a read exactly.
/// </summary>
static class Unorm
{
    public static float U8(byte c) => c / 255f;
    public static Vector4 U8(byte r, byte g, byte b, byte a) => new(U8(r), U8(g), U8(b), U8(a));
}
