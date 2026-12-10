using Core.Game.Navy;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// The harbours and sea routes drawn on the map (docs/remake/map-editor.md §4.3, Harbours and Routes), as the original editor's
/// harbour overlay marks them (<c>MapEditor_DrawHarborOverlay</c> S 00604340: "H" on the harbour, "S" on each dock, "WS" on each
/// exit, "WS ShipRoute" on an exit with a route): coloured hexagons that follow the ground and the water, the routes' cells
/// between their buoys.
/// </summary>
[ModApi(Since = "0.3")]
public static class NavyMarks
{
    /// <summary>The harbour's cell, where its flag stands.</summary>
    public static Color Harbour => new(1f, 0.78f, 0.2f);

    /// <summary>An exit without a route.</summary>
    public static Color Exit => new(0.25f, 0.5f, 1f);

    /// <summary>An exit a route ends at: a buoy.</summary>
    public static Color Buoy => new(0.3f, 0.95f, 0.4f);

    /// <summary>A docking position.</summary>
    public static Color Dock => new(0.55f, 0.82f, 1f);

    /// <summary>A route's cells.</summary>
    public static Color Route => new(0.2f, 0.9f, 0.9f);

    /// <summary>Where something cannot go.</summary>
    public static Color Invalid => new(0.95f, 0.15f, 0.1f);

    /// <summary>
    /// The cells of a harbour: its cell, its exits (buoys where a route ends) and their docks.
    /// </summary>
    public static IEnumerable<(MapPos Cell, Color Colour)> Of(Harbour h, float alpha)
    {
        yield return (h.Cell, Harbour with { A = alpha });
        foreach (var e in h.Exits)
        {
            foreach (var d in e.Docks) yield return (d.Cell, Dock with { A = alpha * 0.8f });
            yield return (e.Cell, (e.Route.IsValid ? Buoy : Exit) with { A = alpha });
        }
    }

    /// <summary>
    /// The cells a harbour of a facing would have on a cell (<see cref="NavySystem.ExitsOf"/>): its cell, its exits and docks.
    /// </summary>
    public static IEnumerable<(MapPos Cell, Color Colour)> Of(HarbourDef def, MapPos cell, bool valid, float alpha)
    {
        yield return (cell, (valid ? Harbour : Invalid) with { A = alpha });
        if (!valid) yield break;
        foreach (var (exit, docks) in NavySystem.ExitsOf(def, cell))
        {
            yield return (docks.A, Dock with { A = alpha * 0.8f });
            yield return (docks.B, Dock with { A = alpha * 0.8f });
            yield return (exit, Exit with { A = alpha });
        }
    }

    /// <summary>
    /// Every harbour and route of the edited map; null when there is none.
    /// </summary>
    public static MeshInstance3D? Draw(EditorContext c)
    {
        var cells = new List<(MapPos, Color)>();
        foreach (var r in c.Edit.Routes)
            for (int i = 1; i < r.Path.Count - 1; i++) cells.Add((r.Path[i], Route with { A = 0.45f }));
        foreach (var h in c.Edit.Harbours) cells.AddRange(Of(h, 0.6f));
        return cells.Count == 0 ? null : GroundMarks.CellHexagons(c, cells.Where(x => c.Map.InMap(x.Item1)), 0.8f);
    }
}

/// <summary>
/// The harbours and routes overlay (<see cref="NavyMarks"/>): shown in every mode while it is switched on, drawn again after every
/// edit.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class NavyOverlay : IEditorOverlay
{
    /// <summary>
    /// The overlay's id (<see cref="MapEditorParts.Overlays"/>).
    /// </summary>
    public const string Id = "core.mapeditor.overlay.navy";

    readonly EditorContext context;
    MeshInstance3D? drawn;
    bool dirty = true;

    public NavyOverlay(EditorContext context)
    {
        this.context = context;
        Node = new Node3D { Name = "NavyMarks" };
        Node.Ready += Redraw;
    }

    public Node3D Node { get; }

    public void MapChanged(GridRect cells)
    {
        if (dirty) return;
        dirty = true;
        if (Node.IsInsideTree()) Callable.From(Redraw).CallDeferred();
    }

    void Redraw()
    {
        if (!dirty || !GodotObject.IsInstanceValid(Node)) return;
        dirty = false;
        drawn?.QueueFree();
        drawn = NavyMarks.Draw(context);
        if (drawn is not null) Node.AddChild(drawn);
    }

    public void Dispose() => drawn = null;
}
