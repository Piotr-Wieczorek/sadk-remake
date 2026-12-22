using System.Xml.Linq;
using Sadk.Engine;

namespace Core.MapEditor.Resize;

/// <summary>
/// A resize as one step of the editor's history (docs/remake/map-editor.md §3.5, §5): it holds the world before and the world
/// after (two sessions sharing one history). Undo hands the history back to the old world, whose earlier edits then undo on it,
/// and shows the old world; Redo shows the new one again as it was left, so the resized map comes back to the byte. The history
/// keeps it while the memory it takes allows (<see cref="Bytes"/>: the larger of the two worlds), as any other entry.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ResizeStep : IHistoryStep, IHoldsWorlds
{
    readonly Action<EditorSession, XElement?, ResizePlan, bool>? show;

    ResizeStep(EditorSession before, EditorSession after, ResizePlan plan, XElement? sidecarBefore, XElement? sidecarAfter,
        Action<EditorSession, XElement?, ResizePlan, bool>? show)
    {
        Before = before;
        After = after;
        Plan = plan;
        SidecarBefore = sidecarBefore;
        SidecarAfter = sidecarAfter;
        this.show = show;
        Bytes = Math.Max(Size(before), Size(after));
    }

    /// <summary>
    /// The map before the resize.
    /// </summary>
    public EditorSession Before { get; }

    /// <summary>
    /// The map after it.
    /// </summary>
    public EditorSession After { get; }

    /// <summary>
    /// The resize.
    /// </summary>
    public ResizePlan Plan { get; }

    /// <summary>
    /// The editor's file of each map (its sidecar parts' state, <see cref="MapPackages.EditorXml"/>), handed to the view built on it.
    /// </summary>
    public XElement? SidecarBefore { get; }

    /// <inheritdoc cref="SidecarBefore"/>
    public XElement? SidecarAfter { get; }

    /// <summary>
    /// The session the editor works on after the step's last Undo or Redo.
    /// </summary>
    public EditorSession Current { get; private set; } = null!;

    public string Name => "!core.mapeditor.resize.title";

    public long Bytes { get; }

    /// <summary>
    /// Makes the resize a step of the old session's history: the new session takes the history over
    /// (<see cref="EditorSession.History"/>, sent to its world), the step is kept and <paramref name="show"/> called to show the new
    /// map (the editor's view; null without one). <paramref name="show"/> gets the session to show, its editor's file, the plan,
    /// and whether it is the map after the resize. The environment goes along (<see cref="EditorSession.CarryEnvironment"/>), its
    /// zones' centres moved by <paramref name="zoneCentre"/> (the original's world x, z of the old map to the new map's) and their
    /// radii scaled by <paramref name="zoneRadius"/>.
    /// </summary>
    public static ResizeStep Commit(EditorSession before, ResizeOutcome outcome, XElement? sidecarBefore, XElement? sidecarAfter,
        ResizePlan plan, Action<EditorSession, XElement?, ResizePlan, bool>? show,
        Func<(float X, float Z), (float X, float Z)>? zoneCentre = null, float zoneRadius = 1)
    {
        var after = outcome.Session;
        after.TakeHistory(before);
        after.CarryEnvironment(before, zoneCentre, zoneRadius);
        var step = new ResizeStep(before, after, plan, sidecarBefore, sidecarAfter, show);
        step.Go(after, sidecarAfter, true);
        before.History.Add(step);
        return step;
    }

    /// <summary>
    /// How a resize moves the environment's zones (map-editor.md §3.5): a centre (the original's world x, z on the old map, whose
    /// geometry is <paramref name="old"/>) as a lattice position, moved by the plan (<see cref="ResizePlan.ToNew"/>), as the new
    /// map's world x, z (its origin follows its size, <see cref="ZoneSpace"/>); the radii scaled by the geometric mean of the
    /// stretch, unchanged when placed freely.
    /// </summary>
    public static (Func<(float X, float Z), (float X, float Z)> Centre, float Radius) ZoneMap(Core.Game.Rendering.MapGeometry old,
        Sadk.Formats.Map.S2mMap map, ResizePlan plan)
    {
        var moved = new Core.Game.Rendering.MapGeometry(map, (old.StepX, old.HeightScale, old.StepZ));
        var (fx, fy) = plan.Factor;
        return (zone =>
        {
            var (vx, vy) = ZoneSpace.ToVertex(old, zone.X, zone.Z);
            var (nx, ny) = plan.ToNew(vx, vy);
            return ZoneSpace.FromVertex(moved, (float)nx, (float)ny);
        }, plan.Stretch ? (float)Math.Sqrt(1 / (fx * fy)) : 1);
    }

    IEnumerable<Sadk.Engine.Simulation.World> IHoldsWorlds.Worlds => [Before.World, After.World];

    public void Undo() => Go(Before, SidecarBefore, false);

    public void Redo() => Go(After, SidecarAfter, true);

    void Go(EditorSession to, XElement? sidecar, bool resized)
    {
        Current = to;
        to.History.Rebind(to.Edit);
        show?.Invoke(to, sidecar, Plan, resized);
    }

    // what a world keeps: its heights, cell values and objects, roughly
    static long Size(EditorSession s) =>
        4096 + (long)s.Edit.Map.VertexWidth * s.Edit.Map.VertexHeight * 4 + (long)s.Edit.Map.Width * s.Edit.Map.Height * 64;
}
