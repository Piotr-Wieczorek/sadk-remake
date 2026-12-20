using Godot;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The Godot side of <see cref="GroundLevels"/>: a laid mesh's levels as its <c>CUSTOM0</c> to <c>CUSTOM3</c>, which
/// <c>shaders/terrain/lod.gdshaderinc</c> reads, and its culling box grown by how far they move it. Used by the streets (the
/// ground decals find the drawn level's height in their vertex shader, <see cref="Buildings.HouseDecalSet{TKey}"/>).
/// </summary>
public static class GroundLevelMeshes
{
    /// <summary>
    /// Puts levels already in the mesh's form (<see cref="GroundLevelArrays"/>) into a mesh's arrays, copied straight from their
    /// spans into Godot's packed arrays, and adds their formats to <paramref name="flags"/>. Returns how far down and up the
    /// shader can move a vertex.
    /// </summary>
    public static (float Below, float Above) Add(Godot.Collections.Array arrays, GroundLevelArrays levels, ref Mesh.ArrayFormat flags)
    {
        if (levels.Vertices == 0) return (0, 0);
        Put(arrays, Mesh.ArrayType.Custom0, levels.Custom0);
        Put(arrays, Mesh.ArrayType.Custom1, levels.Custom1);
        Put(arrays, Mesh.ArrayType.Custom2, levels.Custom2);
        Put(arrays, Mesh.ArrayType.Custom3, levels.Custom3);
        foreach (var shift in Shifts) flags |= (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)shift);
        return (levels.Below, levels.Above);
    }

    /// <summary>
    /// A packed array into a slot of a mesh's arrays: Godot copies it into the slot, and the <see cref="Variant"/> made for it
    /// is released at once. A packed array's <see cref="Variant"/> is a tracked object with a finalizer, left alone it outlives a
    /// young collection (its bookkeeping in Godot's binding), and every street lay makes several.
    /// </summary>
    internal static void Put(Godot.Collections.Array arrays, Mesh.ArrayType slot, Variant value)
    {
        arrays[(int)slot] = value;
        value.Dispose();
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
/// Filled on a worker, handed to the mesh on the main thread as they are. Reusable: <see cref="Reset"/> keeps the arrays and
/// grows them only for more vertices than they held, so a lay that reuses its data allocates nothing.
/// </summary>
public sealed class GroundLevelArrays
{
    float[] c0 = [], c1 = [], c2 = [], c3 = [];

    /// <summary>
    /// Levels for <paramref name="vertices"/> vertices, all zero (a vertex that stays where it was laid).
    /// </summary>
    public GroundLevelArrays(int vertices) => Reset(vertices);

    /// <summary>
    /// Makes the arrays hold <paramref name="vertices"/> vertices, all zero, and the reach zero, keeping the arrays when they
    /// are long enough.
    /// </summary>
    public void Reset(int vertices)
    {
        Vertices = vertices;
        int floats = 4 * vertices;
        if (c0.Length < floats)
        {
            int length = Math.Max(floats, 2 * c0.Length);
            c0 = new float[length];
            c1 = new float[length];
            c2 = new float[length];
            c3 = new float[length];
        }
        else
        {
            Array.Clear(c0, 0, floats);
            Array.Clear(c1, 0, floats);
            Array.Clear(c2, 0, floats);
            Array.Clear(c3, 0, floats);
        }
        Below = 0;
        Above = 0;
    }

    /// <summary>
    /// The vertices the arrays hold.
    /// </summary>
    public int Vertices { get; private set; }

    /// <summary>
    /// The levels' offsets (<see cref="GroundLevels.Vertex.Offsets"/>), four floats a vertex.
    /// </summary>
    public Span<float> Custom0 => c0.AsSpan(0, 4 * Vertices);

    /// <summary>
    /// The fifth offset and the block (<see cref="GroundLevels.Vertex.Extra"/>), four floats a vertex.
    /// </summary>
    public Span<float> Custom1 => c1.AsSpan(0, 4 * Vertices);

    /// <summary>
    /// The stitches of level 0 (<see cref="GroundLevels.Vertex.Stitch0"/>), four floats a vertex.
    /// </summary>
    public Span<float> Custom2 => c2.AsSpan(0, 4 * Vertices);

    /// <summary>
    /// The stitches of level 1 (<see cref="GroundLevels.Vertex.Stitch1"/>), four floats a vertex.
    /// </summary>
    public Span<float> Custom3 => c3.AsSpan(0, 4 * Vertices);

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
        v.Offsets.CopyTo(c0.AsSpan(4 * i, 4));
        v.Extra.CopyTo(c1.AsSpan(4 * i, 4));
        v.Stitch0.CopyTo(c2.AsSpan(4 * i, 4));
        v.Stitch1.CopyTo(c3.AsSpan(4 * i, 4));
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
