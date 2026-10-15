using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Sadk.Tests.Gltf;

/// <summary>
/// A small <c>.gltf</c> as a modelling tool exports it (no SADK_kex extension): an <c>Armature</c> node turned a quarter
/// about X above two joints, a skinned mesh below the Armature, a static mesh with a transform and a texture file,
/// byte indices, normalised byte weights, a non-indexed primitive, an extra COLOR_1 set, and an animation whose
/// two channels have different, partly uneven key times, one of them STEP.
/// </summary>
static class GenericGltf
{
    public static readonly Vector3[] Positions = { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) };

    public static string Json(string interpolation = "LINEAR", bool morph = false, string? required = null)
    {
        var bin = new List<byte>();
        var views = new List<string>();
        var accessors = new List<string>();
        int Add<T>(T[] data, string type, int componentType, int count, string extra = "") where T : struct
        {
            while (bin.Count % 4 != 0) bin.Add(0);
            views.Add($"{{\"buffer\":0,\"byteOffset\":{bin.Count},\"byteLength\":{MemoryMarshal.AsBytes(data.AsSpan()).Length}}}");
            bin.AddRange(MemoryMarshal.AsBytes(data.AsSpan()).ToArray());
            accessors.Add($"{{\"bufferView\":{views.Count - 1},\"componentType\":{componentType},\"count\":{count},\"type\":\"{type}\"{extra}}}");
            return accessors.Count - 1;
        }
        string F(float f) => f.ToString("R", CultureInfo.InvariantCulture);

        var arm = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
        var wArm = Matrix4x4.CreateFromQuaternion(arm);
        var wHips = Matrix4x4.CreateTranslation(0, 1, 0) * wArm;
        var wSpine = Matrix4x4.CreateTranslation(0, 1, 0) * wHips;
        Matrix4x4.Invert(wHips, out var iHips);
        Matrix4x4.Invert(wSpine, out var iSpine);

        int pos = Add(Positions, "VEC3", 5126, 3, ",\"min\":[0,0,0],\"max\":[1,1,0]");
        int nrm = Add(new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ }, "VEC3", 5126, 3);
        int joints = Add(new byte[] { 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0 }, "VEC4", 5121, 3);
        int weights = Add(new byte[] { 255, 0, 0, 0, 128, 127, 0, 0, 255, 0, 0, 0 }, "VEC4", 5121, 3, ",\"normalized\":true");
        int ibm = Add(new[] { iHips, iSpine }, "MAT4", 5126, 2);
        int inA = Add(new[] { 0f, 0.5f, 1f }, "SCALAR", 5126, 3, ",\"min\":[0],\"max\":[1]");
        int outA = Add(new[] { Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1f) }, "VEC4", 5126, 3);
        int inB = Add(new[] { 0f, 0.3f }, "SCALAR", 5126, 2, ",\"min\":[0],\"max\":[0.3]");
        int outB = Add(new[] { new Vector3(0, 1, 0), new Vector3(0, 2, 0) }, "VEC3", 5126, 2);
        int idx = Add(new byte[] { 0, 1, 2 }, "SCALAR", 5121, 3);

        string uri = "data:application/octet-stream;base64," + System.Convert.ToBase64String(bin.ToArray());
        var s = new StringBuilder();
        s.Append("{\"asset\":{\"version\":\"2.0\",\"generator\":\"test\"},");
        if (required is not null) s.Append($"\"extensionsUsed\":[\"{required}\"],\"extensionsRequired\":[\"{required}\"],");
        s.Append("\"scene\":0,\"scenes\":[{\"name\":\"generic\",\"nodes\":[0,4]}],");
        s.Append("\"nodes\":[");
        s.Append($"{{\"name\":\"Armature\",\"rotation\":[{F(arm.X)},{F(arm.Y)},{F(arm.Z)},{F(arm.W)}],\"children\":[1,3]}},");
        s.Append("{\"name\":\"Hips\",\"translation\":[0,1,0],\"children\":[2]},");
        s.Append("{\"name\":\"Spine\",\"translation\":[0,1,0]},");
        s.Append("{\"name\":\"Body\",\"mesh\":0,\"skin\":0},");
        s.Append("{\"name\":\"Rock\",\"mesh\":1,\"translation\":[5,0,0],\"scale\":[2,2,2]}],");
        s.Append("\"meshes\":[");
        s.Append($"{{\"name\":\"BodyMesh\",\"primitives\":[{{\"attributes\":{{\"POSITION\":{pos},\"JOINTS_0\":{joints},\"WEIGHTS_0\":{weights},\"COLOR_1\":{pos}}},\"indices\":{idx}");
        if (morph) s.Append($",\"targets\":[{{\"POSITION\":{pos}}}]");
        s.Append("}]},");
        s.Append($"{{\"name\":\"RockMesh\",\"primitives\":[{{\"attributes\":{{\"POSITION\":{pos},\"NORMAL\":{nrm}}},\"material\":0}}]}}],");
        s.Append("\"materials\":[{\"name\":\"rock\",\"pbrMetallicRoughness\":{\"baseColorTexture\":{\"index\":0}}}],");
        s.Append("\"textures\":[{\"source\":0}],\"images\":[{\"uri\":\"textures/rock.png\"}],");
        s.Append($"\"skins\":[{{\"inverseBindMatrices\":{ibm},\"joints\":[1,2]}}],");
        s.Append("\"animations\":[{\"name\":\"Wave\",\"channels\":[");
        s.Append("{\"sampler\":0,\"target\":{\"node\":1,\"path\":\"rotation\"}},{\"sampler\":1,\"target\":{\"node\":2,\"path\":\"translation\"}}],");
        s.Append($"\"samplers\":[{{\"input\":{inA},\"output\":{outA},\"interpolation\":\"{interpolation}\"}},{{\"input\":{inB},\"output\":{outB},\"interpolation\":\"STEP\"}}]}}],");
        s.Append("\"accessors\":[").Append(string.Join(",", accessors)).Append("],");
        s.Append("\"bufferViews\":[").Append(string.Join(",", views)).Append("],");
        s.Append($"\"buffers\":[{{\"byteLength\":{bin.Count},\"uri\":\"{uri}\"}}]}}");
        return s.ToString();
    }
}
