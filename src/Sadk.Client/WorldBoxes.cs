using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// World boxes: a box on a transform with the arithmetic of Godot's <c>Transform3D * Aabb</c> (each axis of the result from
/// the origin, adding the smaller and the larger of the basis row's products with the box's two corners, axis by axis in
/// order), bit for bit the same, without its indexers (<c>Basis[i]</c>, <c>Vector3[j]</c>, a switch each): the character
/// layer makes one per moving figure and frame, the building layer one per building at a frame's height changes, the
/// objects and the items one per moved instance.
/// </summary>
public static class WorldBoxes
{
    /// <summary>
    /// <paramref name="box"/> on <paramref name="t"/>, as <c>t * box</c> gives it.
    /// </summary>
    public static Aabb Transformed(in Transform3D t, Aabb box)
    {
        var min = box.Position;
        var max = box.Position + box.Size;
        var o = t.Origin;
        Axis(t.Basis.Row0, min, max, o.X, out float x0, out float x1);
        Axis(t.Basis.Row1, min, max, o.Y, out float y0, out float y1);
        Axis(t.Basis.Row2, min, max, o.Z, out float z0, out float z1);
        var low = new Vector3(x0, y0, z0);
        return new Aabb(low, new Vector3(x1, y1, z1) - low);
    }

    static void Axis(Vector3 row, Vector3 min, Vector3 max, float origin, out float low, out float high)
    {
        low = high = origin;
        Add(row.X * min.X, row.X * max.X, ref low, ref high);
        Add(row.Y * min.Y, row.Y * max.Y, ref low, ref high);
        Add(row.Z * min.Z, row.Z * max.Z, ref low, ref high);
    }

    static void Add(float e, float f, ref float low, ref float high)
    {
        if (e < f)
        {
            low += e;
            high += f;
        }
        else
        {
            low += f;
            high += e;
        }
    }
}
