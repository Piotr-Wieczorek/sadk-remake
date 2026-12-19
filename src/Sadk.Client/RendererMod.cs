using Godot;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's client entry point: registers core.game's map layers with the engine's world renderers
/// (<see cref="MapLayers"/>: the fog of war, environment, terrain, the ground's occlusion, water, map objects, territory borders, particles, buildings, characters, goods, the build overlay;
/// they find one another through the services they offer, <see cref="MapServices"/>), its
/// render globals, the original's character families (<see cref="Characters.CharacterFamilies"/>), the rich tips
/// (<see cref="Selection.RichTips"/>), the HUD widgets (<see cref="Hud.BaseHudWidgets"/>) and the game screen's input actions (<see cref="CurrentMatch.Actions"/>,
/// <see cref="BuildMode.BuildController.Actions"/>), and hands every registration to its context, which disposes them when
/// the mod set is unloaded. The renderer's globals, camera actions and shared shaders are the engine's; the map view mode
/// (<see cref="MapViewMode"/>) and the galleries are declared by their attributes.
/// </summary>
public sealed class RendererMod : IClientMod
{
    public void OnLoad(ModContext ctx)
    {
        // core.game's user settings (the options of the original's panel that belong to this game, the remake's own)
        ctx.AddSettingsStage(new CoreGameSettings());
        CoreGameSettings.Current = ctx.Settings;
        // the terrain's own globals (its levels of detail, renderer.md §10.3), before any terrain shader is compiled
        Global(ctx, Terrain.TerrainLayer.EyeGlobal, RenderingServer.GlobalShaderParameterType.Vec2, Vector2.Zero);
        Global(ctx, Terrain.TerrainLayer.MorphGlobal, RenderingServer.GlobalShaderParameterType.Bool, false);
        Global(ctx, Terrain.TerrainLayer.DebugGlobal, RenderingServer.GlobalShaderParameterType.Bool, false);
        Global(ctx, Terrain.TerrainLayer.NormalsGlobal, RenderingServer.GlobalShaderParameterType.Sampler2Darray, default(Variant));
        Global(ctx, Terrain.TerrainLayer.NormalRectGlobal, RenderingServer.GlobalShaderParameterType.Vec4, new Vector4(0, 0, 1, 1));
        Global(ctx, Terrain.TerrainLayer.NormalTilesGlobal, RenderingServer.GlobalShaderParameterType.Ivec4, new Vector4I(1, 1, 1, 1));
        Global(ctx, Terrain.TerrainLayer.NormalOnGlobal, RenderingServer.GlobalShaderParameterType.Bool, false);
        Global(ctx, Terrain.TerrainLayer.FineLevelsGlobal, RenderingServer.GlobalShaderParameterType.Int, 0);
        Global(ctx, Terrain.TerrainLayer.ParallaxGlobal, RenderingServer.GlobalShaderParameterType.Bool, false);
        // the blocks' drawn levels, which the layers laid on the ground follow (Terrain.GroundLevels)
        Global(ctx, Terrain.TerrainLayer.LevelsGlobal, RenderingServer.GlobalShaderParameterType.Sampler2Darray, default(Variant));
        Global(ctx, Terrain.TerrainLayer.LevelTilesGlobal, RenderingServer.GlobalShaderParameterType.Ivec4, new Vector4I(1, 1, 1, 1));
        Global(ctx, Terrain.TerrainLayer.LevelsOnGlobal, RenderingServer.GlobalShaderParameterType.Bool, false);
        // the chain of levels, for a mesh that finds the drawn level's height itself (shaders/terrain/drawn.gdshaderinc)
        Global(ctx, Terrain.TerrainLayer.ChainGlobal, RenderingServer.GlobalShaderParameterType.Ivec4, Vector4I.Zero);
        // the ground's baked ambient occlusion (renderer.md §25 item 1), read by the ground's and the map objects' shaders
        Global(ctx, Terrain.GroundOcclusionLayer.TextureGlobal, RenderingServer.GlobalShaderParameterType.Sampler2Darray, default(Variant));
        Global(ctx, Terrain.GroundOcclusionLayer.TilesGlobal, RenderingServer.GlobalShaderParameterType.Ivec4, new Vector4I(1, 1, 1, 1));
        Global(ctx, Terrain.GroundOcclusionLayer.MappingGlobal, RenderingServer.GlobalShaderParameterType.Vec4, new Vector4(0, 0, 0, 0));
        Global(ctx, Terrain.GroundOcclusionLayer.StrengthGlobal, RenderingServer.GlobalShaderParameterType.Float, 0f);
        // the map objects' fade near the camera (ObjectLayer.NearFade), read by every map object shader
        Global(ctx, Objects.ObjectLayer.NearFadeGlobal, RenderingServer.GlobalShaderParameterType.Float, 0f);
        // the band over which the map objects give way to their far pictures (renderer.md §12 "Impostors")
        foreach (var (name, type, value) in Objects.ObjectImpostors.Globals) Global(ctx, name, type, value);
        // the ground the house decals cover (renderer.md §8.2), read by the streets' shader
        Global(ctx, Buildings.PlotCoverLayer.TextureGlobal, RenderingServer.GlobalShaderParameterType.Sampler2Darray, default(Variant));
        Global(ctx, Buildings.PlotCoverLayer.TilesGlobal, RenderingServer.GlobalShaderParameterType.Ivec4, new Vector4I(1, 1, 1, 1));
        Global(ctx, Buildings.PlotCoverLayer.MappingGlobal, RenderingServer.GlobalShaderParameterType.Vec4, new Vector4(0, 0, 0, 0));
        Global(ctx, Buildings.PlotCoverLayer.OnGlobal, RenderingServer.GlobalShaderParameterType.Bool, false);
        // the player colour table of the characters' shaders (renderer.md §7.3, §9)
        Global(ctx, Characters.CharacterLayer.PlayerColoursGlobal, RenderingServer.GlobalShaderParameterType.Sampler2D, default(Variant));
        // the terrain on the graphics processor (renderer.md §10.6): the map's data, the pattern table, the picture arrays
        foreach (var (name, type, value) in Terrain.TerrainGpu.Globals) Global(ctx, name, type, value);
        // the fog of war's textures and switch (renderer.md §4.5), read by every world shader through fow/fow.gdshaderinc
        foreach (var (name, type, value) in FogOfWar.FogOfWarLayer.Globals) Global(ctx, name, type, value);
        // the map's and its zones' water colour (renderer.md §11.3), read by the water's shaders (shaders/water/tint.gdshaderinc)
        foreach (var (name, type, value) in MapEnvironmentLayer.Globals) Global(ctx, name, type, value);
        // the selection markers, which the ground's shaders draw (shaders/overlay/markers.gdshaderinc)
        foreach (var (name, type, value) in Selection.SelectionRing.Globals) Global(ctx, name, type, value);
        // the fog of war first: the layers after it read the exploration it took from the frame's changes
        ctx.Own(MapLayers.Register("core.game.fogofwar", 50, () => new FogOfWar.FogOfWarLayer()));
        ctx.Own(MapLayers.Register("core.game.environment", 100, () => new MapEnvironmentLayer()));
        // the map's weather around the camera, after the environment that blends it (renderer.md §11.3)
        ctx.Own(MapLayers.Register("core.game.weather", 110, () => new Weather.WeatherLayer()));
        // the match's clock and weather seed for the map's day and weather
        ctx.Own(MatchParts.Register(MatchEnvironment.PartName, 0, MatchEnvironment.Install));
        ctx.Own(MapLayers.Register("core.game.terrain", 200, () => new Terrain.TerrainLayer()));
        // after the terrain, which sets the surface it bakes; before the objects and buildings, which report their occluders
        ctx.Own(MapLayers.Register("core.game.occlusion", 210, () => new Terrain.GroundOcclusionLayer()));
        ctx.Own(MapLayers.Register("core.game.water", 300, () => new WaterLayer()));
        ctx.Own(MapLayers.Register("core.game.objects", 400, () => new Objects.ObjectLayer()));
        // the plots' cover before the streets cut off by it; the plots claim it as their layers lay them
        ctx.Own(MapLayers.Register("core.game.plotcover", 440, () => new Buildings.PlotCoverLayer()));
        ctx.Own(MapLayers.Register("core.game.streets", 450, () => new Streets.StreetLayer()));
        ctx.Own(MapLayers.Register("core.game.borders", 460, () => new Borders.BorderLayer()));
        // the particles before their owners: the buildings start fires as they are added
        ctx.Own(MapLayers.Register("core.game.particles", 480, () => new Particles.ParticleLayer()));
        ctx.Own(MapLayers.Register("core.game.buildings", 500, () => new Buildings.BuildingLayer()));
        ctx.Own(MapLayers.Register("core.game.characters", 600, () => new Characters.CharacterLayer()));
        ctx.OwnAll(Characters.CharacterLibrary.RegisterOriginalFamilies());
        // the goods after the characters: carried goods read this frame's bones (renderer.md §14)
        ctx.Own(MapLayers.Register("core.game.items", 650, () => new Goods.ItemLayer()));
        ctx.Own(MapLayers.Register("core.game.buildoverlay", 700, () => new BuildMode.BuildOverlayLayer()));
        // the rich tips (TooltipCache S 0062bfd0), reading the running match
        ctx.OwnAll(Selection.RichTips.Register());
        // the selection's info boxes and actions by name (mods.md §14.3)
        ctx.OwnAll(Selection.OriginalInfoBoxes.Register());
        ctx.OwnAll(Selection.GameActions.Register());
        // the game screen's HUD widgets by their layout elements (Game::SetupHud S 005ed700)
        ctx.OwnAll(Hud.BaseHudWidgets.Register());
        // the game screen's keys (pause, speed, info map, build menu), rebindable in settings.xml
        ctx.Own(CurrentMatch.DeclareActions());
        ctx.Own(CurrentMatch.DeclareActions(BuildMode.BuildController.Actions));
        ctx.Own(CurrentMatch.DeclareActions(Panels.IngameSettingsPanel.Actions));
        ctx.Own(CurrentMatch.DeclareActions(Hud.HudFrame.Actions));
        ctx.Own(CurrentMatch.DeclareActions(Hud.TutorialPanel.Actions));
        ctx.Own(CurrentMatch.DeclareActions(CurrentMatch.SaveActions));
        // the original's match camera's keys (camera-input-cutscenes.md §3.9)
        ctx.Own(CurrentMatch.DeclareActions(Camera.MatchCamera.Actions));
    }

    static void Global(ModContext ctx, string name, RenderingServer.GlobalShaderParameterType type, Variant value) =>
        ctx.Own(RenderGlobals.Declare(name, type, value));

    public void OnUnload(ModContext ctx)
    {
        // part of the engine since 2026-10-22: the assembly stays loaded across mod-set changes, so its static state is
        // reset here rather than by an unloaded load context (the registrations go with the context, after this)
        CoreGameSettings.Current = null;
        Terrain.TerrainLayer.DebugLevels = false;
        Terrain.TerrainLayer.DebugSelectionPoint = null;
    }
}
