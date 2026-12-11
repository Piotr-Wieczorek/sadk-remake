using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Sadk.Engine;
using Sadk.Formats.Container;

namespace Core.MapEditor.Generate;

/// <summary>
/// The terrain generator's four modes (<c>TerrainGenerator::Run</c> S 006b24f0, the switch on <c>+0x14</c>).
/// </summary>
[ModApi(Since = "0.3")]
public enum TerrainMode
{
    /// <summary>Mode 0, <c>ApplyPerlin</c> S 006b1910: the heights set to the Perlin noise times the amplitude.</summary>
    Perlin = 0,

    /// <summary>Mode 1, <c>ApplyFaultLines</c> S 006b1dd0: random faults raise one side and lower the other.</summary>
    FaultLines = 1,

    /// <summary>Mode 2, <c>ApplyFBM</c> S 006b1a90: the FBM noise times the amplitude added to the heights.</summary>
    Fbm = 2,

    /// <summary>Mode 3, <c>ApplyMultiFractal</c> S 006b1c30: the multifractal noise times the amplitude added to the heights.</summary>
    MultiFractal = 3,
}

/// <summary>
/// What the terrain generator is run with (<c>CMapRenderer::RunTerrainGenerator(mode, scaleX, scaleY, params8, amplitude)</c>
/// S 00688540, which stores them at <c>+0x14</c>, <c>+0x38</c>, <c>+0x3c</c>, <c>+0x18</c> and <c>+0x40</c>), and the seed of the
/// generator's own random numbers (the fault lines'). The defaults are the constructor's (<c>TerrainGenerator::ctor</c>
/// S 006b0e60): Perlin, the noise defaults, both scales 1.0, the amplitude 1000 (an integer, read with <c>FILD</c>/<c>FIMUL</c>),
/// the seed 0x5432ACE0.
/// </summary>
/// <param name="Mode">the mode</param>
/// <param name="Noise">the eight noise parameters</param>
/// <param name="ScaleX">the noise's extent across the map in x (<c>+0x38</c>): vertex x samples at <c>x · ScaleX / w</c></param>
/// <param name="ScaleY">the same in y (<c>+0x3c</c>)</param>
/// <param name="Amplitude">the height factor of the noise, the fault lines' largest step (<c>+0x40</c>)</param>
/// <param name="Seed">the seed of the generator's Park-Miller generator (<c>+0x0c</c>, <c>RandomGenerator::SetSeed</c> S 006ec2a0)</param>
[ModApi(Since = "0.3")]
public sealed record TerrainSettings(TerrainMode Mode, NoiseParameters Noise, float ScaleX, float ScaleY, int Amplitude, uint Seed)
{
    /// <summary>
    /// The constructor's seed of the generator's random numbers (S 006b0e60).
    /// </summary>
    public const uint DefaultSeed = 0x5432ACE0;

    /// <summary>
    /// The constructor's defaults (S 006b0e60).
    /// </summary>
    public static TerrainSettings Defaults => new(TerrainMode.Perlin, NoiseParameters.Defaults, 1f, 1f, 1000, DefaultSeed);
}

/// <summary>
/// The detailed grid's heights as the terrain generator reads and writes them: its height source (<c>NLogic::GameAccess</c>,
/// slots 0, 1 and 3: the vertex grid's width, height and a vertex's height) and its height sink (<c>NLogic::Edit</c>, slot 2:
/// <c>SetVertexElevation</c>).
/// </summary>
[ModApi(Since = "0.3")]
public interface IHeightField
{
    /// <summary>The vertex grid's width (<c>4W + 1</c> on a map).</summary>
    int Width { get; }

    /// <summary>The vertex grid's height.</summary>
    int Height { get; }

    /// <summary>The height of a vertex.</summary>
    int Get(int x, int y);

    /// <summary>Sets the height of a vertex (a field may refuse it: outside the dialog's Where).</summary>
    void Set(int x, int y, int height);
}

/// <summary>
/// A height field over an array (row by row), for previews and tests.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ArrayHeightField(int width, int height, int[] heights) : IHeightField
{
    public int Width => width;
    public int Height => height;
    public int[] Heights => heights;
    public int Get(int x, int y) => heights[y * width + x];
    public void Set(int x, int y, int value) => heights[y * width + x] = value;
}

/// <summary>
/// Where the original's terrain grid puts a vertex (<c>TerrainGrid::VertexToWorldPos</c> S 00687500 on <c>g_TerrainGrid</c>
/// S 00881440; the same formula as <see cref="TerrainGrid.VertexPosition"/>), in the original's axes: <c>x = vx · stepX + originX</c>
/// (an odd row adds <c>stepX · 0.5</c> after that), <c>y = height · heightScale</c>, <c>z = vy · stepZ + originZ</c>. The steps are
/// <c>graphics.xml &lt;Map scaling&gt;</c>'s, the origin centres the map (<see cref="MapGeometry"/>).
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct VertexFrame(float StepX, float HeightScale, float StepZ, float OriginX, float OriginZ)
{
    /// <summary>
    /// The frame of a vertex grid of <paramref name="vertexWidth"/> × <paramref name="vertexHeight"/> under the map scaling, its
    /// origin as <see cref="MapGeometry"/> computes it.
    /// </summary>
    public static VertexFrame For((float X, float Height, float Z) scaling, int vertexWidth, int vertexHeight) =>
        new(scaling.X, scaling.Height, scaling.Z, -(vertexWidth - 1) * scaling.X / 2, -(vertexHeight - 1) * scaling.Z / 2);

    /// <summary>
    /// The frame of a shown map (its geometry).
    /// </summary>
    public static VertexFrame Of(MapGeometry g) => new(g.StepX, g.HeightScale, g.StepZ, g.OriginX, g.OriginZ);

    /// <summary>
    /// The vertex's position in the original's axes (S 00687500).
    /// </summary>
    public Godot.Vector3 Position(int vx, int vy, int height)
    {
        float x = vx * StepX + OriginX;
        float y = height * HeightScale;
        float z = vy * StepZ + OriginZ;
        if ((vy & 1) != 0) x = StepX * 0.5f + x;
        return new Godot.Vector3(x, y, z);
    }
}

/// <summary>
/// What the generator's buffer mode gives (<c>TerrainGenerator::RunToBuffer</c> S 006b25a0): the values row by row, their least and
/// greatest.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record TerrainBuffer(int Width, int Height, float[] Values, float Min, float Max);

/// <summary>
/// The original's noise terrain generator, <c>ai::terrain::TerrainGenerator</c> (sadk-resurrected docs/sim/map-editor-devtools.md
/// §2.6, §3.11), ported whole from the disassembly [known]. In the original it is built by the map renderer
/// (<c>CMapRenderer::ctor</c> S 006890f0, object at <c>+0x58</c>) and started only by two virtuals of the map renderer that nothing
/// calls (<c>RunTerrainGenerator</c> S 00688540, <c>RunTerrainGeneratorToBuffer</c> S 00688590): unreachable code, which the remake's
/// editor offers as a generator (<see cref="NoiseGenerator"/>). Every x87 operation is a float operation, in the original's order
/// (<see cref="OriginalNoise"/>), and a height is the float result plus 0.5 truncated (<c>FADD double 0.5</c> S 007d4a90,
/// <c>_ftol2</c>).
/// <para>
/// <b>Map mode</b> (<see cref="Run"/>, <c>Run</c> S 006b24f0): the sink's batch opened, <c>w</c> = the vertex grid's width − 1,
/// <c>h</c> = its height − 1, the mode run, the batch closed:
/// <list type="bullet">
/// <item>Perlin (S 006b1910): the height of vertex (x, y) = <c>trunc(amplitude · Perlin(x · (scaleX / w), y · (scaleY / h)) +
/// 0.5)</c>.</item>
/// <item>FBM (S 006b1a90), multifractal (S 006b1c30): the height = <c>trunc((height + amplitude · noise) + 0.5)</c>, the noise at the
/// point as Perlin's.</item>
/// <item>Fault lines (S 006b1dd0): the border of the <c>w × h</c> grid collected (the top row left to right from (0, 0) to
/// (w − 2, 0), the right column down to (w − 1, h − 2), the bottom row back to (1, h − 1), the left column up to (0, 1));
/// <c>Octaves</c> times: two border points drawn (<c>RandomGenerator::NextInRange(0, n − 1)</c> S 006ec3a0, twice, again while
/// they are the same point), the plane through their positions and a point one unit above their middle (<c>Plane::FromPoints</c>
/// S 006eb9c0 with <c>g_DefaultMeshNormal</c> (0, 1, 0) S 00882864), <c>d = NextUnitFloat · amplitude</c> (S 006ec410); every
/// vertex in front of the plane (<c>Plane::DotCoord</c> S 006eb4d0 ≥ 0, or unordered) gets <c>trunc((height − d) + 0.5)</c>, every
/// vertex behind it <c>trunc((height + d) + 0.5)</c>. The positions are the terrain grid's (<see cref="VertexFrame"/>) with the
/// heights as they stand, the generator's own writes included.</item>
/// </list>
/// [original-bug] S 006b24f0: <c>Run</c> passes the grid's width and height minus one and every mode loops <c>x &lt; w</c>,
/// <c>y &lt; h</c>, so the last column and row of vertices are never written (a step along two edges of the map). The remake writes
/// them too, with the same formula at <c>x = w</c>, <c>y = h</c>; every other vertex gets the original's value.
/// </para>
/// <para>
/// <b>Buffer mode</b> (<see cref="RunToBuffer"/>, <c>RunToBuffer</c> S 006b25a0): the same modes into a zeroed float buffer of the
/// given size, the least and greatest value kept: Perlin, FBM and multifractal store the noise itself (not times the amplitude,
/// nothing added), the fault lines add <c>±d</c> and place a vertex at <c>(x, 0, y)</c> instead of the terrain grid's position;
/// the loops are the original's (<c>x &lt; width</c>). The original never calls it; the remake draws the Settings dialog's preview
/// with it.
/// </para>
/// <para>
/// The generator's random numbers are its own Park-Miller generator (<see cref="ParkMiller"/>), seeded once when the map renderer
/// is built (S 006b0e60), so a second run in the original continues the sequence; the remake seeds it anew for every run with
/// <see cref="TerrainSettings.Seed"/>, so the same settings give the same map. [deviation: crash] S 006b1dd0: the original draws
/// pairs of border points until two differ and would never end on a grid of one border point; the remake draws no fault there, and
/// a negative count (the original's unsigned loop, four billion faults) draws none.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public static class TerrainGenerator
{
    /// <summary>
    /// Runs the generator over a height field (map mode, <c>Run</c> S 006b24f0). <paramref name="frame"/> places the vertices for
    /// the fault lines.
    /// </summary>
    public static void Run(IHeightField field, TerrainSettings s, VertexFrame frame)
    {
        int w = field.Width - 1, h = field.Height - 1;
        switch (s.Mode)
        {
            case TerrainMode.Perlin:
            case TerrainMode.Fbm:
            case TerrainMode.MultiFractal:
                Noise(field, s, w, h);
                break;
            case TerrainMode.FaultLines:
                FaultLines(field, s, w, h, frame);
                break;
        }
    }

    // ApplyPerlin S 006b1910, ApplyFBM S 006b1a90, ApplyMultiFractal S 006b1c30, map mode: the noise of every vertex computed first
    // (each vertex's own, so in parallel), then the heights written row by row
    static void Noise(IHeightField field, TerrainSettings s, int w, int h)
    {
        if (w <= 0 || h <= 0) return;
        // FLD float scale; FIDIV w: one rounding
        float sx = s.ScaleX / w, sy = s.ScaleY / h;
        int width = w + 1, height = h + 1;
        var values = new float[width * height];
        var p = s.Noise;
        var mode = s.Mode;
        Parallel.For(0, height, y =>
        {
            float fy = y * sy;
            for (int x = 0; x < width; x++) values[y * width + x] = NoiseAt(mode, p, x * sx, fy);
        });
        float amplitude = s.Amplitude;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float t = amplitude * values[y * width + x];
                if (mode != TerrainMode.Perlin) t = field.Get(x, y) + t;
                field.Set(x, y, (int)(t + 0.5f));
            }
    }

    static float NoiseAt(TerrainMode mode, in NoiseParameters p, float x, float y) => mode switch
    {
        TerrainMode.Perlin => OriginalNoise.Perlin(p, x, y),
        TerrainMode.Fbm => OriginalNoise.Fbm(p, x, y),
        TerrainMode.MultiFractal => OriginalNoise.MultiFractal(p, x, y),
        _ => 0f,
    };

    // ApplyFaultLines S 006b1dd0: the border of the w × h grid, as the original collects it
    static List<(int X, int Y)> Border(int w, int h)
    {
        var border = new List<(int, int)>();
        int x = 0, y = 0;
        for (; x < w - 1; x++) border.Add((x, y));
        for (; y < h - 1; y++) border.Add((x, y));
        for (; x > 0; x--) border.Add((x, y));
        for (; y > 0; y--) border.Add((x, y));
        return border;
    }

    // one fault: two different border points drawn, the plane, the step; null when the border has no two different points
    static (DecalPlane Plane, float Step)? Fault(List<(int X, int Y)> border, ParkMiller rng, int amplitude, Func<(int X, int Y), Godot.Vector3> at)
    {
        if (border.Count < 2) return null;
        uint n = (uint)border.Count;
        (int X, int Y) a, b;
        do
        {
            a = border[(int)(rng.Next() % n)];
            b = border[(int)(rng.Next() % n)];
        }
        while (a == b);
        var pa = at(a);
        var pb = at(b);
        // (B + A) * 0.5 per component (FADD, then FMUL double 0.5), plus the up vector (0, 1, 0)
        float mx = pb.X + pa.X, my = pb.Y + pa.Y, mz = pb.Z + pa.Z;
        var third = new Godot.Vector3(mx * 0.5f + 0f, my * 0.5f + 1f, mz * 0.5f + 0f);
        var plane = DecalPlane.FromPoints(pa, pb, third);
        // Math_Random_NextUnitFloat S 006ec410: (state % 1000001) / 1e6 (the double constant S 007e2e40), then FIMUL amplitude
        float step = rng.Next() % 1000001u / 1000000f * amplitude;
        return (plane, step);
    }

    // the step on the vertex's side: FCOMP with 0.0 (S 007d3e60), FCHS unless the distance is below it
    static float Side(DecalPlane plane, Godot.Vector3 p, float step) => plane.Distance(p) < 0f ? step : -step;

    static void FaultLines(IHeightField field, TerrainSettings s, int w, int h, VertexFrame frame)
    {
        var border = Border(w, h);
        var rng = new ParkMiller(s.Seed);
        for (int i = 0; i < s.Noise.Octaves; i++)
        {
            if (Fault(border, rng, s.Amplitude, v => frame.Position(v.X, v.Y, field.Get(v.X, v.Y))) is not { } fault) return;
            for (int y = 0; y <= h; y++)
                for (int x = 0; x <= w; x++)
                {
                    int height = field.Get(x, y);
                    float d = Side(fault.Plane, frame.Position(x, y, height), fault.Step);
                    float t = height + d;
                    field.Set(x, y, (int)(t + 0.5f));
                }
        }
    }

    /// <summary>
    /// Runs the generator into a buffer of <paramref name="width"/> × <paramref name="height"/> (buffer mode, <c>RunToBuffer</c>
    /// S 006b25a0, with the original's loops): the noise values or the summed fault steps, and their least and greatest (both
    /// <c>±FLT_MAX</c> at first, as the original's).
    /// </summary>
    public static TerrainBuffer RunToBuffer(TerrainSettings s, int width, int height)
    {
        var values = new float[Math.Max(0, width) * Math.Max(0, height)];
        float min = float.MaxValue, max = -float.MaxValue;
        if (width <= 0 || height <= 0) return new TerrainBuffer(width, height, values, min, max);
        if (s.Mode == TerrainMode.FaultLines)
        {
            var border = Border(width, height);
            var rng = new ParkMiller(s.Seed);
            for (int i = 0; i < s.Noise.Octaves; i++)
            {
                if (Fault(border, rng, s.Amplitude, v => new Godot.Vector3(v.X, 0f, v.Y)) is not { } fault) break;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int at = y * width + x;
                        values[at] += Side(fault.Plane, new Godot.Vector3(x, 0f, y), fault.Step);
                        min = values[at] <= min ? values[at] : min;
                        max = max <= values[at] ? values[at] : max;
                    }
            }
            return new TerrainBuffer(width, height, values, min, max);
        }
        float sx = s.ScaleX / width, sy = s.ScaleY / height;
        var p = s.Noise;
        var mode = s.Mode;
        for (int y = 0; y < height; y++)
        {
            float fy = y * sy;
            for (int x = 0; x < width; x++)
            {
                float v = NoiseAt(mode, p, x * sx, fy);
                values[y * width + x] = v;
                min = min < v ? min : v;
                max = v < max ? max : v;
            }
        }
        return new TerrainBuffer(width, height, values, min, max);
    }
}
