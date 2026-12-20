using Core.Game.Rendering.Selection;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The base game's info boxes, selection actions, message kinds, map script interface handlers, hover tip sources and plot looks, registered once for the test process as core.game's client entry registers
/// them in a match (the tests load no client code).
/// </summary>
static class BaseSelection
{
    static readonly bool registered = Register();

    static bool Register()
    {
        // into the process's scope whichever test asks first, and not as core.game: a mod set a test loads into the same scope
        // takes its mods' entries away by their ids when it is unloaded, core.game's among them
        var to = Sadk.Engine.Mods.RegistrySet.Default.For("test.base");
        OriginalInfoBoxes.Register(to);
        GameActions.Register(to);
        Core.Game.Rendering.Messages.MessageKinds.Register(to);
        Core.Game.Rendering.ScriptUiHandlers.Register(to);
        HoverTips.Register(to);
        Core.Game.Rendering.BuildMode.PlotLooks.Register(to);
        return true;
    }

    /// <summary>
    /// Makes sure the base boxes and actions are registered.
    /// </summary>
    public static void Ensure() => _ = registered;

    /// <summary>
    /// A menu selection of the local player over the world, with the base boxes and actions registered.
    /// </summary>
    public static MenuSelection Selection(Func<IWorldView> world, int local, Func<MapPos, uint> flags, Func<IGameCommand, bool> submit,
                                          SelectionDecisions? decisions = null)
    {
        Ensure();
        return new MenuSelection(world, local, flags, submit, null, decisions);
    }

    /// <summary>
    /// The content of the base box of a name for the selected object, read without a view.
    /// </summary>
    public static T Read<T>(IWorldView world, string? box, SelectionTarget target, string headline = "", int local = -1) where T : InfoBoxPart
    {
        Ensure();
        return Assert.IsAssignableFrom<T>(InfoBoxes.Read(world, box, target, headline, local));
    }

    /// <summary>
    /// The base box of a name.
    /// </summary>
    public static IInfoBox Box(string? name)
    {
        Ensure();
        return InfoBoxes.Find(name) ?? throw new ArgumentException($"no box {name}");
    }
}
