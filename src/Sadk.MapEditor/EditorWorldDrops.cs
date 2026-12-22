using Godot;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// A history step that keeps worlds of its own (a resize's world before and after it, <see cref="Resize.ResizeStep"/>; a mod's
/// step that shows another session as a resize does): the editor keeps them while the step is in the history, and lets them go
/// when the step leaves it and no open map's line holds them (<see cref="EditorWorldDrops"/>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IHoldsWorlds
{
    /// <summary>
    /// The worlds the step keeps.
    /// </summary>
    IEnumerable<World> Worlds { get; }
}

/// <summary>
/// Who lets the map editor's worlds go (docs/remake/mod-api.md M4, "A world's drop"): an editor world has no tick driver, so the
/// editor drops it (<see cref="World.Drop"/>) once nothing of the editor keeps it. What keeps a world is a line: the session an
/// open view shows or the one put aside (File, New; test play; a resize, <see cref="EditorStash"/>), with the sessions its
/// history's steps hold (a resize's world before and after, the undo and the redo alike). A world is dropped when the view that
/// showed its session closes and the session is not the one put aside, when the session put aside is forgotten (another map
/// opened, the editor's mod unloaded), and when a step that held it leaves the history (undone steps given up by a new edit, the
/// oldest steps over the history's memory) while no line keeps it. A system's failure in its <c>OnWorldDropped</c> is reported
/// as a warning, the editor goes on. Main thread. The editor's own (<c>MapEditorMod</c>) serves its views; a tool that shows
/// sessions of its own keeps them through one of its own.
/// </summary>
/// <param name="putAside">The session put aside for the next view, or null: its line is kept too.</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class EditorWorldDrops(Func<EditorSession?> putAside)
{
    readonly List<EditorSession> shown = new();

    /// <summary>
    /// A view shows the session: its line is kept, and the worlds its history's steps hold are let go when they leave it.
    /// </summary>
    public void Hold(EditorSession session)
    {
        if (!shown.Contains(session)) shown.Add(session);
        session.History.Discarded = steps => Release(steps.OfType<IHoldsWorlds>().SelectMany(s => s.Worlds));
    }

    /// <summary>
    /// The view that showed the session closed: the worlds of its line that no other line keeps are dropped.
    /// </summary>
    public void Let(EditorSession session)
    {
        shown.Remove(session);
        Release(LineOf(session));
    }

    /// <summary>
    /// The session put aside was forgotten: the worlds of its line that no other line keeps are dropped.
    /// </summary>
    public void Forget(EditorSession session) => Release(LineOf(session));

    /// <summary>
    /// The worlds a session's line keeps: its own, and those its history's steps hold.
    /// </summary>
    public static IEnumerable<World> LineOf(EditorSession session) =>
        session.History.KeptSteps().OfType<IHoldsWorlds>().SelectMany(s => s.Worlds).Prepend(session.World);

    // drops the worlds of the candidates that no line kept now holds
    void Release(IEnumerable<World> candidates)
    {
        var kept = new HashSet<World>(ReferenceEqualityComparer.Instance);
        foreach (var s in shown) kept.UnionWith(LineOf(s));
        if (putAside() is { } aside) kept.UnionWith(LineOf(aside));
        var seen = new HashSet<World>(ReferenceEqualityComparer.Instance);
        foreach (var world in candidates.ToList())
            if (seen.Add(world) && !kept.Contains(world)) Drop(world);
    }

    /// <summary>
    /// Drops a world the editor made and no longer keeps; a system's failure is a warning.
    /// </summary>
    public static void Drop(World world)
    {
        if (world.Dropped) return;
        try { world.Drop(); }
        catch (Exception e) when (e is InvalidOperationException or AggregateException)
        {
            GD.PushWarning($"core.mapeditor: an editor world was dropped with a failure: {e.Message}");
        }
    }
}
