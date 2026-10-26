using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// The terrain under a street (streets-transport.md §3.4): <c>MapModifier::SetElevationAlongStreet</c> S 00673370, the
/// original's quarter steps between two neighbouring cells' centre vertices.
/// </summary>
public static class StreetTerrain
{
    /// <summary>
    /// The interpolation step: a quarter of the height difference per vertex step (float constant 0.25, S 007e5df8).
    /// </summary>
    public static float Quarter => 0.25f;

    /// <summary>
    /// The side vertices' mean (0.5, S 007d4a90).
    /// </summary>
    public static double Half => 0.5;

    /// <summary>
    /// <c>SetElevationAlongStreet(A, B, skipFirst, skipLast)</c> S 00673370 for two neighbouring cells. The centre vertices
    /// are four vertex steps apart in one direction <c>d</c>; for <c>d</c> not 2, 3 or 4 the call runs with A and B and the
    /// two skip flags swapped. Then, with the heights read once:
    /// <code><![CDATA[
    /// delta = float32((hB - hA) * 0.25);  prev = cur = float32(hA);  v = vertex(A);  k = 1
    /// if skipFirst: cur = prev = float32(hA + delta);  v = step(v, d);  k = 2
    /// for k in k..3:
    ///     cur = float32(cur + delta);  v = step(v, d)
    ///     if not (skipLast and k == 3): height[v] = trunc(cur)
    ///     s = trunc((prev + cur) * 0.5)                      # in x87 from the float32s
    ///     height[step(v, (d + 2) % 6)] = s;  height[step(v, (d - 2) % 6)] = s
    ///     prev = cur
    /// ]]></code>
    /// The two end vertices are never written; the grid bits are not refreshed. The changed vertices are reported to the map
    /// (<see cref="MapSystem.HeightsChanged"/>: deferred inside a batch, else announced at once). Not neighbours: nothing.
    /// </summary>
    public static void SetElevationAlongStreet(MapSystem map, MapPos a, MapPos b, bool skipFirst, bool skipLast)
    {
        int d = -1;
        for (int i = 0; i < 6; i++)
            if (HexGrid.Step(a, i) == b) d = i;
        if (d < 0) return;
        if (d is not (2 or 3 or 4))
        {
            (a, b) = (b, a);
            (skipFirst, skipLast) = (skipLast, skipFirst);
            d = (d + 3) % 6;
        }
        var va = a.SampleVertex;
        int hA = map.HeightAt(va), hB = map.HeightAt(b.SampleVertex);
        float delta = (float)((hB - hA) * (double)Quarter);
        float prev = hA, cur = hA;
        var v = va;
        int k = 1;
        var rect = GridRect.Empty;
        if (skipFirst)
        {
            cur = prev = hA + delta;
            v = HexGrid.Step(v, d);
            k = 2;
        }
        for (; k <= 3; k++)
        {
            cur += delta;
            v = HexGrid.Step(v, d);
            if (!(skipLast && k == 3)) Write(map, v, (int)cur, ref rect);
            int s = (int)(((double)prev + cur) * Half);
            Write(map, HexGrid.Step(v, (d + 2) % 6), s, ref rect);
            Write(map, HexGrid.Step(v, (d + 4) % 6), s, ref rect);
            prev = cur;
        }
        if (!rect.IsEmpty) map.HeightsChanged(rect);
    }

    static void Write(MapSystem map, FinePos v, int height, ref GridRect rect)
    {
        if (!map.InVertexGrid(v)) return;
        map.SetHeight(v, height);
        rect = rect.Include(v.X, v.Y);
    }
}
