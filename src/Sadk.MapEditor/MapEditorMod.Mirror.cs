using Sadk.Engine.Mods;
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
    partial void LoadMirror(Registrar to, List<IDisposable> registrations)
    {
        to.Register(MapEditorParts.Modes, new EditorModeType(MirrorMode.Id, "!core.mapeditor.mode.mirror", 950, c => new MirrorMode(c))
        {
            Key = Key.I, Icon = "mapeditor/icons/mirror.svg", Keep = MirrorMode.Keep,
        });
        foreach (var shortcut in MirrorShortcuts.Own) to.Register(MirrorShortcuts.Registry, shortcut);
        foreach (var row in MirrorRowKinds.Own) to.Register(MirrorRowKinds.Registry, row);
    }

    // the Mirror mode, chosen when it is not
    MirrorMode? Mirror()
    {
        if (View?.Context is not { } c) return null;
        if (c.ModeId != MirrorMode.Id) c.SetMode(MirrorMode.Id);
        return c.Mode as MirrorMode;
    }

    /// <summary>
    /// <c>core.mapeditor.mirror.fair {parts?, turned?, angle?, preset?, across?, fit?, original?, off?, x?, y?}</c>: Mirror's "Make
    /// the map fair" (map-editor.md §3.4) with a symmetry (<see cref="MirrorSymmetry"/>): <c>parts</c> 2, 3, 4 or 6, <c>turned</c>
    /// the copies turned rather than mirrored, <c>angle</c> the first line's from upright, counter-clockwise, in degrees (the nearest
    /// offered, <see cref="MirrorSymmetry.Nearest"/>); or a shortcut by its id (<see cref="MirrorShortcuts.Registry"/>), <c>preset</c>
    /// <c>leftright</c>, <c>topbottom</c>, <c>halfturn</c> (cut between top and bottom with <c>across</c>, a shortcut's
    /// <see cref="MirrorShortcut.Across"/>), <c>quartersmirrored</c>, <c>quartersturned</c>, <c>tilted30</c>, <c>tilted60</c>,
    /// <c>tiltedquarters</c> or a mod's. <c>fit</c> the line's choice (0 the recommended); <c>original</c>
    /// the part (MirrorPlan's numbering: halves 0 and 1, quarters x side + 2 · y side, the parts about a cell counter-clockwise from
    /// the first line); <c>off</c> the parts whose copies are switched off ("1,3"); <c>x</c>, <c>y</c> the cell the lines go
    /// through (without them, the map's middle).
    /// </summary>
    [Handler("core.mapeditor.mirror.fair")]
    void MirrorFair(MirrorFairParams p)
    {
        MirrorSymmetry symmetry;
        if (p.Parts is { } parts) symmetry = MirrorSymmetry.Nearest(parts, p.Turned ?? false, p.Angle ?? 0);
        else if (MirrorShortcuts.Find(p.Preset) is { } shortcut)
            symmetry = p.Across == true && shortcut.Across is { } across ? across : shortcut.Symmetry;
        else return;
        var off = (p.Off ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out int k) ? k : -1).ToList();
        Mirror()?.Fair(symmetry, p.Fit, p.Original, off, p.X is { } x && p.Y is { } y ? new MapPos(x, y) : null);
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
public sealed record MirrorFairParams(string? Preset = null, int? Fit = null, int? Original = null, bool? Across = null, string? Off = null,
    int? X = null, int? Y = null, int? Parts = null, bool? Turned = null, int? Angle = null);

/// <summary>
/// The parameters of <c>core.mapeditor.mirror.turn</c>.
/// </summary>
public sealed record MirrorTurnParams(int X0, int Y0, int X1, int Y1, bool? FlipX = null, bool? FlipY = null, int? X = null, int? Y = null);
