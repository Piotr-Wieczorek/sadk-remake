using System.Reflection;
using Core.MapEditor;
using Sadk.Engine.Mods;
using Sadk.Presentation.Rendering;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The editor without a scene tree, for the tests of what its parts do to the map.
/// </summary>
static class EditorKit
{
    /// <summary>
    /// The context of a session as the editor's parts get it, without a renderer, a camera and a screen: an object section, a
    /// dialog's work on the map, the undo history. A part that draws does not run on it.
    /// </summary>
    /// <param name="session">the edited map</param>
    /// <param name="mod">the context of a loaded mod set, or null for one that knows no mods</param>
    public static EditorContext Context(EditorSession session, ModContext? mod = null)
    {
        mod ??= new ModContext { Manifest = null!, Log = null!, Harmony = null!, Vfs = MatchKit.Vfs, Settings = null!, Intents = null! };
        var render = new RenderContext(mod.Vfs, null!, session.World.Registry!, null);
        var c = (EditorContext)typeof(EditorContext).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single()
            .Invoke([mod, render, null, session, null, null, null, null, (Func<string, bool>)(_ => false)]);
        c.MapEdited += _ => typeof(EditorContext).GetMethod("Edited", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(c, null);
        return c;
    }
}
