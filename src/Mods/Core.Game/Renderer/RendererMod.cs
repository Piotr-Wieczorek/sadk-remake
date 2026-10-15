using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's client entry point: registers core.game's map layers with the engine's world renderers
/// (<see cref="MapLayers"/>: environment, terrain, water, map objects) and disposes the registrations when the mod set is
/// unloaded. The renderer's globals, camera actions and shared shaders are the engine's; the map view mode
/// (<see cref="MapViewMode"/>) is declared by its attribute.
/// </summary>
public sealed class RendererMod : IClientMod
{
    readonly List<IDisposable> registrations = new();

    public void OnLoad(ModContext ctx)
    {
        registrations.Add(MapLayers.Register("core.game.environment", 100, () => new MapEnvironmentLayer()));
        registrations.Add(MapLayers.Register("core.game.terrain", 200, () => new Terrain.TerrainLayer()));
        registrations.Add(MapLayers.Register("core.game.water", 300, () => new WaterLayer()));
        registrations.Add(MapLayers.Register("core.game.objects", 400, () => new Objects.ObjectLayer()));
    }

    public void OnUnload(ModContext ctx)
    {
        foreach (var r in registrations) r.Dispose();
        registrations.Clear();
    }
}
