using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.MapEditor.Mirror;

/// <summary>
/// The shortcuts of "Make the map fair" (docs/remake/map-editor.md §3.4, the pictures under the symmetry; <see cref="MirrorShortcut"/>):
/// named symmetries, four to a row in their order, each drawn by its picture (<see cref="SymmetryPicture"/>) and chosen by its id with
/// <c>core.mapeditor.mirror.fair {preset}</c>. core.mapeditor's are the original presets (<see cref="MirrorPreset"/>, ids
/// <c>leftright</c> … <c>tiltedquarters</c>); a mod adds a symmetry the hex grid offers (<see cref="MirrorSymmetry.IsValid"/>) the same way:
/// <code><![CDATA[
/// ctx.Register(MirrorShortcuts.Registry, new MirrorShortcut("mymod.threeway", "!mymod.mirror.threeway", "!mymod.mirror.short.threeway",
///     900, new MirrorSymmetry(3, true, 0)));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class MirrorShortcuts
{
    /// <summary>
    /// The shortcuts by id, in their order.
    /// </summary>
    public static readonly RegistryKey<MirrorShortcut> Registry = EditorEntries.Key<MirrorShortcut>("core.mapeditor.mirrorShortcuts");

    /// <summary>
    /// core.mapeditor's shortcuts, the presets in the order of <see cref="MirrorPreset"/>: the half turn cut upright, or level on a map
    /// it splits so (<see cref="MirrorPlan.SplitsAcross"/>).
    /// </summary>
    public static IReadOnlyList<MirrorShortcut> Own { get; } = Enum.GetValues<MirrorPreset>().Select((p, i) =>
        new MirrorShortcut(IdOf(p), $"!core.mapeditor.mirror.preset.{IdOf(p)}", $"!core.mapeditor.mirror.short.{IdOf(p)}", 100 * (i + 1),
            MirrorSymmetry.Of(p)) { Across = p == MirrorPreset.HalfTurn ? MirrorSymmetry.Of(p, across: true) : null }).ToList();

    /// <summary>
    /// The id of a preset's shortcut (its name in lower case).
    /// </summary>
    public static string IdOf(MirrorPreset preset) => preset.ToString().ToLowerInvariant();

    /// <summary>
    /// The shortcut of an id (the letters' case ignored), or null.
    /// </summary>
    public static MirrorShortcut? Find(string? id)
    {
        if (id is null) return null;
        if (Registry.Get(id) is { } exact) return exact;
        foreach (var s in Registry.All())
            if (string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) return s;
        return null;
    }
}

/// <summary>
/// A shortcut of "Make the map fair" (<see cref="MirrorShortcuts.Registry"/>): its id, its tooltip (a text key taking the number of
/// players), its caption under the picture (a text key), its order, and the symmetry it chooses; with <see cref="Across"/> a second
/// form of it, chosen on a map the symmetry splits better so, and kept when the chosen symmetry is either form already.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record MirrorShortcut(string Id, string Text, string Caption, int Order, MirrorSymmetry Symmetry) : IEditorEntry
{
    /// <summary>
    /// The second form, cut along the other axis (the half turn's level cut), or null.
    /// </summary>
    public MirrorSymmetry? Across { get; init; }

    /// <summary>
    /// The number of players the symmetry makes the map for: its parts.
    /// </summary>
    public int Players => Symmetry.Parts;

    /// <summary>
    /// Whether a symmetry is this shortcut's (either form).
    /// </summary>
    public bool Is(MirrorSymmetry s) => s == Symmetry || Across == s;

    /// <summary>
    /// The symmetry the shortcut chooses while <paramref name="chosen"/> is chosen on a map of the size: the chosen one when it is
    /// the shortcut's, else <see cref="Across"/> on a map it splits so (<see cref="MirrorPlan.SplitsAcross"/>), else
    /// <see cref="Symmetry"/>.
    /// </summary>
    public MirrorSymmetry For(MirrorSymmetry chosen, int width, int height) =>
        Is(chosen) ? chosen : Across is { } across && MirrorPlan.SplitsAcross(width, height) ? across : Symmetry;
}

/// <summary>
/// The rows of what Mirror applies to beside Copy's layers that are entries (docs/remake/map-editor.md §3.4, "What it applies to";
/// <see cref="MirrorRow"/>): a check box each, after the start positions and the harbours (<see cref="MirrorRows"/>), its work done
/// in the Apply's undo step once the copies are down. core.mapeditor's is the environment zones (<see cref="ZonesId"/>); a mod
/// mirrors what it keeps of its own the same way:
/// <code><![CDATA[
/// ctx.Register(MirrorRowKinds.Registry, new MirrorRow("mymod.marks", "!mymod.mirror.marks", 900, a => MyMarks.Mirror(a)));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class MirrorRowKinds
{
    /// <summary>
    /// The rows by id, in their order.
    /// </summary>
    public static readonly RegistryKey<MirrorRow> Registry = EditorEntries.Key<MirrorRow>("core.mapeditor.mirrorRows");

    /// <summary>
    /// The id of the environment zones' row.
    /// </summary>
    public const string ZonesId = "zones";

    /// <summary>
    /// core.mapeditor's rows: the environment zones, at the mirrored place (<see cref="MirrorZones"/>).
    /// </summary>
    public static IReadOnlyList<MirrorRow> Own { get; } =
    [
        new(ZonesId, "!core.mapeditor.mirror.zones", 100, a =>
        {
            if (a.Context.Session.Environment is { } env)
                MirrorZones.Run(env, a.Context.Geometry, a.Context.Map.Width, a.Context.Map.Height, a.Copies, a.PointTo);
        }),
    ];
}

/// <summary>
/// A row of what Mirror applies to (<see cref="MirrorRowKinds.Registry"/>): its id (its choice is kept as <c>mirror.&lt;id&gt;</c>),
/// its check box's text (a text key), its order, whether it is on at first, and what it does when it is on, inside the Apply's undo
/// step after the copies are put down.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record MirrorRow(string Id, string Text, int Order, Action<MirrorRowApply> Put) : IEditorEntry
{
    /// <summary>
    /// Whether the row is on before the map maker chose.
    /// </summary>
    public bool OnAtFirst { get; init; } = true;
}

/// <summary>
/// What a row's <see cref="MirrorRow.Put"/> is given: the open editor, the copies just put down, where a point of a copy's source
/// lands (a vertex position, fractional: columns with the odd rows' half step, rows) and the Apply's report.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record MirrorRowApply(EditorContext Context, IReadOnlyList<MirrorCopy> Copies,
    Func<MirrorCopy, double, double, (double X, double Y)> PointTo, MirrorReport Report);
