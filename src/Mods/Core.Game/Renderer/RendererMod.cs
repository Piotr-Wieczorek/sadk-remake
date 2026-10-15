using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's client entry point: declares the renderer's global shader parameters, which its shaders need before
/// they compile (renderer.md §7.3), and the map camera's input actions; both are taken away when the mod set is
/// unloaded. The map view mode
/// (<see cref="MapViewMode"/>) is declared by its attribute.
/// </summary>
public sealed class RendererMod : IClientMod
{
    public void OnLoad(ModContext ctx)
    {
        RenderGlobals.DeclareAll();
        CameraActions.Declare();
    }

    public void OnUnload(ModContext ctx)
    {
        CameraActions.Remove();
        RenderGlobals.RemoveAll();
    }
}
