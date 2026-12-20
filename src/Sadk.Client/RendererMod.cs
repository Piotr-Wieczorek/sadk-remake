using Godot;
using Sadk.Engine.Mods;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's client entry point: registers core.game's map layers with the engine's world renderers
/// (<see cref="MapLayers"/>: the fog of war, environment, terrain, the ground's occlusion, water, map objects, territory borders, particles, buildings, characters, goods, the build overlay;
/// they find one another through the services they offer, <see cref="MapServices"/>), its
/// render globals, the original's character families (<see cref="Characters.CharacterFamilies"/>), the rich tips
/// (<see cref="Selection.RichTips"/>), the HUD widgets (<see cref="Hud.BaseHudWidgets"/>) and the game screen's input actions (<see cref="CurrentMatch.Actions"/>,
/// <see cref="BuildMode.BuildController.Actions"/>). The registry entries are core.game's by registration and go with the
/// mod set; the render globals and input actions it declares it hands to its context, which takes them back then. The renderer's globals, camera actions and shared shaders are the engine's; the map view mode
/// (<see cref="MapViewMode"/>) and the galleries are declared by their attributes.
/// </summary>
public sealed class RendererMod : IClientMod
{
    public void OnLoad(ModContext ctx)
    {
        // core.game's user settings (the options of the original's panel that belong to this game, the remake's own), declared by
        // their attributes on CoreGameSettings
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
        RegisterEntries(ctx.Registrar);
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

    /// <summary>
    /// core.game's entries of the open registries (mods.md §14.5), as its client entry point registers them when the mod set
    /// loads: the map's layers, the match's parts, the character families, the rich tips, the info boxes, the actions, the
    /// HUD's widgets, the message kinds, the map scripts' interface handlers, the hover tips' sources and the placement classes'
    /// looks. A tool or a test that loads no client mod set registers them so, for an owner of its choice.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public static void RegisterEntries(Registrar to)
    {
        // the fog of war first: the layers after it read the exploration it took from the frame's changes
        to.Register(MapLayers.Registry, "core.game.fogofwar", () => new FogOfWar.FogOfWarLayer(), 50);
        to.Register(MapLayers.Registry, "core.game.environment", () => new MapEnvironmentLayer(), 100);
        // the map's weather around the camera, after the environment that blends it (renderer.md §11.3)
        to.Register(MapLayers.Registry, "core.game.weather", () => new Weather.WeatherLayer(), 110);
        to.Register(MapLayers.Registry, "core.game.terrain", () => new Terrain.TerrainLayer(), 200);
        // after the terrain, which sets the surface it bakes; before the objects and buildings, which report their occluders
        to.Register(MapLayers.Registry, "core.game.occlusion", () => new Terrain.GroundOcclusionLayer(), 210);
        to.Register(MapLayers.Registry, "core.game.water", () => new WaterLayer(), 300);
        to.Register(MapLayers.Registry, "core.game.objects", () => new Objects.ObjectLayer(), 400);
        // the plots' cover before the streets cut off by it; the plots claim it as their layers lay them
        to.Register(MapLayers.Registry, "core.game.plotcover", () => new Buildings.PlotCoverLayer(), 440);
        to.Register(MapLayers.Registry, "core.game.streets", () => new Streets.StreetLayer(), 450);
        to.Register(MapLayers.Registry, "core.game.borders", () => new Borders.BorderLayer(), 460);
        // the particles before their owners: the buildings start fires as they are added
        to.Register(MapLayers.Registry, "core.game.particles", () => new Particles.ParticleLayer(), 480);
        to.Register(MapLayers.Registry, "core.game.buildings", () => new Buildings.BuildingLayer(), 500);
        to.Register(MapLayers.Registry, "core.game.characters", () => new Characters.CharacterLayer(), 600);
        Characters.CharacterLibrary.RegisterOriginalFamilies(to);
        // the goods after the characters: carried goods read this frame's bones (renderer.md §14)
        to.Register(MapLayers.Registry, "core.game.items", () => new Goods.ItemLayer(), 650);
        to.Register(MapLayers.Registry, "core.game.buildoverlay", () => new BuildMode.BuildOverlayLayer(), 700);
        // the rich tips (TooltipCache S 0062bfd0), reading the running match
        Selection.RichTips.Register(to);
        // the selection's info boxes and actions by name (mods.md §14.3)
        Selection.OriginalInfoBoxes.Register(to);
        Selection.GameActions.Register(to);
        // the game screen's HUD widgets by their layout elements (Game::SetupHud S 005ed700)
        Hud.BaseHudWidgets.Register(to);
        // the match's parts (the feeds, the audio, the session, the build mode, the HUD, the end of the game, the map's day and
        // weather, …) in the order the match installs them
        BaseMatchParts.Register(to);
        Hud.GameMenu.Register(to);
        Hud.TypedCommands.Register(to);
        // the message list's kinds of messages (Messages::SetupSlot S 005f75a0)
        Messages.MessageKinds.Register(to);
        // the match camera's modes by name (Camera::Update S 00787530)
        Camera.CameraModes.Register(to);
        // the map scripts' requests to the interface by function (menu.*)
        ScriptUiHandlers.Register(to);
        // the world hover tooltip's sources in the original's order (UpdateWorldHoverTooltip S 005ef740)
        Selection.HoverTips.Register(to);
        // the presentation of the placement classes: tabs, icons, lifts, dust (the original's tests of the size mask's bits)
        BuildMode.PlotLooks.Register(to);
        RegisterWidgetKinds(to);
    }

    /// <summary>
    /// core.game's widget kinds of every layout (<see cref="UiWidgetKinds"/>): its screens' own widgets. The avatars are the
    /// match's (<see cref="Avatars.AvatarView.Register"/>, in its scope).
    /// </summary>
    static void RegisterWidgetKinds(Registrar to)
    {
        // the options' key binding rows (the remake's own controltype)
        to.Register(UiWidgetKinds.Registry, Options.KeyBindingBox.Kind, () => new Options.KeyBindingBox());
        // the temple box's sacrifice buttons (nMenu::SacrificeButton)
        to.Register(UiWidgetKinds.Registry, Selection.UiSacrificeButton.Kind, () => new Selection.UiSacrificeButton());
        // the info maps' clock (nMenu::ClockSymbol, templates.xml clock)
        to.Register(UiWidgetKinds.Registry, InfoMaps.UiClockSymbol.Kind, () => new InfoMaps.UiClockSymbol());
        // the HUD's chat (the remake's own controltype of its chat element)
        to.Register(UiWidgetKinds.Registry, Hud.ChatPanel.Kind, () => new Hud.ChatPanel());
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
