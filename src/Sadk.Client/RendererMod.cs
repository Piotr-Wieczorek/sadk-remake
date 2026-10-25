using Godot;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's client entry point: registers core.game's map layers with the engine's world renderers
/// (<see cref="MapLayers"/>: the fog of war, environment, terrain, the ground's occlusion, water, map objects, territory borders, particles, buildings, characters, goods, the build overlay), the
/// original's character families (<see cref="Characters.CharacterFamilies"/>) and the game screen's input actions
/// (<see cref="CurrentMatch.Actions"/>, <see cref="BuildMode.BuildController.Actions"/>), and disposes the registrations when
/// the mod set is unloaded. The renderer's globals, camera actions and shared shaders are the engine's; the map view mode
/// (<see cref="MapViewMode"/>) and the galleries are declared by their attributes.
/// </summary>
public sealed class RendererMod : IClientMod
{
    readonly List<IDisposable> registrations = new();

    public void OnLoad(ModContext ctx)
    {
        // core.game's user settings (the options of the original's panel that belong to this game, the remake's own)
        ctx.AddSettingsStage(new CoreGameSettings());
        CoreGameSettings.Current = ctx.Settings;
        // the terrain's own globals (its levels of detail, renderer.md §10.3), before any terrain shader is compiled
        RenderGlobals.Declare(Terrain.TerrainLayer.EyeGlobal, RenderingServer.GlobalShaderParameterType.Vec2, Vector2.Zero);
        RenderGlobals.Declare(Terrain.TerrainLayer.MorphGlobal, RenderingServer.GlobalShaderParameterType.Bool, false);
        RenderGlobals.Declare(Terrain.TerrainLayer.DebugGlobal, RenderingServer.GlobalShaderParameterType.Bool, false);
        RenderGlobals.Declare(Terrain.TerrainLayer.NormalsGlobal, RenderingServer.GlobalShaderParameterType.Sampler2D, default(Variant));
        RenderGlobals.Declare(Terrain.TerrainLayer.NormalRectGlobal, RenderingServer.GlobalShaderParameterType.Vec4, new Vector4(0, 0, 1, 1));
        RenderGlobals.Declare(Terrain.TerrainLayer.NormalOnGlobal, RenderingServer.GlobalShaderParameterType.Bool, false);
        RenderGlobals.Declare(Terrain.TerrainLayer.FineLevelsGlobal, RenderingServer.GlobalShaderParameterType.Int, 0);
        // what the meshes laid on the terrain read to follow its drawn surface (Terrain.TerrainFollow)
        RenderGlobals.Declare(Terrain.TerrainLayer.LevelsGlobal, RenderingServer.GlobalShaderParameterType.Sampler2D, default(Variant));
        RenderGlobals.Declare(Terrain.TerrainLayer.BlendScalesGlobal, RenderingServer.GlobalShaderParameterType.Sampler2D, default(Variant));
        RenderGlobals.Declare(Terrain.TerrainLayer.MorphStartGlobal, RenderingServer.GlobalShaderParameterType.Vec4, Vector4.Zero);
        RenderGlobals.Declare(Terrain.TerrainLayer.MorphEndGlobal, RenderingServer.GlobalShaderParameterType.Vec4, Vector4.Zero);
        RenderGlobals.Declare(Terrain.TerrainLayer.FollowReachGlobal, RenderingServer.GlobalShaderParameterType.Vec4, Vector4.Zero);
        RenderGlobals.Declare(Terrain.TerrainLayer.FollowLevelsGlobal, RenderingServer.GlobalShaderParameterType.Int, 0);
        // the ground's baked ambient occlusion (renderer.md §25 item 1), read by the ground's and the map objects' shaders
        RenderGlobals.Declare(Terrain.GroundOcclusionLayer.TextureGlobal, RenderingServer.GlobalShaderParameterType.Sampler2D, default(Variant));
        RenderGlobals.Declare(Terrain.GroundOcclusionLayer.MappingGlobal, RenderingServer.GlobalShaderParameterType.Vec4, new Vector4(0, 0, 0, 0));
        RenderGlobals.Declare(Terrain.GroundOcclusionLayer.StrengthGlobal, RenderingServer.GlobalShaderParameterType.Float, 0f);
        // the player colour table of the characters' shaders (renderer.md §7.3, §9)
        RenderGlobals.Declare(Characters.CharacterLayer.PlayerColoursGlobal, RenderingServer.GlobalShaderParameterType.Sampler2D, default(Variant));
        // the fog of war's textures and switch (renderer.md §4.5), read by every world shader through fow/fow.gdshaderinc
        foreach (var (name, type, value) in FogOfWar.FogOfWarLayer.Globals) RenderGlobals.Declare(name, type, value);
        // the fog of war first: the layers after it read the exploration it took from the frame's changes
        registrations.Add(MapLayers.Register("core.game.fogofwar", 50, () => new FogOfWar.FogOfWarLayer()));
        registrations.Add(MapLayers.Register("core.game.environment", 100, () => new MapEnvironmentLayer()));
        registrations.Add(MapLayers.Register("core.game.terrain", 200, () => new Terrain.TerrainLayer()));
        // after the terrain, which sets the surface it bakes; before the objects and buildings, which report their occluders
        registrations.Add(MapLayers.Register("core.game.occlusion", 210, () => new Terrain.GroundOcclusionLayer()));
        registrations.Add(MapLayers.Register("core.game.water", 300, () => new WaterLayer()));
        registrations.Add(MapLayers.Register("core.game.objects", 400, () => new Objects.ObjectLayer()));
        registrations.Add(MapLayers.Register("core.game.streets", 450, () => new Streets.StreetLayer()));
        registrations.Add(MapLayers.Register("core.game.borders", 460, () => new Borders.BorderLayer()));
        // the particles before their owners: the buildings start fires as they are added
        registrations.Add(MapLayers.Register("core.game.particles", 480, () => new Particles.ParticleLayer()));
        registrations.Add(MapLayers.Register("core.game.buildings", 500, () => new Buildings.BuildingLayer()));
        registrations.Add(MapLayers.Register("core.game.characters", 600, () => new Characters.CharacterLayer()));
        registrations.AddRange(Characters.CharacterLibrary.RegisterOriginalFamilies());
        // the goods after the characters: carried goods read this frame's bones (renderer.md §14)
        registrations.Add(MapLayers.Register("core.game.items", 650, () => new Goods.ItemLayer()));
        registrations.Add(MapLayers.Register("core.game.buildoverlay", 700, () => new BuildMode.BuildOverlayLayer()));
        // the game screen's keys (pause, speed, info map, build menu), rebindable in settings.xml
        registrations.Add(CurrentMatch.DeclareActions());
        registrations.Add(CurrentMatch.DeclareActions(BuildMode.BuildController.Actions));
        registrations.Add(CurrentMatch.DeclareActions(Panels.IngameSettingsPanel.Actions));
        registrations.Add(CurrentMatch.DeclareActions(Hud.HudFrame.Actions));
        registrations.Add(CurrentMatch.DeclareActions(CurrentMatch.SaveActions));
        // the original's match camera's keys (camera-input-cutscenes.md §3.9)
        registrations.Add(CurrentMatch.DeclareActions(Camera.MatchCamera.Actions));
    }

    public void OnUnload(ModContext ctx)
    {
        // part of the engine since 2026-10-22: the assembly stays loaded across mod-set changes, so its static state is
        // reset here rather than by an unloaded load context
        CoreGameSettings.Current = null;
        Terrain.TerrainLayer.DebugLevels = false;
        foreach (var r in registrations) r.Dispose();
        registrations.Clear();
        RenderGlobals.Remove(Terrain.TerrainLayer.EyeGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.MorphGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.DebugGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.NormalsGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.NormalRectGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.NormalOnGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.FineLevelsGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.LevelsGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.BlendScalesGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.MorphStartGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.MorphEndGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.FollowReachGlobal);
        RenderGlobals.Remove(Terrain.TerrainLayer.FollowLevelsGlobal);
        RenderGlobals.Remove(Terrain.GroundOcclusionLayer.TextureGlobal);
        RenderGlobals.Remove(Terrain.GroundOcclusionLayer.MappingGlobal);
        RenderGlobals.Remove(Terrain.GroundOcclusionLayer.StrengthGlobal);
        RenderGlobals.Remove(Characters.CharacterLayer.PlayerColoursGlobal);
        foreach (var (name, _, _) in FogOfWar.FogOfWarLayer.Globals) RenderGlobals.Remove(name);
    }
}
