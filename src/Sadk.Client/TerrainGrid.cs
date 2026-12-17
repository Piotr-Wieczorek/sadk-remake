using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// The original's terrain grid queries (<c>ai::map::TerrainGrid</c>, the global <c>g_TerrainGrid</c> S 00881440;
/// sadk-resurrected docs/sim/rendering.md §2.1), computed as the original computes them: in its axes (x, y, z = Godot's x,
/// y, −z) and in single precision, every x87 operation rounded to a float (the program runs the FPU at 24-bit precision,
/// <c>Fpu_SetDefaultControlWord</c> S 0057b9b0, app-shell.md §3.3), which C# <c>float</c> arithmetic reproduces. The
/// heights are the map's current ones (<see cref="MapGeometry.Map"/>). Presentation only; safe on a worker thread while the
/// heights do not change.
/// </summary>
public static class TerrainGrid
{
    /// <summary>
    /// <c>TerrainGrid::VertexToWorldPos</c> S 00687500 [known]: a vertex's position in the original's axes,
    /// <c>x = vx · stepX + originX</c> (an odd row adds <c>stepX · 0.5</c> after that), <c>y = height · heightScale</c>,
    /// <c>z = vy · stepZ + originZ</c>.
    /// </summary>
    public static Vector3 VertexPosition(MapGeometry g, int vx, int vy)
    {
        float x = vx * g.StepX + g.OriginX;
        float y = g.Map.HeightAt(vx, vy) * g.HeightScale;
        float z = vy * g.StepZ + g.OriginZ;
        if ((vy & 1) != 0) x = g.StepX * 0.5f + x;
        return new Vector3(x, y, z);
    }

    /// <summary>
    /// <c>Math_Vec3_Normalize</c> S 004d8bb0 [known]: times <c>1 / √((x² + y²) + z²)</c>, each step a float (no zero test).
    /// </summary>
    public static Vector3 Normalize(float x, float y, float z)
    {
        float inv = 1f / MathF.Sqrt((y * y + x * x) + z * z);
        return new Vector3(x * inv, inv * y, inv * z);
    }
}
