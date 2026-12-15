using Sadk.Engine;

namespace Core.MapEditor.Mirror;

/// <summary>
/// What "Make the map fair" makes (docs/remake/map-editor.md §3.4, "Symmetry"): the number of parts, one a player's or a team's,
/// whether the copies are mirrored or turned, and the angle of the first line from upright, counter-clockwise (its top to the
/// left), in steps of 30°.
/// <para>
/// About a cell the hex grid has twelve exact moves, six turns by multiples of 60° and six mirrors across lines 30° apart, so
/// its exact symmetries are few, and the tool offers them all: two parts mirrored across a line (six angles) or turned by 180°
/// (the cut along one of six lines); three parts turned by 120° (the first cut at one of four angles); four parts mirrored across
/// two lines at a right angle (three angles), the opposite part turned by 180°; six parts turned by 60° or mirrored across three
/// lines (two angles each). Two kinds of symmetry offered are not exact, the grid having no such turn: four parts turned by 90°
/// (the cuts at the same three angles), in the plane scaled so the map's half extents are equal, so a quarter lands on a quarter;
/// and five parts turned by 72° (the first cut upright, 30°, 60° or level; the maintainer's tester, 2026-12-15: "doesn't have
/// to be a line", "approximate is enough"), in the plane itself, so a copy keeps the original's shapes and distances. Five
/// mirrors would make ten parts: five parts are turned only.
/// </para>
/// <para>
/// Five of the symmetries are presets that lie between the cells as well as through them (<see cref="MirrorFits.Of(MirrorPreset, int, int)"/>): left and
/// right, top and bottom, the half turn cut upright or level, the quarters mirrored and turned. Every other one lies about a
/// cell (<see cref="AboutACell"/>), the grid's own moves.
/// </para>
/// </summary>
/// <param name="Parts">the parts: 2, 3, 4, 5 or 6</param>
/// <param name="Turned">the copies are turned about the centre (true) or mirrored across the lines (false)</param>
/// <param name="Angle">the first line's angle from upright, counter-clockwise, in degrees (a multiple of 30)</param>
[ModApi(Since = "0.3")]
public readonly record struct MirrorSymmetry(int Parts, bool Turned, int Angle)
{
    /// <summary>
    /// The numbers of parts offered.
    /// </summary>
    public static IReadOnlyList<int> PartCounts { get; } = [2, 3, 4, 5, 6];

    /// <summary>
    /// The angles the first line may take for a number of parts and a kind of copy, empty when there is no such symmetry (three
    /// or five parts mirrored: three mirrors make six parts, five ten).
    /// </summary>
    public static IReadOnlyList<int> Angles(int parts, bool turned) => (parts, turned) switch
    {
        (2, _) => [0, 30, 60, 90, 120, 150],
        (3, true) or (5, true) => [0, 30, 60, 90],
        (4, _) => [0, 30, 60],
        (6, _) => [0, 30],
        _ => [],
    };

    /// <summary>
    /// Whether the tool offers this symmetry.
    /// </summary>
    public bool IsValid => Angles(Parts, Turned).Contains(Angle);

    /// <summary>
    /// The symmetry offered nearest to the one asked for: the kind of copy the parts allow (turned when they allow no mirror), the
    /// angle when it is offered, else the first.
    /// </summary>
    public static MirrorSymmetry Nearest(int parts, bool turned, int angle)
    {
        if (!PartCounts.Contains(parts)) parts = 2;
        if (Angles(parts, turned).Count == 0) turned = !turned;
        var angles = Angles(parts, turned);
        return new MirrorSymmetry(parts, turned, angles.Contains(angle) ? angle : angles[0]);
    }

    /// <summary>
    /// Every cell lands on a cell: every symmetry but four and five parts turned.
    /// </summary>
    public bool Exact => !(Turned && Parts is 4 or 5);

    /// <summary>
    /// The building spots are kept: a copy's building lands with its flag where the mirrored flag lies. Only the mirror across the
    /// line 30° from upright does so: it runs along direction 1 ↔ 4, a building's way from its anchor to its flag; every other move
    /// turns that way, so on uneven ground a large building's or a mine's spot may differ between the parts.
    /// </summary>
    public bool KeepsSpots => Parts == 2 && !Turned && Angle == 30;

    /// <summary>
    /// The preset this symmetry is, or null.
    /// </summary>
    public MirrorPreset? Preset => (Parts, Turned, Angle) switch
    {
        (2, false, 0) => MirrorPreset.LeftRight,
        (2, false, 90) => MirrorPreset.TopBottom,
        (2, true, 0) or (2, true, 90) => MirrorPreset.HalfTurn,
        (4, false, 0) => MirrorPreset.QuartersMirrored,
        (4, true, 0) => MirrorPreset.QuartersTurned,
        (2, false, 30) => MirrorPreset.Tilted30,
        (2, false, 60) => MirrorPreset.Tilted60,
        (4, false, 60) => MirrorPreset.TiltedQuarters,
        _ => null,
    };

    /// <summary>
    /// Whether it lies about a cell by the grid's own moves (<see cref="MirrorPlan"/>), not between the cells as the five presets
    /// that fit (<see cref="MirrorFits.Of(MirrorPreset, int, int)"/>) and the resampled turns (four and five parts) at every angle.
    /// </summary>
    public bool AboutACell => Exact && Preset is not (MirrorPreset.LeftRight or MirrorPreset.TopBottom or MirrorPreset.HalfTurn
        or MirrorPreset.QuartersMirrored or MirrorPreset.QuartersTurned);

    /// <summary>
    /// The symmetry of a preset; the half turn cut level when <paramref name="across"/>, else upright.
    /// </summary>
    public static MirrorSymmetry Of(MirrorPreset preset, bool across = false) => preset switch
    {
        MirrorPreset.LeftRight => new(2, false, 0),
        MirrorPreset.TopBottom => new(2, false, 90),
        MirrorPreset.HalfTurn => new(2, true, across ? 90 : 0),
        MirrorPreset.QuartersMirrored => new(4, false, 0),
        MirrorPreset.QuartersTurned => new(4, true, 0),
        MirrorPreset.Tilted30 => new(2, false, 30),
        MirrorPreset.Tilted60 => new(2, false, 60),
        _ => new(4, false, 60),
    };
}
