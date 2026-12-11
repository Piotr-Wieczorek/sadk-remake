using System.Globalization;
using Sadk.Engine;

namespace Core.MapEditor.Generate;

/// <summary>
/// The original's noise terrain generator as a generator of the Generate menu (docs/remake/map-editor.md §3, Generate;
/// <see cref="TerrainGenerator"/>, <c>ai::terrain::TerrainGenerator</c> S 006b0e60, unreachable in the original): the mode, the eight
/// noise parameters (<see cref="NoiseParameters"/>, sadk-resurrected docs/sim/map-editor-devtools.md §10 question 6), the scales,
/// the amplitude and the seed of the fault lines, each with the constructor's default. It works on the heights of the map's
/// detailed grid inside Where; Perlin sets them, the fault lines, FBM and multifractal change the heights there.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class NoiseGenerator : MapGenerator
{
    /// <summary>
    /// The generator's id (its presets: <c>generator.core.mapeditor.noise</c>).
    /// </summary>
    public const string Id = "core.mapeditor.noise";

    static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

    static GeneratorParameter Number(string id, float value) =>
        new(id, $"!core.mapeditor.generate.noise.{id}", GeneratorParameterKind.Number, F(value))
        {
            Min = -1e9, Max = 1e9, Step = 0.001, Tooltip = $"!core.mapeditor.generate.noise.{id}.tip",
        };

    static GeneratorParameter Integer(string id, int value, double min, double max) =>
        new(id, $"!core.mapeditor.generate.noise.{id}", GeneratorParameterKind.Integer, value.ToString(CultureInfo.InvariantCulture))
        {
            Min = min, Max = max, Tooltip = $"!core.mapeditor.generate.noise.{id}.tip",
        };

    /// <summary>
    /// The parameters, defaults from <c>TerrainGenerator::ctor</c> S 006b0e60. The amplitude is kept within ±2²⁴, where the
    /// original's <c>FILD</c>/<c>FIMUL</c> of the integer and the remake's float conversion agree exactly.
    /// </summary>
    public override IReadOnlyList<GeneratorParameter> Parameters { get; } =
    [
        new("mode", "!core.mapeditor.generate.noise.mode", GeneratorParameterKind.Choice, "0")
        {
            Choices = ["!core.mapeditor.generate.noise.mode.perlin", "!core.mapeditor.generate.noise.mode.faults",
                "!core.mapeditor.generate.noise.mode.fbm", "!core.mapeditor.generate.noise.mode.multifractal"],
            Tooltip = "!core.mapeditor.generate.noise.mode.tip",
        },
        Integer("seedx", 0, int.MinValue, int.MaxValue),
        Integer("seedy", 0, int.MinValue, int.MaxValue),
        Integer("octaves", 8, 0, int.MaxValue),
        Number("persistence", 1f),
        Number("frequency", 1f),
        Number("amplitude", 1f),
        Number("gain", 1f),
        Number("bias", 1f),
        Number("scalex", 1f),
        Number("scaley", 1f),
        Integer("height", 1000, -(1 << 24), 1 << 24),
        new("seed", "!core.mapeditor.generate.noise.seed", GeneratorParameterKind.Seed,
            TerrainSettings.DefaultSeed.ToString(CultureInfo.InvariantCulture)) { Tooltip = "!core.mapeditor.generate.noise.seed.tip" },
    ];

    /// <summary>
    /// The terrain generator's settings from the generator's values.
    /// </summary>
    public static TerrainSettings Settings(GeneratorValues v) => new(
        (TerrainMode)v.Integer("mode"),
        new NoiseParameters(v.Integer("seedx"), v.Integer("seedy"), v.Integer("octaves"), v.Number("persistence"), v.Number("frequency"),
            v.Number("amplitude"), v.Number("gain"), v.Number("bias")),
        v.Number("scalex"), v.Number("scaley"), v.Integer("height"), v.Seed("seed"));

    public override string? Generate(GeneratorRun run)
    {
        // heights only: their water and shore bits once at the end (MapEditing.DeferWater)
        using (run.Edit.DeferWater())
            TerrainGenerator.Run(run.Heights, Settings(run.Values), run.Frame);
        return null;
    }

    /// <summary>
    /// The generator's buffer mode (<c>RunToBuffer</c> S 006b25a0) at the preview's size, its values spread from black (the least)
    /// to white (the greatest).
    /// </summary>
    public override RasterImage? Preview(GeneratorValues values, int side, Func<string, RasterImage> images)
    {
        var b = TerrainGenerator.RunToBuffer(Settings(values), side, side);
        float range = b.Max - b.Min;
        var rgba = new byte[side * side * 4];
        for (int i = 0; i < b.Values.Length; i++)
        {
            byte g = range > 0 && float.IsFinite(range) ? (byte)Math.Clamp((b.Values[i] - b.Min) / range * 255f, 0f, 255f) : (byte)128;
            rgba[4 * i] = rgba[4 * i + 1] = rgba[4 * i + 2] = g;
            rgba[4 * i + 3] = 255;
        }
        return RasterImage.FromRgba8(side, side, rgba);
    }
}
