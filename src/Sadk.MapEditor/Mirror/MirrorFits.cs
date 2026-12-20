using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// The presets of "Make the map fair" (docs/remake/map-editor.md §3.4, the table under "What to do"): the lattice's geometry, the
/// five symmetries that fit between the cells (<see cref="MirrorFits.Of(MirrorPreset, int, int)"/>) and the tilted lattice mirrors.
/// Every exact symmetry of the grid is offered by <see cref="MirrorSymmetry"/>, and a mod names one as a shortcut
/// (<see cref="MirrorShortcuts.Registry"/>).
/// [decision: closed — the hex lattice's fits]
/// </summary>
[ModApi(Since = "0.3")]
public enum MirrorPreset
{
    /// <summary>Two players: one half mirrored onto the other across a line between the left and the right half.</summary>
    LeftRight,

    /// <summary>Two players: one half mirrored onto the other across a line between the top and the bottom half.</summary>
    TopBottom,

    /// <summary>Two players: one half turned by 180° about the map's centre onto the other.</summary>
    HalfTurn,

    /// <summary>Four players: one quarter mirrored to the side, up or down, and both ways into the opposite corner.</summary>
    QuartersMirrored,

    /// <summary>Four players: one quarter turned by 90°, 180° and 270° about the map's centre.</summary>
    QuartersTurned,

    /// <summary>
    /// Two players: one half mirrored onto the other across a line 30° from upright, its top to the left and its bottom to the
    /// right in the map view (the maintainer's tester, 2026-12-11): the line runs along direction 1 ↔ 4 of the hex grid, the way
    /// from a building's anchor to its flag, so a building spot lands on a building spot with its flag where the mirrored flag
    /// lies and both sides are the same to build on. The lattice's own mirror: every cell lands on a cell, with no fit to choose;
    /// the map's corners beyond the line's reach have no partner.
    /// </summary>
    Tilted30,

    /// <summary>
    /// Two players: one half mirrored onto the other across a line 60° from upright (30° from level), its left end up and its
    /// right end down (the maintainer's tester, 2026-12-11, as a separate preset): a lattice mirror as <see cref="Tilted30"/>,
    /// every cell onto a cell, but it does not keep a building's way to its flag, so a large building's spot may differ on the
    /// two sides where the ground is uneven.
    /// </summary>
    Tilted60,

    /// <summary>
    /// Four players: the line of <see cref="Tilted60"/> and the line across it (30° from upright, its top to the right) split the
    /// map into four parts, one mirrored across either line and across both into the opposite part (the maintainer's tester,
    /// 2026-12-11). Both lines are lattice mirrors: every cell lands on a cell.
    /// </summary>
    TiltedQuarters,
}

/// <summary>
/// How a preset lies on the lattice (<see cref="MirrorFit"/>). [decision: closed — the ways a symmetry meets the lattice]
/// </summary>
[ModApi(Since = "0.3")]
public enum FitKind
{
    /// <summary>Every cell has a partner.</summary>
    Exact,

    /// <summary>Every cell lands on a cell, but one border cell of every other row, or one border row, has no partner.</summary>
    BorderLeftOut,

    /// <summary>Every cell lands on a cell, but the copy lies half a cell beside the true mirror image.</summary>
    HalfCellOff,

    /// <summary>The copies' cells are resampled to the nearest cell (a quarter turn does not fit the lattice).</summary>
    Resampled,
}

/// <summary>
/// One way a preset is laid on the map's lattice (docs/remake/map-editor.md §3.4, "The grid"): the lines in half columns
/// (<see cref="LatticeMap"/>), <see cref="C"/> twice the vertical line's place, <see cref="D"/> twice the horizontal line's, and
/// <see cref="T"/> the sideways shift of a copy mirrored across the horizontal line; with its kind and the text that says what it
/// does (a text key with no arguments).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MirrorFit(int C, int D, int T, FitKind Kind, string Text);

/// <summary>
/// The ways each preset fits a map of a size (docs/remake/map-editor.md §3.4, "The grid"), worked out on the lattice
/// (<see cref="LatticeMap"/>) and checked for the shipped maps' sizes by <c>MirrorTests</c>. The cells' places span
/// <c>X ∈ [0, 8w − 4]</c> and <c>Y ∈ [0, 4h − 4]</c>, so the ideal lines are <c>C = 8w − 4</c> and <c>D = 4h − 4</c>:
/// <list type="bullet">
/// <item><b>Left and right</b> mirrors <c>X → C − X</c>, on the cells only with <c>C ≡ 0 (mod 8)</c>, and <c>8w − 4</c> never is:
/// the line goes half a cell to the left (<c>C = 8w − 8</c>: the last cell of every odd row has no partner) or to the right
/// (<c>C = 8w</c>: the first cell of every even row). Never exact.</item>
/// <item><b>Top and bottom</b> mirrors <c>Y → D − Y</c> and shifts the copy by <c>T</c>, on the cells when
/// <c>D ≡ 0 (mod 4)</c> and <c>T ≡ D (mod 8)</c>: exact with <c>T = 0</c> when the height is odd; when it is even, one border
/// row left out (<c>D = 4h − 8</c> or <c>4h</c>) or the copy half a cell to the left or right (<c>T = ∓4</c>).</item>
/// <item><b>Turned half round</b> maps <c>(X, Y) → (C − X, D − Y)</c>, on the cells when <c>C ≡ D (mod 8)</c>: exact when the
/// height is even; when it is odd, as left and right (the line half a cell aside) or a border row left out.</item>
/// <item><b>Four quarters, mirrored</b>: left and right's line with top and bottom's.</item>
/// <item><b>Four quarters, turned</b>: the half turn's centre; the opposite quarter is the exact half turn, the two beside it
/// are turned by 90° and resampled to the nearest cell.</item>
/// </list>
/// The first fit of each preset is the one recommended for it. Every other symmetry (<see cref="MirrorSymmetry"/>) lies about a
/// cell, the one nearest the map's middle or a chosen one (<see cref="At(MirrorSymmetry, MapPos)"/>).
/// </summary>
[ModApi(Since = "0.3")]
public static class MirrorFits
{
    /// <summary>
    /// The ways a preset fits a map of <paramref name="width"/> × <paramref name="height"/> cells, the recommended one first.
    /// </summary>
    public static IReadOnlyList<MirrorFit> Of(MirrorPreset preset, int width, int height)
    {
        int c = 8 * width - 4, d = 4 * height - 4;
        bool odd = (height & 1) == 1;
        var leftRight = new List<MirrorFit>
        {
            new(c - 4, d, 0, FitKind.BorderLeftOut, "!core.mapeditor.mirror.fit.oddrows"),
            new(c + 4, d, 0, FitKind.BorderLeftOut, "!core.mapeditor.mirror.fit.evenrows"),
        };
        var topBottom = odd
            ? new List<MirrorFit> { new(c, d, 0, FitKind.Exact, "!core.mapeditor.mirror.fit.exact") }
            : new List<MirrorFit>
            {
                new(c, d - 4, 0, FitKind.BorderLeftOut, "!core.mapeditor.mirror.fit.lastrow"),
                new(c, d + 4, 0, FitKind.BorderLeftOut, "!core.mapeditor.mirror.fit.firstrow"),
                new(c, d, -4, FitKind.HalfCellOff, "!core.mapeditor.mirror.fit.shiftleft"),
                new(c, d, 4, FitKind.HalfCellOff, "!core.mapeditor.mirror.fit.shiftright"),
            };
        var halfTurn = odd
            ? new List<MirrorFit>
            {
                new(c - 4, d, 0, FitKind.BorderLeftOut, "!core.mapeditor.mirror.fit.oddrows"),
                new(c + 4, d, 0, FitKind.BorderLeftOut, "!core.mapeditor.mirror.fit.evenrows"),
                new(c, d - 4, 0, FitKind.BorderLeftOut, "!core.mapeditor.mirror.fit.lastrow"),
                new(c, d + 4, 0, FitKind.BorderLeftOut, "!core.mapeditor.mirror.fit.firstrow"),
            }
            : new List<MirrorFit> { new(c, d, 0, FitKind.Exact, "!core.mapeditor.mirror.fit.exact") };
        return preset switch
        {
            MirrorPreset.LeftRight => leftRight,
            MirrorPreset.TopBottom => topBottom,
            MirrorPreset.HalfTurn => halfTurn,
            MirrorPreset.QuartersMirrored => leftRight.SelectMany(lr => topBottom.Select(tb =>
                new MirrorFit(lr.C, tb.D, tb.T, (FitKind)Math.Max((int)lr.Kind, (int)tb.Kind), lr.Text + "|" + tb.Text))).ToList(),
            MirrorPreset.Tilted30 or MirrorPreset.Tilted60 or MirrorPreset.TiltedQuarters => [At(preset, Middle(width, height))],
            _ => halfTurn.Select(f => f with { Kind = FitKind.Resampled }).ToList(),
        };
    }

    /// <summary>
    /// The ways a symmetry fits a map of the size: a preset's that fits between the cells (<see cref="Of(MirrorPreset, int, int)"/>;
    /// the quarter turn's for four parts turned at any angle, whose centre is the same), else the one about the cell nearest the
    /// map's middle.
    /// </summary>
    public static IReadOnlyList<MirrorFit> Of(MirrorSymmetry symmetry, int width, int height) =>
        !symmetry.Exact ? Of(MirrorPreset.QuartersTurned, width, height)
        : symmetry is { AboutACell: false, Preset: { } preset } ? Of(preset, width, height) : [At(symmetry, Middle(width, height))];

    /// <summary>
    /// The one way of a preset about a chosen centre (docs/remake/map-editor.md §3.4, "Centre"): its lines through the cell's
    /// sample vertex, which every preset maps onto the lattice's cells (a line through a cell's middle is on the cells for both
    /// mirrors, and the half turn's centre with it); the cells whose partner falls outside the map stay as they are. The tilted
    /// mirrors always lie so, at first about the cell nearest the map's middle.
    /// </summary>
    public static MirrorFit At(MirrorPreset preset, MapPos centre) => At(MirrorSymmetry.Of(preset), centre);

    /// <summary>
    /// The one way of a symmetry about a chosen centre: as <see cref="At(MirrorPreset, MapPos)"/>; every symmetry but four parts
    /// turned lands every cell on a cell there.
    /// </summary>
    public static MirrorFit At(MirrorSymmetry symmetry, MapPos centre)
    {
        var (x, y) = LatticeMap.Half(centre);
        return new MirrorFit(2 * x, 2 * y, 0, symmetry.Exact ? FitKind.BorderLeftOut : FitKind.Resampled,
            symmetry.AboutACell ? "!core.mapeditor.mirror.fit.lattice" : "!core.mapeditor.mirror.fit.centre");
    }

    /// <summary>
    /// The cell nearest the middle of a map of the size (the tilted mirror's centre at first).
    /// </summary>
    public static MapPos Middle(int width, int height) => new((width - 1) / 2, (height - 1) / 2);

    /// <summary>
    /// The players a preset makes a map for.
    /// </summary>
    public static int Players(MirrorPreset preset) =>
        preset is MirrorPreset.QuartersMirrored or MirrorPreset.QuartersTurned or MirrorPreset.TiltedQuarters ? 4 : 2;

    /// <summary>
    /// Whether a preset's lines are tilted (<see cref="MirrorPreset.Tilted30"/>, <see cref="MirrorPreset.Tilted60"/>,
    /// <see cref="MirrorPreset.TiltedQuarters"/>): the grid's moves about a cell (<see cref="MirrorSymmetry.AboutACell"/>), not
    /// maps of <see cref="LatticeMap"/>.
    /// </summary>
    public static bool IsTilted(MirrorPreset preset) => MirrorSymmetry.Of(preset).AboutACell;

    /// <summary>
    /// The preset recommended for a number of players on a map of the size (docs/remake/map-editor.md §3.4: "recommends the exact
    /// choice"): for two, the half turn when the height is even and top and bottom when it is odd, both exact; for four, the
    /// quarters mirrored (every cell lands on a cell, where a quarter turn resamples).
    /// </summary>
    public static MirrorPreset Recommended(int players, int height) =>
        players == 4 ? MirrorPreset.QuartersMirrored : (height & 1) == 0 ? MirrorPreset.HalfTurn : MirrorPreset.TopBottom;
}
