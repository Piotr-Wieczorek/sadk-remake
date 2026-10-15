using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's client entry point: declares the renderer's global shader parameters, which its shaders need before
/// they compile (renderer.md §7.3), the map camera's input actions, and core.game's map layers (<see cref="MapLayers"/>);
/// all of it is taken away when the mod set is unloaded. The map view mode (<see cref="MapViewMode"/>) is declared by
/// its attribute.
/// </summary>
public sealed class RendererMod : IClientMod
{
    readonly List<IDisposable> registrations = new();

    public void OnLoad(ModContext ctx)
    {
        RenderGlobals.DeclareAll();
        CameraActions.Declare();
        registrations.Add(MapLayers.Register("core.game.environment", 100, () => new EnvironmentLayer()));
        registrations.Add(MapLayers.Register("core.game.terrain", 200, () => new Terrain.TerrainLayer()));
        registrations.Add(MapLayers.Register("core.game.water", 300, () => new WaterLayer()));
        registrations.Add(MapLayers.Register("core.game.objects", 400, () => new Objects.ObjectLayer()));
    }

    public void OnUnload(ModContext ctx)
    {
        foreach (var r in registrations) r.Dispose();
        registrations.Clear();
        CameraActions.Remove();
        RenderGlobals.RemoveAll();
    }
}
