using Core.MapEditor.Mirror;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

public sealed partial class MapEditorMod
{
    /// <summary>
    /// The Mirror mode (docs/remake/map-editor.md §3.4; <see cref="MirrorMode"/>), after Rotate on the icon bar; the Edit menu's
    /// "Mirror map" chooses it.
    /// </summary>
    partial void LoadMirror(List<IDisposable> registrations)
    {
        registrations.Add(MapEditorParts.Modes.Register(new EditorModeType(MirrorMode.Id, "!core.mapeditor.mode.mirror", 950, c => new MirrorMode(c))
        {
            Key = Key.I, Icon = "mapeditor/icons/mirror.svg",
        }));
    }

    // the Mirror mode, chosen when it is not
    MirrorMode? Mirror()
    {
        if (View?.Context is not { } c) return null;
        if (c.ModeId != MirrorMode.Id) c.SetMode(MirrorMode.Id);
        return c.Mode as MirrorMode;
    }

    /// <summary>
    /// <c>core.mapeditor.mirror.fair {preset, fit?, original?, across?, off?, x?, y?}</c>: Mirror's "Make the map fair"
    /// (map-editor.md §3.4): <c>preset</c> <c>leftright</c>, <c>topbottom</c>, <c>halfturn</c>, <c>quartersmirrored</c>,
    /// <c>quartersturned</c>, <c>tilted30</c>, <c>tilted60</c> or <c>tiltedquarters</c>; <c>fit</c> the line's choice (0 the recommended); <c>original</c> the part (halves 0
    /// and 1, quarters 0 .. 3: x side + 2 · y side); <c>across</c> the half turn's line between top and bottom; <c>off</c> the parts
    /// whose copies are switched off ("1,3"); <c>x</c>, <c>y</c> the cell the lines go through (without them, the map's middle).
    /// </summary>
    [Handler("core.mapeditor.mirror.fair")]
    void MirrorFair(MirrorFairParams p)
    {
        var preset = Enum.GetValues<MirrorPreset>().FirstOrDefault(x => string.Equals(x.ToString(), p.Preset, StringComparison.OrdinalIgnoreCase));
        var off = (p.Off ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out int k) ? k : -1).ToList();
        Mirror()?.Fair(preset, p.Fit, p.Original, p.Across, off, p.X is { } x && p.Y is { } y ? new MapPos(x, y) : null);
    }

    /// <summary>
    /// <c>core.mapeditor.mirror.turn {x0, y0, x1, y1, flipx?, flipy?, x?, y?}</c>: Mirror's "Turn a part over": the rectangle of
    /// cells, turned over from left to right (<c>flipx</c>, at first) and from top to bottom (<c>flipy</c>), its centre put on the cell
    /// <c>x</c>, <c>y</c> (back where it was without them).
    /// </summary>
    [Handler("core.mapeditor.mirror.turn")]
    void MirrorTurn(MirrorTurnParams p) =>
        Mirror()?.Turn(new MapPos(p.X0, p.Y0), new MapPos(p.X1, p.Y1), p.FlipX ?? true, p.FlipY ?? false,
            p.X is { } x && p.Y is { } y ? new MapPos(x, y) : null);

    /// <summary>
    /// <c>core.mapeditor.mirror.apply</c>: Mirror's Apply, one undo step.
    /// </summary>
    [Handler("core.mapeditor.mirror.apply")]
    void MirrorApplyIntent() => Mirror()?.Apply();
}

/// <summary>
/// The parameters of <c>core.mapeditor.mirror.fair</c>.
/// </summary>
public sealed record MirrorFairParams(string Preset, int? Fit = null, int? Original = null, bool? Across = null, string? Off = null,
    int? X = null, int? Y = null);

/// <summary>
/// The parameters of <c>core.mapeditor.mirror.turn</c>.
/// </summary>
public sealed record MirrorTurnParams(int X0, int Y0, int X1, int Y1, bool? FlipX = null, bool? FlipY = null, int? X = null, int? Y = null);
