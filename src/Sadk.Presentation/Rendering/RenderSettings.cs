using Sadk.Engine.Settings;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// How every reflective material reflects (docs/remake/renderer.md §8.3): the water, the mirroring terrain patterns,
/// and any material a mod adds. Which shader a material draws with in each mode is data
/// (<see cref="ReflectionVariants"/>).
/// </summary>
public enum ReflectionMode
{
    /// <summary>
    /// No reflections: no mirror view; every reflective material takes its no-mirror path (the original's branch for
    /// hardware without a reflection target).
    /// </summary>
    Off,

    /// <summary>
    /// The remake's screen-space reflection: no mirror view; reflective materials march the reflected ray through the
    /// picture and depth drawn so far.
    /// </summary>
    ScreenSpace,

    /// <summary>
    /// The original's planar mirror: a second camera mirrored about the water plane, drawn while a material that reads it
    /// is in view (the default).
    /// </summary>
    Planar,
}

/// <summary>
/// How the fog relates to the camera's distance (renderer.md §11.1).
/// </summary>
public enum FogMode
{
    /// <summary>
    /// The world's distances up to the renderer's reference eye distance (a match map: the original's farthest, 84 units),
    /// scaled with the eye distance beyond.
    /// </summary>
    Dynamic,

    /// <summary>
    /// The world's distances at every zoom (the original's behaviour; a far view sees only fog).
    /// </summary>
    Fixed,

    /// <summary>
    /// No fog.
    /// </summary>
    Off,
}

/// <summary>
/// How the fog grows between its start and its end (renderer.md §11.1).
/// </summary>
public enum FogCurve
{
    /// <summary>
    /// Softly at both ends, on the distance from the eye: Godot's own depth fog (<c>smoothstep</c>); the refined look and
    /// the default.
    /// </summary>
    Smooth,

    /// <summary>
    /// In a straight line on the view depth: the original's Direct3D table fog (<c>D3DFOG_LINEAR</c>).
    /// </summary>
    Linear,
}

/// <summary>
/// The terrain's shape and density near the camera (renderer.md §10.2, §10.3; the maintainer's ladder of 2026-10-15). A
/// fine triangle splits evenly only into k × k triangles, so the steps are 1, 4, 9 and 16 times the original's.
/// </summary>
public enum TerrainDetail
{
    /// <summary>
    /// The original: flat triangles of the fine grid near the camera, its two coarser levels by distance, switched hard.
    /// </summary>
    Faithful,

    /// <summary>
    /// The original's density (k = 1) on the smooth surface, its light from the baked normals, the levels blended into
    /// each other instead of switched (the default: the maintainer's choice of 2026-10-16, since the finer levels change
    /// the picture little at the game's distances).
    /// </summary>
    Low,

    /// <summary>
    /// Four times the original's triangles near the camera (k = 2), on the smooth surface.
    /// </summary>
    Moderate,

    /// <summary>
    /// Nine times the original's triangles near the camera (k = 3).
    /// </summary>
    High,

    /// <summary>
    /// Sixteen times the original's triangles near the camera (k = 4).
    /// </summary>
    VeryHigh,
}

/// <summary>
/// How the terrain chooses a block's level of detail (renderer.md §10.3): <c>&lt;Terrain lod&gt;</c> in settings.xml.
/// </summary>
public enum TerrainLodMode
{
    /// <summary>
    /// By distance alone, the original's bands (rendering.md §3.3): a tall, narrow formation loses its height where its
    /// block turns coarser. The default.
    /// </summary>
    Distance,

    /// <summary>
    /// Each block's bands reach as far as its coarser level would take away more than a few pixels of height, so rocks keep
    /// their shape at every distance (the remake's own; more triangles where the ground is rugged).
    /// </summary>
    Shape,
}

/// <summary>
/// The ground's baked ambient occlusion (renderer.md §25 item 1; the remake's own, the original has none):
/// <c>&lt;Terrain occlusion&gt;</c> in settings.xml.
/// </summary>
public enum GroundOcclusionLevel
{
    /// <summary>
    /// None: the original's light (the default).
    /// </summary>
    Off,

    /// <summary>
    /// Valleys, creases and the foot of slopes darker, baked from the heights.
    /// </summary>
    Terrain,

    /// <summary>
    /// The terrain's occlusion and around the map objects and buildings the ground they hide from the sky.
    /// </summary>
    Objects,
}

/// <summary>
/// How much of the terrain's built level meshes is kept on the CPU for the next rebuild (renderer.md §10.4):
/// <c>&lt;Terrain cache&gt;</c> in settings.xml. Each stage is a memory budget for the original's levels (the fine grid and
/// coarser), kept least recently used first out; the levels finer than the fine grid (the refined settings' near levels) are
/// kept as before at every stage. A kept level is dropped as soon as its block's ground changes.
/// </summary>
public enum TerrainCacheStage
{
    /// <summary>
    /// None of the original's levels is kept: every rebuild of a region builds each of its blocks again (the remake's former
    /// behaviour, the least memory).
    /// </summary>
    Off,

    /// <summary>
    /// A small budget: about the blocks around the camera whose regions rebuild while it moves.
    /// </summary>
    Low,

    /// <summary>
    /// About the drawn level of every block of a large map: everything a camera moving around a spot reuses. The default (it
    /// takes most of the rebuilds' garbage away for a few tens of megabytes).
    /// </summary>
    Medium,

    /// <summary>
    /// Every level of every block of the largest shipped maps.
    /// </summary>
    High,
}

/// <summary>
/// When a crossing of streets (a flag node) is drawn paved (renderer.md §15.1): <c>&lt;Streets crossings&gt;</c> in
/// settings.xml. Presentation only.
/// </summary>
public enum StreetCrossingMode
{
    /// <summary>
    /// The original's: a crossing turns paved only when one of its streets is upgraded while it exists
    /// (<c>StreetSet::PromoteStreetToKind1</c> S 0067f1a0, S 006c39f0); one made by an upgraded street stays plain, because
    /// <c>StreetSet::AttachFlagNodes</c> S 0069eeb0 registers a new node before any street is attached
    /// (<c>RegisterCrossing</c> S 006c3160 asks <c>HasUpgradedStreet</c> of an empty node). So after a load (whose
    /// <c>PostLoad</c> adds every street again) and where a flag splits a paved street, the crossings of paved streets are
    /// plain. The default.
    /// </summary>
    Original,

    /// <summary>
    /// A crossing is paved as soon as one of its streets is, also one made by an upgraded street (the remake's own).
    /// </summary>
    Paved,
}

/// <summary>
/// How a ground decal (a building's or a harbour place's plot) is cut along the terrain's triangles (renderer.md §13;
/// <c>GroundDecalMesh::Build</c> S 006da2a0): <c>&lt;Decals clip&gt;</c> in settings.xml. Presentation only.
/// </summary>
public enum DecalClipMode
{
    /// <summary>
    /// The original's: each terrain triangle cuts the decal with planes through its edges that lean along the terrain's packed
    /// vertex normals (<c>TriangleListNode::BuildEdgePlanes</c> S 006ed590). On slopes the pieces of neighbouring triangles leave
    /// notches and holes and dip under the ground, as in the original. The default.
    /// </summary>
    Original,

    /// <summary>
    /// The edge planes stand upright (their leaning normals replaced by (0, 1, 0)): every piece lies inside its terrain
    /// triangle, so the pieces tile the decal exactly and lie 0.01 above the ground (the remake's own).
    /// </summary>
    Vertical,
}

/// <summary>
/// How the building layer switches the LOD parts (renderer.md §13, §19): <c>&lt;Buildings lod&gt;</c> in settings.xml.
/// </summary>
public enum BuildingLodMode
{
    /// <summary>
    /// Part 0 at every distance: the original at its top quality preset (<c>objectDetails</c> 1). The default.
    /// </summary>
    Part0,

    /// <summary>
    /// The original's switch by distance at the quality preset of <c>BuildingLayer.ObjectDetails</c> (0 for the
    /// lowest preset), hard as the original's.
    /// </summary>
    ByDistance,

    /// <summary>
    /// The same with the hysteresis of <c>visuals/buildings.xml &lt;Lod margin&gt;</c> (the refined look).
    /// </summary>
    ByDistanceSmooth,

    /// <summary>
    /// The last LOD part at every distance, for comparing it with part 0 (a debug view).
    /// </summary>
    LastPart,
}

/// <summary>
/// Which meshes characters draw at a distance (renderer.md §9).
/// </summary>
public enum CharacterLodMode
{
    /// <summary>
    /// The original's: the meshes of the character's set (<c>mesh</c> .. <c>mesh3</c>), automatic decimations with fixed
    /// budgets.
    /// </summary>
    Original,

    /// <summary>
    /// Godot's levels of the first mesh, at the triangle counts nearest to the original's (same distances).
    /// </summary>
    Refined,
}

/// <summary>
/// How much the particle effects draw (renderer.md §16, §19): <c>&lt;Particles detail&gt;</c> in settings.xml. Every level
/// keeps core.game's caps of <c>visuals/particles.xml</c> (live emitters per effect, particles in all).
/// </summary>
public enum ParticleDetail
{
    /// <summary>
    /// No particle effects.
    /// </summary>
    Off,

    /// <summary>
    /// Half of each effect's particles, spread over its pool so it keeps its timing; for weak integrated graphics.
    /// </summary>
    Low,

    /// <summary>
    /// Every particle of the effect files, as the original draws them. The default.
    /// </summary>
    Faithful,
}

/// <summary>
/// Which sky is drawn (renderer.md §11).
/// </summary>
public enum SkyStyle
{
    /// <summary>
    /// The remake's cloud layer reaching the horizon (the default).
    /// </summary>
    Clouds,

    /// <summary>
    /// The original's 633-unit dome over the camera.
    /// </summary>
    Original,
}

/// <summary>
/// How the sun's shadow map is split along the view (Godot's directional shadow modes).
/// </summary>
public enum ShadowSplits
{
    /// <summary>
    /// One map over the whole range (the original's single map).
    /// </summary>
    None,

    /// <summary>
    /// Two cascades (the default).
    /// </summary>
    Two,

    /// <summary>
    /// Four cascades.
    /// </summary>
    Four,
}

/// <summary>
/// The filtering of shadow edges (Godot's soft shadow filter quality; the softer ones cost more taps).
/// </summary>
public enum ShadowFilter
{
    /// <summary>
    /// One tap, hard edges (the default; the original's 2 × 2 taps come closest to it).
    /// </summary>
    Hard,

    SoftVeryLow,
    SoftLow,
    SoftMedium,
    SoftHigh,
    SoftUltra,
}

/// <summary>
/// Multisample anti-aliasing of the 3D views.
/// </summary>
public enum MsaaLevel
{
    Off,
    X2,
    X4,
    X8,
}

/// <summary>
/// The water's look (<see cref="RenderSettings.WaterLook"/>).
/// </summary>
public enum WaterStyle
{
    /// <summary>
    /// The original's water.
    /// </summary>
    Original,

    /// <summary>
    /// The remake's own: colour by depth, a Fresnel reflection, foam along the shore.
    /// </summary>
    Refined,
}

/// <summary>
/// Screen-space anti-aliasing after the picture is drawn.
/// </summary>
public enum ScreenSpaceAA
{
    Off,
    Fxaa,
    Smaa,
}

/// <summary>
/// How a 3D view drawn at another resolution than the window's is scaled to it (<see cref="RenderSettings.RenderScale"/>).
/// </summary>
public enum Upscaler
{
    Bilinear,

    /// <summary>
    /// AMD FidelityFX Super Resolution 1.0.
    /// </summary>
    Fsr,

    /// <summary>
    /// AMD FidelityFX Super Resolution 2.2 (temporal; at render scale 1 an anti-aliasing of its own).
    /// </summary>
    Fsr2,
}

/// <summary>
/// The world renderers' switches and their defaults (renderer.md §19): the choices are the faithful look's where the
/// original has one; the numbers (reflection size, range and rate, shadow map, range and filter, region size, anisotropy,
/// ambient occlusion, depth of field) are the remake's own settings, not values of the original. The run has one object,
/// <see cref="Current"/>, kept in the game folder's <c>settings.xml</c> as <c>&lt;Graphics&gt;</c> (the game binds it at the
/// start); every world renderer reads it and every control that changes it writes into it. Changing a value and calling
/// <see cref="SettingsSection.NotifyChanged"/> applies it at once: globals and node properties directly, what shapes
/// meshes or batches (<see cref="RegionBlocks"/>, <see cref="BlendedFoliage"/>) by building the shown world's layers again.
/// <para>
/// Several of the quality settings exist only on the Forward+ renderer (screen-space reflections are the remake's own
/// shader and run everywhere; SSAO, depth of field, TAA, SMAA, FSR, shadow softness are Godot's and do nothing on the
/// Compatibility renderer).
/// </para>
/// </summary>
[SettingsSection("Graphics", "!engine.graphics")]
public sealed class RenderSettings : SettingsSection
{
    /// <summary>
    /// The run's settings: the one object the game keeps in <c>settings.xml</c> and every view that draws a world uses
    /// (<see cref="RenderContext.Settings"/>). A renderer may be given another object (a preview with settings of its own).
    /// </summary>
    public static RenderSettings Current { get; } = new();

    // ── reflections ──

    /// <summary>
    /// How every reflective material reflects; planar by default.
    /// </summary>
    [Setting("Reflections", "mode")]
    public ReflectionMode Reflections { get; set; } = ReflectionMode.Planar;

    /// <summary>
    /// Scales the water's <c>reflectionFactor</c> (1 = the original's).
    /// </summary>
    [Setting("Reflections", "strength", Min = 0, Max = 2, Step = 0.05)]
    public float ReflectionStrength { get; set; } = 1;

    // ── water ──

    /// <summary>
    /// The water's look: the original's, or the remake's refined water (colour by depth, a Fresnel reflection, foam along
    /// the shore; the <c>&lt;Look&gt;</c> of that name in <c>shaders/water/water.xml</c>).
    /// </summary>
    [Setting("Water", "look")]
    public WaterStyle WaterLook { get; set; } = WaterStyle.Original;

    /// <summary>
    /// The mirror picture's size relative to the screen.
    /// </summary>
    [Setting("Reflections", "resolution", Min = 0.25, Max = 1, Step = 0.05)]
    public float ReflectionScale { get; set; } = 0.5f;

    /// <summary>
    /// The mirror camera's far plane, in world units; it never reaches beyond the fog.
    /// </summary>
    [Setting("Reflections", "range", Min = 100, Max = 3000, Step = 50)]
    public float ReflectionRange { get; set; } = 1000;

    /// <summary>
    /// The mirror picture is drawn every n-th frame.
    /// </summary>
    [Setting("Reflections", "rate", Min = 1, Max = 4, Choices = new[] { 1, 2, 3, 4 })]
    public int ReflectionRate { get; set; } = 1;

    /// <summary>
    /// Whether map objects appear in the mirror.
    /// </summary>
    [Setting("Reflections", "objects")]
    public bool ReflectObjects { get; set; } = true;

    /// <summary>
    /// Whether the mirror view draws shadows (a second shadow map).
    /// </summary>
    [Setting("Reflections", "shadows")]
    public bool ReflectionShadows { get; set; }

    /// <summary>
    /// Whether the mirror view is fogged: the original fogs the reflected scene over the mirrored path's length (which
    /// includes twice the camera's height), and the water in front of it again (sadk-resurrected docs/sim/rendering.md
    /// §3.13); off, the reflection is fogged only as the water that shows it.
    /// </summary>
    [Setting("Reflections", "fog")]
    public bool ReflectionFog { get; set; } = true;

    /// <summary>
    /// The depth below which the mirror lookups' 1 / depth offsets (the water's wave noise, the bump of mirroring terrain)
    /// stop growing, in world units (global <c>sadk_mirror_min_depth</c>). The remake's own setting: 0 is the original,
    /// which adds the offsets before the projective divide and so smears the picture's edge right in front of the camera.
    /// </summary>
    [Setting("Reflections", "minDepth", Min = 0, Max = 100, Step = 1)]
    public float MirrorMinDepth { get; set; } = 20;

    /// <summary>
    /// The original's reflection detail level 0..4 (<c>Scene +0x1c</c>: <c>trunc(mirrorStrength · 4 + 0.5)</c> of its option
    /// <c>cMirrorStrength</c>, <c>Scene::UpdateDetailFlagsAndTime</c> S 0067f6b0): what the mirror draws besides the sky: from 1 the
    /// terrain, from 2 the buildings, from 3 the characters, at 4 everything (map objects, particles and the rest). 4 (the top
    /// preset) by default. <see cref="ReflectObjects"/> can still take every object out.
    /// </summary>
    [Setting("Reflections", "detail", Min = 0, Max = 4, Choices = new[] { 0, 1, 2, 3, 4 })]
    public int ReflectionDetail { get; set; } = 4;

    /// <summary>
    /// The original's mirror quality 0..1 (<c>S2CG::Settings +0x34</c>, its option <c>cMirrorQuality</c>; 1 at the top preset): the
    /// original draws the mirror into a target <c>128 &lt;&lt; trunc(q · 4)</c> pixels wide and half as high
    /// (<c>WorldRenderer::SetReflectionQuality</c> S 006a64c0), and none at 0 (<c>Settings +0x30</c> = q &gt; 0, S 00695a30). The
    /// remake's mirror keeps the screen's shape (<see cref="ReflectionScale"/>); this value limits its width to the original's. The
    /// options panel gives 0.25 at least (<c>fraction · 0.75 + 0.25</c>); the original's no-mirror case is <see cref="ReflectionMode.Off"/>.
    /// </summary>
    [Setting("Reflections", "quality", Min = 0.25, Max = 1)]
    public float MirrorQuality { get; set; } = 1;

    // ── world ──

    /// <summary>
    /// The fog's relation to the zoom.
    /// </summary>
    [Setting("Fog", "mode")]
    public FogMode Fog { get; set; } = FogMode.Dynamic;

    /// <summary>
    /// The fog's curve (global <c>sadk_fog_smooth</c>).
    /// </summary>
    [Setting("Fog", "curve")]
    public FogCurve FogCurve { get; set; } = FogCurve.Smooth;

    /// <summary>
    /// The terrain's shape and density near the camera; changing it builds the terrain again in the background.
    /// </summary>
    [Setting("Terrain", "detail")]
    public TerrainDetail TerrainDetail { get; set; } = TerrainDetail.Low;

    /// <summary>
    /// How the terrain's levels of detail are chosen: by distance as the original, or keeping the ground's shape; changing it
    /// builds the terrain again.
    /// </summary>
    [Setting("Terrain", "lod")]
    public TerrainLodMode TerrainLod { get; set; } = TerrainLodMode.Distance;

    /// <summary>
    /// The original's ground detail 0..1 (<c>S2CG::Settings +0x20</c>, its option <c>cGroundDetail</c>; 1 at the top preset): the
    /// terrain's level-of-detail distance is <c>&lt;Landscape lodDistance&gt; · (groundDetail · 5 + 0.25)</c> plus the block term
    /// (<c>CMapRenderer::SetDetailFactor</c> S 00688220, rendering.md §3.3); changing it builds the terrain again.
    /// </summary>
    [Setting("Terrain", "groundDetail", Min = 0, Max = 1)]
    public float GroundDetail { get; set; } = 1;

    /// <summary>
    /// How many of the terrain's built levels are kept for the next rebuild (<see cref="TerrainCacheStage"/>); changing it
    /// applies at once (a smaller budget drops the least recently used levels).
    /// </summary>
    [Setting("Terrain", "cache")]
    public TerrainCacheStage TerrainCache { get; set; } = TerrainCacheStage.Medium;

    // ── baked ambient occlusion (renderer.md §25 item 1) ──

    /// <summary>
    /// The ground's ambient occlusion, baked on the CPU when a map is shown and where its heights or objects change; Off (the
    /// default) draws the original's light.
    /// </summary>
    [Setting("Terrain", "occlusion")]
    public GroundOcclusionLevel TerrainOcclusion { get; set; } = GroundOcclusionLevel.Off;

    /// <summary>
    /// How strongly the baked occlusion darkens: its visibility raised to this power (1 = as baked, 0 = none).
    /// </summary>
    [Setting("Terrain", "occlusionStrength", Min = 0, Max = 3, Step = 0.05)]
    public float TerrainOcclusionStrength { get; set; } = 1;

    /// <summary>
    /// The sky.
    /// </summary>
    [Setting("Sky", "style")]
    public SkyStyle Sky { get; set; } = SkyStyle.Clouds;

    /// <summary>
    /// How buildings switch their LOD parts; part 0 at every distance (the original at its top preset) by default.
    /// </summary>
    [Setting("Buildings", "lod")]
    public BuildingLodMode BuildingLod { get; set; } = BuildingLodMode.Part0;

    /// <summary>
    /// The original's object details 0..1 (<c>S2CG::Settings +0x44</c>, its option <c>cObjectDetails</c>) that the buildings'
    /// distance switch <c>toInt(0.05 · (1 − objectDetails) · (lodBias + lodScale · d) + 0.5)</c> (<c>BuildingRenderer::Update</c>
    /// S 0069ff70) follows in the modes <see cref="BuildingLodMode.ByDistance"/> and <see cref="BuildingLodMode.ByDistanceSmooth"/>;
    /// 0 (the lowest preset) by default. At 1 every building draws part 0, which <see cref="BuildingLodMode.Part0"/> is, so the
    /// options panel shows Part0 as its top entry and sets Part0 for it. [TODO] S 006b8250: the original's size cull of small
    /// map objects by <c>1 − objectDetails</c> is not built (the maintainer's decision of 2026-10-15, renderer.md §12: every
    /// element is drawn).
    /// </summary>
    [Setting("Buildings", "objectDetails", Min = 0, Max = 1)]
    public float ObjectDetails { get; set; }

    /// <summary>
    /// How the ground decals (building plots, ruins, harbour places) are cut along the terrain: the original's leaning planes
    /// (the default) or upright ones; changing it lays every decal again.
    /// </summary>
    [Setting("Decals", "clip")]
    public DecalClipMode DecalClip { get; set; } = DecalClipMode.Original;

    /// <summary>
    /// When a crossing of paved streets is drawn paved: the original's way (only by an upgrade while it exists, so a loaded
    /// match shows plain crossings) or as soon as one of its streets is paved.
    /// </summary>
    [Setting("Streets", "crossings")]
    public StreetCrossingMode StreetCrossings { get; set; } = StreetCrossingMode.Original;

    /// <summary>
    /// The original's detail 0..1 (<c>S2CG::Settings +0x40</c>, its option <c>cDetail</c>): <c>ftol(detail)</c> is the map objects'
    /// priority gate (an element is drawn when its <c>&lt;LandscapeElement priority&gt;</c> is at most it, <c>MapObjLayer::RenderEntries</c>
    /// S 0068d360). Kept and shown, 1 by default. [TODO] S 0068d360: the gate is not applied to the main view: the maintainer
    /// decided on 2026-10-15 that the remake draws every element (renderer.md §12). The elements' priorities are read
    /// (<c>LandscapeElement.Priority</c>); the minimap's overview applies its own level 0.
    /// </summary>
    [Setting("MapObjects", "detail", Min = 0, Max = 1)]
    public float Detail { get; set; } = 1;

    /// <summary>
    /// The object light's N · L per pixel instead of per vertex (the remake's option; global <c>sadk_pixel_light</c>).
    /// </summary>
    [Setting("Light", "perPixel")]
    public bool PixelLight { get; set; } = true;

    /// <summary>
    /// The foliage the original blends, drawn blended and sorted instead of as opaque cutouts (renderer.md §12).
    /// </summary>
    [Setting("Foliage", "blended")]
    public bool BlendedFoliage { get; set; }

    /// <summary>
    /// The side of a batching region in the world's blocks (a map's terrain blocks of 4 × 4 cells; renderer.md §4.3).
    /// </summary>
    [Setting("Batching", "regionBlocks", Min = 1, Max = 16, Step = 1)]
    public int RegionBlocks { get; set; } = 4;

    /// <summary>
    /// A Godot visibility notifier per placed object takes it out of its batch while no camera sees it (renderer.md
    /// §4.7); off, every object of a region in view is drawn. A switch for measuring what it saves (the remake's own).
    /// </summary>
    [Setting("Batching", "visibility")]
    public bool ObjectVisibility { get; set; } = true;

    /// <summary>
    /// The characters' levels of detail (renderer.md §9): the original's meshes or Godot's; changing it rebatches the
    /// characters.
    /// </summary>
    [Setting("Characters", "lod")]
    public CharacterLodMode CharacterLod { get; set; } = CharacterLodMode.Original;

    /// <summary>
    /// Each character's looping clip runs from its own start (global <c>sadk_anim_own_phase</c>); off, the original's: all
    /// characters playing one looping clip move in phase (its shared pose pool, animation-models.md §3.8).
    /// </summary>
    [Setting("Characters", "ownPhase")]
    public bool CharacterOwnPhase { get; set; }

    /// <summary>
    /// The particle effects' detail (renderer.md §16); every effect file's particles by default.
    /// </summary>
    [Setting("Particles", "detail")]
    public ParticleDetail Particles { get; set; } = ParticleDetail.Faithful;

    /// <summary>
    /// The fog of war of a match (renderer.md §4.5): ground the viewing player has not explored is dark and what stands on it
    /// is hidden. Off, as the original's debug switch <c>SceneInfo/FogOfWar</c> (<c>CLandscape::SetFogOfWarOverlay</c>
    /// S 0068a120), everything is shown; for testing. A match with <c>reveal</c> explores the map instead (its edge stays dark,
    /// as in the original).
    /// </summary>
    [Setting("FogOfWar", "enabled")]
    public bool FogOfWar { get; set; } = true;

    // ── shadows ──

    /// <summary>
    /// The sun's shadow map.
    /// </summary>
    [Setting("Shadows", "enabled", Tab = "shadows")]
    public bool Shadows { get; set; } = true;

    /// <summary>
    /// The original's shadow quality level 0..6 (<c>trunc(shadowDetail × 6 + 0.5)</c> of its option <c>cShadowDetail</c>, S 0067f6b0), which decides which map parts cast
    /// shadows (<see cref="ShadowCasters"/>, S 0067f420). 6 (the slider at full) by default. The buildings cast from 2, the
    /// map objects from 3, the terrain, the buoys and the territory border posts from 5.
    /// </summary>
    [Setting("Shadows", "quality", Min = 0, Max = ShadowCasters.MaxLevel, Step = 1, Tab = "shadows")]
    public int ShadowQuality { get; set; } = ShadowCasters.MaxLevel;

    /// <summary>
    /// The side of the directional shadow atlas in pixels, shared by the cascades (a light preset close to the
    /// original's single map of at most 2048 × 2048, renderer.md §8.4). The original's option <c>cShadowQuality</c> sets its
    /// map to <c>128 &lt;&lt; trunc(q · 4)</c> (512 at Medium, 2048 at High; none at Low, <c>ShadowManager::SetQuality</c> S 00769600),
    /// hence 512 and 1024 among the sizes.
    /// </summary>
    [Setting("Shadows", "mapSize", Choices = new[] { 512, 1024, 2048, 4096, 8192, 16384 }, Tab = "shadows")]
    public int ShadowMapSize { get; set; } = 4096;

    /// <summary>
    /// The cascades of the shadow map over the view's range.
    /// </summary>
    [Setting("Shadows", "splits", Tab = "shadows")]
    public ShadowSplits ShadowSplits { get; set; } = ShadowSplits.Two;

    /// <summary>
    /// The filtering of the shadows' edges.
    /// </summary>
    [Setting("Shadows", "filter", Tab = "shadows")]
    public ShadowFilter ShadowFilter { get; set; } = ShadowFilter.Hard;

    /// <summary>
    /// How far the shadow map reaches, relative to the camera's eye distance.
    /// </summary>
    [Setting("Shadows", "range", Min = 1, Max = 10, Step = 0.5, Tab = "shadows")]
    public float ShadowRange { get; set; } = 2.5f;

    /// <summary>
    /// How much of the direct light a shadow takes away, relative to the world's own strength (1).
    /// </summary>
    [Setting("Shadows", "darkness", Min = 0, Max = 2, Step = 0.05, Tab = "shadows")]
    public float ShadowDarkness { get; set; } = 1;

    /// <summary>
    /// The sun's angular size in degrees: shadow edges widen with the distance from their caster (0 = sharp; Forward+).
    /// </summary>
    [Setting("Shadows", "softness", Min = 0, Max = 3, Step = 0.05, Tab = "shadows")]
    public float ShadowSoftness { get; set; }

    /// <summary>
    /// Scales the blur of the shadows' edges (Godot's shadow blur; 1 = its own).
    /// </summary>
    [Setting("Shadows", "blur", Min = 0, Max = 4, Step = 0.1, Tab = "shadows")]
    public float ShadowBlur { get; set; } = 1;

    // ── quality ──

    /// <summary>
    /// Multisample anti-aliasing of the 3D view; it also smooths the cut edges of every alpha-tested surface (foliage,
    /// rocks, houses, ships, animals: alpha to coverage, which needs MSAA). Off by default: too expensive for a default
    /// (the maintainer, 2026-10-25); the cheap screen-space pass is on instead.
    /// </summary>
    [Setting("AntiAliasing", "msaa", Tab = "quality")]
    public MsaaLevel Msaa { get; set; } = MsaaLevel.Off;

    /// <summary>
    /// Screen-space anti-aliasing; FXAA by default, the cheapest pass and one every renderer has (SMAA is sharper and
    /// costs more).
    /// </summary>
    [Setting("AntiAliasing", "screenSpace", Tab = "quality")]
    public ScreenSpaceAA ScreenSpaceAA { get; set; } = ScreenSpaceAA.Fxaa;

    /// <summary>
    /// Temporal anti-aliasing (Forward+).
    /// </summary>
    [Setting("AntiAliasing", "temporal", Tab = "quality")]
    public bool Taa { get; set; }

    /// <summary>
    /// How the 3D view is scaled to the window when <see cref="RenderScale"/> is not 1.
    /// </summary>
    [Setting("Scaling", "upscaler", Tab = "quality")]
    public Upscaler Upscaler { get; set; } = Upscaler.Bilinear;

    /// <summary>
    /// The 3D view's resolution relative to the window's: below 1 cheaper, above 1 supersampled (downsampled bilinearly
    /// whatever the upscaler, which only scales up).
    /// </summary>
    [Setting("Scaling", "scale", Min = 0.5, Max = 2, Step = 0.05, Tab = "quality")]
    public float RenderScale { get; set; } = 1;

    /// <summary>
    /// The sharpening of the FSR upscalers (0 sharpest, 2 none; Godot's default 0.2).
    /// </summary>
    [Setting("Scaling", "sharpness", Min = 0, Max = 2, Step = 0.05, Tab = "quality")]
    public float FsrSharpness { get; set; } = 0.2f;

    /// <summary>
    /// Anisotropic filtering of the views (2, 4, 8 or 16 samples; 0 off, the original's trilinear filtering); keeps ground
    /// and water sharp at the map camera's flat angles.
    /// </summary>
    [Setting("Textures", "anisotropy", Choices = new[] { 0, 2, 4, 8, 16 }, Tab = "quality")]
    public int Anisotropy { get; set; } = 16;

    /// <summary>
    /// Shifts the mipmap level the textures are read at: below 0 sharper (and more shimmer), above 0 softer.
    /// </summary>
    [Setting("Textures", "mipmapBias", Min = -2, Max = 1, Step = 0.1, Tab = "quality")]
    public float MipmapBias { get; set; }

    /// <summary>
    /// The original's texture quality 0..1 (<c>S2CG::Settings +0x10</c>, its option <c>cTextureQuality</c>; 1 at the top preset),
    /// which sets the device's texture reduction <c>clamp(3 − trunc(q · 3), 0, 2)</c> (<c>Settings::SetOverallQuality</c> S 00695ef0):
    /// textures created afterwards lose that many of their largest mip levels (<c>CTexture::CreateD3DTexture</c> S 004e79f0). Kept
    /// and shown. [TODO] S 004e79f0: the reduction is not applied: the original exempts textures by the flags their creators pass
    /// (<c>singleLevel</c>, <c>fullQuality</c>, S 004e80d0), which the remake's asset loader does not carry.
    /// </summary>
    [Setting("Textures", "quality", Min = 0, Max = 1, Tab = "quality")]
    public float TextureQuality { get; set; } = 1;

    /// <summary>
    /// Godot's screen-space ambient occlusion in the main view (Forward+). The original's ambient light is part of the
    /// light functions, which Godot's ambient occlusion does not reach; <see cref="SsaoLightAffect"/> applies it to that
    /// light as well.
    /// </summary>
    [Setting("AmbientOcclusion", "enabled", Tab = "quality")]
    public bool Ssao { get; set; }

    /// <summary>
    /// The occlusion's strength (the viewer's tuned value 4; the remake's own).
    /// </summary>
    [Setting("AmbientOcclusion", "intensity", Min = 0, Max = 8, Step = 0.1, Tab = "quality")]
    public float SsaoIntensity { get; set; } = 4;

    /// <summary>
    /// The occlusion's reach in world units (the viewer's 4).
    /// </summary>
    [Setting("AmbientOcclusion", "radius", Min = 0.5, Max = 16, Step = 0.5, Tab = "quality")]
    public float SsaoRadius { get; set; } = 4;

    /// <summary>
    /// How much the occlusion darkens lit surfaces, not only ambient light (the viewer's 0.6).
    /// </summary>
    [Setting("AmbientOcclusion", "lightAffect", Min = 0, Max = 1, Step = 0.05, Tab = "quality")]
    public float SsaoLightAffect { get; set; } = 0.6f;

    /// <summary>
    /// Depth of field around the camera's focus, after the original's post processor (rendering.md §3.13), much gentler
    /// (the maintainer found the original's too strong); Godot's blur, Forward+ only.
    /// </summary>
    [Setting("DepthOfField", "enabled", Tab = "quality")]
    public bool DepthOfField { get; set; }

    /// <summary>
    /// The depth of field's blur (Godot's blur amount; the viewer's 0.015).
    /// </summary>
    [Setting("DepthOfField", "strength", Min = 0, Max = 0.1, Step = 0.005, Tab = "quality")]
    public float DepthOfFieldStrength { get; set; } = 0.015f;
}
