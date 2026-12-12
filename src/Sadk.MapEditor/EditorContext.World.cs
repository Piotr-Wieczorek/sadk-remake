using Sadk.Engine.Simulation;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    /// <summary>
    /// What the edited world announced since the last time (its simulation events: an entity added, the named points changed, a
    /// mod's own event), each frame it announced anything, after the view's feeds took it over: what a list or a mark that shows
    /// something of the world follows. Undo and Redo announce as edits do.
    /// <code><![CDATA[
    /// c.Announced += events => { if (events.Any(e => e is BeaconsChanged)) Rebuild(); };
    /// ]]></code>
    /// </summary>
    public event Action<IReadOnlyList<SimEvent>>? Announced;

    internal void RaiseAnnounced(IReadOnlyList<SimEvent> events) => Announced?.Invoke(events);
}
