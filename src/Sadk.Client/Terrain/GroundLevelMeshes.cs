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
    /// <see cref="GroundLevels.Vertex.CopyTo"/>'s order) into a mesh's arrays as four RGBA float custom arrays and adds their
    /// formats to <paramref name="flags"/>. Returns how far down and up the shader can move a vertex (0, 0 when the levels do not
    /// match the vertices: nothing is added).
    /// </summary>
    public static (float Below, float Above) Add(Godot.Collections.Array arrays, IReadOnlyList<float> levels, int vertices,
        ref Mesh.ArrayFormat flags)
    {
        const int floats = GroundLevels.Vertex.Floats;
        if (vertices == 0 || levels.Count != floats * vertices) return (0, 0);
        float below = 0, above = 0;
        var custom = new float[4][];
        for (int c = 0; c < 4; c++) custom[c] = new float[4 * vertices];
        for (int i = 0; i < vertices; i++)
        {
            for (int c = 0; c < 4; c++)
                for (int k = 0; k < 4; k++)
                    custom[c][4 * i + k] = levels[floats * i + 4 * c + k];
            // how far the vertex can move: the levels' offsets (0 to 3, then 4), the stitches of levels 0 and 1 added
            float stitch0 = 0, stitch1 = 0;
            for (int k = 0; k < 4; k++)
            {
                stitch0 += MathF.Abs(levels[floats * i + 8 + k]);
                stitch1 += MathF.Abs(levels[floats * i + 12 + k]);
            }
            for (int k = 0; k < 5; k++)
            {
                float o = levels[floats * i + k], s = k == 0 ? stitch0 : k == 1 ? stitch1 : 0;
                below = MathF.Min(below, o - s);
                above = MathF.Max(above, o + s);
            }
        }
        var types = new[] { Mesh.ArrayType.Custom0, Mesh.ArrayType.Custom1, Mesh.ArrayType.Custom2, Mesh.ArrayType.Custom3 };
        var shifts = new[] { Mesh.ArrayFormat.FormatCustom0Shift, Mesh.ArrayFormat.FormatCustom1Shift, Mesh.ArrayFormat.FormatCustom2Shift,
            Mesh.ArrayFormat.FormatCustom3Shift };
        for (int c = 0; c < 4; c++)
        {
            arrays[(int)types[c]] = custom[c];
            flags |= (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)shifts[c]);
        }
        return (below, above);
    }

    /// <summary>
    /// A mesh's culling box grown by how far its vertices move (<see cref="Add"/>), so the shader moves them only within it.
    /// </summary>
    public static void Grow(ArrayMesh mesh, float below, float above)
    {
        if (below >= 0 && above <= 0) return;
        var box = mesh.GetAabb();
        mesh.CustomAabb = new Aabb(box.Position + new Vector3(0, below, 0), box.Size + new Vector3(0, above - below, 0));
    }
}
