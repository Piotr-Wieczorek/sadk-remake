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
/// mod set, the render globals among them (<see cref="RegisterGlobals"/>); the input actions it declares it hands to its context,
/// which takes them back then. The renderer's own globals, camera actions and shared shaders are the engine's; the map view mode
/// (<see cref="MapViewMode"/>) and the galleries are declared by their attributes.
/// </summary>
public sealed class RendererMod : IClientMod
{
    public void OnLoad(ModContext ctx)
    {
        // core.game's user settings (the options of the original's panel that belong to this game, the remake's own), declared by
        // their attributes on CoreGameSettings
        CoreGameSettings.Current = ctx.Settings;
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
    /// loads: the shader globals, the map's layers, the match's parts, the character families, the rich tips, the info boxes,
    /// the actions, the HUD's widgets, the message kinds, the map scripts' interface handlers, the hover tips' sources and the
    /// placement classes' looks. A tool or a test that loads no client mod set registers them so, for an owner of its choice.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public static void RegisterEntries(Registrar to)
    {
        RegisterGlobals(to);
        RegisterLayers(to);
        Characters.CharacterLibrary.RegisterOriginalFamilies(to);
        Clips.ClipEventKinds.Register(to);
        // the rich tips (TooltipCache S 0062bfd0), reading the running match
        Selection.RichTips.Register(to);
        // the selection's info boxes and actions by name (mods.md §14.3)
        Selection.OriginalInfoBoxes.Register(to);
        Selection.ComponentRows.Register(to);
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
        // the minimap's parts in the order MiniMap::Render S 005f49e0 and RenderSymbols S 005f5bb0 draw them
        Minimap.MinimapContributors.Register(to);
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
    /// core.game's shader globals (<see cref="RenderGlobals.Registry"/>, renderer.md §7.3), each layer's list with the values
    /// they have before a map sets them: declared while the set loads, before any of a map's shaders is compiled.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public static void RegisterGlobals(Registrar to)
    {
        // the terrain's own (its levels of detail, renderer.md §10.3; the blocks' drawn levels; the chain of levels)
        RenderGlobals.Register(to, Terrain.TerrainLayer.Globals);
        // the ground's baked ambient occlusion (renderer.md §25 item 1), read by the ground's and the map objects' shaders
        RenderGlobals.Register(to, Terrain.GroundOcclusionLayer.Globals);
        // the map objects' fade near the camera, and the band over which they give way to their far pictures (renderer.md §12)
        RenderGlobals.Register(to, Objects.ObjectLayer.Globals);
        RenderGlobals.Register(to, Objects.ObjectImpostors.Globals);
        // the ground the house decals cover (renderer.md §8.2), read by the streets' shader
        RenderGlobals.Register(to, Buildings.PlotCoverLayer.Globals);
        // the player colour table of the characters' shaders (renderer.md §7.3, §9)
        RenderGlobals.Register(to, Characters.CharacterLayer.Globals);
        // the terrain on the graphics processor (renderer.md §10.6): the map's data, the pattern table, the picture arrays
        RenderGlobals.Register(to, Terrain.TerrainGpu.Globals);
        // the fog of war's textures and switch (renderer.md §4.5), read by every world shader through fow/fow.gdshaderinc
        RenderGlobals.Register(to, FogOfWar.FogOfWarLayer.Globals);
        // the map's and its zones' water colour (renderer.md §11.3), read by the water's shaders (shaders/water/tint.gdshaderinc)
        RenderGlobals.Register(to, MapEnvironmentLayer.Globals);
        // the selection markers, which the ground's shaders draw (shaders/overlay/markers.gdshaderinc)
        RenderGlobals.Register(to, Selection.SelectionRing.Globals);
    }

    /// <summary>
    /// core.game's map layers (<see cref="MapLayers"/>) at their orders, each with what it has to come after or before as a
    /// constraint of the order (<see cref="RegistryAnchors.Constraints"/>): the order they make is the one their numbers make.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public static void RegisterLayers(Registrar to)
    {
        // the fog of war before the first layer that reads the exploration it takes from the frame's changes (the map objects;
        // the streets, buildings, characters and goods after them)
        to.Register(MapLayers.Registry, MapLayers.Fog, () => new FogOfWar.FogOfWarLayer(), 50, before: MapLayers.Objects);
        to.Register(MapLayers.Registry, MapLayers.Environment, () => new MapEnvironmentLayer(), 100);
        // the map's weather around the camera, after the environment that blends it (renderer.md §11.3)
        to.Register(MapLayers.Registry, MapLayers.Weather, () => new Weather.WeatherLayer(), 110, after: MapLayers.Environment);
        to.Register(MapLayers.Registry, MapLayers.Terrain, () => new Terrain.TerrainLayer(), 200);
        // after the terrain, which sets the surface it bakes; before the objects and buildings, which report their occluders
        to.Register(MapLayers.Registry, MapLayers.Occlusion, () => new Terrain.GroundOcclusionLayer(), 210, after: MapLayers.Terrain, before: MapLayers.Objects);
        to.Register(MapLayers.Registry, MapLayers.Water, () => new WaterLayer(), 300);
        to.Register(MapLayers.Registry, MapLayers.Objects, () => new Objects.ObjectLayer(), 400);
        // the plots' cover before the streets cut off by it; the plots claim it as their layers lay them
        to.Register(MapLayers.Registry, MapLayers.PlotCover, () => new Buildings.PlotCoverLayer(), 440, before: MapLayers.Streets);
        to.Register(MapLayers.Registry, MapLayers.Streets, () => new Streets.StreetLayer(), 450);
        to.Register(MapLayers.Registry, MapLayers.Borders, () => new Borders.BorderLayer(), 460);
        // the particles before their owners: the buildings start fires as they are added
        to.Register(MapLayers.Registry, MapLayers.Particles, () => new Particles.ParticleLayer(), 480, before: MapLayers.Buildings);
        to.Register(MapLayers.Registry, MapLayers.Buildings, () => new Buildings.BuildingLayer(), 500);
        to.Register(MapLayers.Registry, MapLayers.Characters, () => new Characters.CharacterLayer(), 600);
        // the goods after the characters: carried goods read this frame's bones (renderer.md §14)
        to.Register(MapLayers.Registry, MapLayers.Items, () => new Goods.ItemLayer(), 650, after: MapLayers.Characters);
        to.Register(MapLayers.Registry, MapLayers.BuildOverlay, () => new BuildMode.BuildOverlayLayer(), 700);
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

    public void OnUnload(ModContext ctx)
    {
        // part of the engine since 2026-10-22: the assembly stays loaded across mod-set changes, so its static state is
        // reset here rather than by an unloaded load context (the registrations go with the context, after this)
        CoreGameSettings.Current = null;
        Terrain.TerrainLayer.DebugLevels = false;
        Terrain.TerrainLayer.DebugSelectionPoint = null;
    }
}
