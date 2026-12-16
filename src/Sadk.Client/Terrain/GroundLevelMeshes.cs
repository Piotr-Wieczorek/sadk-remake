using Godot;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The Godot side of <see cref="GroundLevels"/>: a laid mesh's levels as its <c>CUSTOM0</c> to <c>CUSTOM3</c>, which
/// <c>shaders/terrain/lod.gdshaderinc</c> reads, and its culling box grown by how far they move it. Shared by the streets and
/// the ground decals.
/// </summary>
public static class GroundLevelMeshes
{
    /// <summary>
    /// Puts the levels of <paramref name="vertices"/> vertices (<see cref="GroundLevels.Vertex.Floats"/> each, in
    /// <see cref="GroundLevels.Vertex.CopyTo(List{float})"/>'s order) into a mesh's arrays as four RGBA float custom arrays and adds
    /// their formats to <paramref name="flags"/>. Returns how far down and up the shader can move a vertex (0, 0 when the levels
    /// do not match the vertices: nothing is added).
    /// </summary>
    public static (float Below, float Above) Add(Godot.Collections.Array arrays, IReadOnlyList<float> levels, int vertices,
        ref Mesh.ArrayFormat flags)
    {
        const int floats = GroundLevels.Vertex.Floats;
        if (vertices == 0 || levels.Count != floats * vertices) return (0, 0);
        var custom = new GroundLevelArrays(vertices);
        for (int i = 0; i < vertices; i++)
        {
            int at = floats * i;
            custom.Set(i, new GroundLevels.Vertex(
                new System.Numerics.Vector4(levels[at], levels[at + 1], levels[at + 2], levels[at + 3]),
                new System.Numerics.Vector4(levels[at + 4], levels[at + 5], levels[at + 6], levels[at + 7]),
                new System.Numerics.Vector4(levels[at + 8], levels[at + 9], levels[at + 10], levels[at + 11]),
                new System.Numerics.Vector4(levels[at + 12], levels[at + 13], levels[at + 14], levels[at + 15])));
        }
        return Add(arrays, custom, ref flags);
    }

    /// <summary>
    /// Puts levels already in the mesh's form (<see cref="GroundLevelArrays"/>) into a mesh's arrays, without a copy, and adds
    /// their formats to <paramref name="flags"/>. Returns how far down and up the shader can move a vertex.
    /// </summary>
    public static (float Below, float Above) Add(Godot.Collections.Array arrays, GroundLevelArrays levels, ref Mesh.ArrayFormat flags)
    {
        if (levels.Vertices == 0) return (0, 0);
        arrays[(int)Mesh.ArrayType.Custom0] = levels.Custom0;
        arrays[(int)Mesh.ArrayType.Custom1] = levels.Custom1;
        arrays[(int)Mesh.ArrayType.Custom2] = levels.Custom2;
        arrays[(int)Mesh.ArrayType.Custom3] = levels.Custom3;
        foreach (var shift in Shifts) flags |= (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)shift);
        return (levels.Below, levels.Above);
    }

    static readonly Mesh.ArrayFormat[] Shifts =
    {
        Mesh.ArrayFormat.FormatCustom0Shift, Mesh.ArrayFormat.FormatCustom1Shift, Mesh.ArrayFormat.FormatCustom2Shift,
        Mesh.ArrayFormat.FormatCustom3Shift,
    };

    /// <summary>
    /// A mesh's culling box grown by how far its vertices move (<see cref="Add(Godot.Collections.Array, GroundLevelArrays, ref Mesh.ArrayFormat)"/>),
    /// so the shader moves them only within it.
    /// </summary>
    public static void Grow(ArrayMesh mesh, float below, float above)
    {
        if (below >= 0 && above <= 0) return;
        var box = mesh.GetAabb();
        mesh.CustomAabb = new Aabb(box.Position + new Vector3(0, below, 0), box.Size + new Vector3(0, above - below, 0));
    }
}

/// <summary>
/// A laid mesh's levels in the form the mesh takes them (<see cref="GroundLevelMeshes"/>): <c>CUSTOM0</c> to <c>CUSTOM3</c>, four
/// floats a vertex each (<see cref="GroundLevels.Vertex"/>'s four vectors), and how far the shader can move a vertex down and up.
/// Filled on a worker, handed to the mesh on the main thread as they are.
/// </summary>
public sealed class GroundLevelArrays
{
    /// <summary>
    /// Levels for <paramref name="vertices"/> vertices, all zero (a vertex that stays where it was laid).
    /// </summary>
    public GroundLevelArrays(int vertices)
    {
        Vertices = vertices;
        Custom0 = new float[4 * vertices];
        Custom1 = new float[4 * vertices];
        Custom2 = new float[4 * vertices];
        Custom3 = new float[4 * vertices];
    }

    /// <summary>
    /// The vertices the arrays hold.
    /// </summary>
    public int Vertices { get; }

    /// <summary>
    /// The levels' offsets (<see cref="GroundLevels.Vertex.Offsets"/>), four floats a vertex.
    /// </summary>
    public float[] Custom0 { get; }

    /// <summary>
    /// The fifth offset and the block (<see cref="GroundLevels.Vertex.Extra"/>), four floats a vertex.
    /// </summary>
    public float[] Custom1 { get; }

    /// <summary>
    /// The stitches of level 0 (<see cref="GroundLevels.Vertex.Stitch0"/>), four floats a vertex.
    /// </summary>
    public float[] Custom2 { get; }

    /// <summary>
    /// The stitches of level 1 (<see cref="GroundLevels.Vertex.Stitch1"/>), four floats a vertex.
    /// </summary>
    public float[] Custom3 { get; }

    /// <summary>
    /// How far down the shader can move a vertex (0 or less).
    /// </summary>
    public float Below { get; private set; }

    /// <summary>
    /// How far up the shader can move a vertex (0 or more).
    /// </summary>
    public float Above { get; private set; }

    /// <summary>
    /// Vertex <paramref name="i"/>'s levels; the reach grows by how far it can move: its offsets (levels 0 to 3, then 4), the
    /// stitches of levels 0 and 1 added. Each index is set by one thread.
    /// </summary>
    public void Set(int i, in GroundLevels.Vertex v)
    {
        v.Offsets.CopyTo(Custom0.AsSpan(4 * i, 4));
        v.Extra.CopyTo(Custom1.AsSpan(4 * i, 4));
        v.Stitch0.CopyTo(Custom2.AsSpan(4 * i, 4));
        v.Stitch1.CopyTo(Custom3.AsSpan(4 * i, 4));
        float stitch0 = 0, stitch1 = 0;
        stitch0 += MathF.Abs(v.Stitch0.X); stitch0 += MathF.Abs(v.Stitch0.Y); stitch0 += MathF.Abs(v.Stitch0.Z); stitch0 += MathF.Abs(v.Stitch0.W);
        stitch1 += MathF.Abs(v.Stitch1.X); stitch1 += MathF.Abs(v.Stitch1.Y); stitch1 += MathF.Abs(v.Stitch1.Z); stitch1 += MathF.Abs(v.Stitch1.W);
        Reach(v.Offsets.X, stitch0);
        Reach(v.Offsets.Y, stitch1);
        Reach(v.Offsets.Z, 0);
        Reach(v.Offsets.W, 0);
        Reach(v.Extra.X, 0);
    }

    void Reach(float offset, float stitch)
    {
        Below = MathF.Min(Below, offset - stitch);
        Above = MathF.Max(Above, offset + stitch);
    }
}
