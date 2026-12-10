using Sadk.Engine.Settings;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// One graphics preset: the values it gives the renderer's settings (property name and value). A setting the preset does not
/// name keeps its value: the look choices (sky, fog, decals, foliage, the baked ambient occlusion, the characters' phase,
/// the shadows' and the mirror's tuning, the scaling) are the player's, and a value another value of the preset makes meaningless (the shadow map without
/// shadows, the buildings' object details at <see cref="BuildingLodMode.Part0"/>) is left as it is.
/// </summary>
/// <param name="Level">0 (lowest) to 4 (highest), the original's preset number</param>
/// <param name="Values">the settings it sets, by property name</param>
public sealed record GraphicsPreset(int Level, IReadOnlyList<(string Setting, object Value)> Values)
{
    /// <summary>
    /// The text key of its name in the options (<c>!engine.graphics.preset.&lt;level&gt;</c>).
    /// </summary>
    public string TitleKey => $"!engine.graphics.preset.{Level}";

    /// <summary>
    /// Gives <paramref name="s"/> the preset's values (the caller announces the change, <see cref="SettingsSection.NotifyChanged"/>).
    /// </summary>
    public void Apply(RenderSettings s)
    {
        var schema = SettingsSchema.Of<RenderSettings>();
        foreach (var (name, value) in Values) schema.Find(name)!.Set(s, value);
    }

    /// <summary>
    /// Whether <paramref name="s"/> has every value of the preset.
    /// </summary>
    public bool Holds(RenderSettings s)
    {
        var schema = SettingsSchema.Of<RenderSettings>();
        return Values.All(v => Equals(schema.Find(v.Setting)!.Get(s), v.Value));
    }
}

/// <summary>
/// The graphics presets (renderer.md §19 "Graphics presets"; the maintainer, 2026-10-19): the original's quality presets 0 to
/// 4 (<c>Settings::ApplyQualityPreset</c> S 00695860, app-shell.md §3.10) with the original's conversions of its values,
/// extended to the remake's own settings that cost (the shadow cascades, anti-aliasing, anisotropy, the particles, the
/// per-pixel light, the terrain's density, the water). A preset never chooses another look than the original's: the faithful
/// look stays the default look, and the remake's better variants are the player's to choose setting by setting (principle 7);
/// no preset turns on MSAA, SSAO, depth of field or TAA (too expensive for the integrated graphics the remake targets,
/// principle 6; FXAA is the cheap anti-aliasing).
/// <para>
/// The options show the preset as one combo box in the display tab's VIDEO group, after the window and before the picture's
/// settings, beside every setting it sets: the preset whose values the settings hold (<see cref="Of"/>), or <c>Custom</c> when they hold none, after a setting
/// was changed on its own. Choosing a preset sets its values; nothing else is stored: the preset shown is read from the
/// settings each time.
/// </para>
/// <para>
/// The original's values per preset [known] (S 00695860, offsets of <c>S2CG::Settings</c>): ground detail <c>+0x20</c>, shadow quality
/// <c>+0x28</c>, shadow detail <c>+0x2c</c>, mirror quality <c>+0x34</c>, mirror strength <c>+0x38</c>, detail <c>+0x40</c>, object
/// details <c>+0x44</c>, texture quality <c>+0x10</c>; then shadows on when the shadow detail is above 1/6 (<c>+0x26</c>) and the
/// mirror on when its quality is above 0 (<c>+0x30</c>). [TODO] S 00695860: the shader level <c>+0x3c</c> (2 for presets 0 and 1,
/// 3 above) has no remake setting: what reads the scene's copy of it is not established (app-shell.md §2.7).
/// </para>
/// <para>
/// The default settings (a new <see cref="RenderSettings"/>) are the highest preset. The first start, before the settings file
/// holds any graphics, applies the preset of the adapter instead (<see cref="Detected"/>, as the original picks its preset on
/// its first run, S 00695fc0) and stores it; later starts keep the player's choice.
/// </para>
/// </summary>
public static class GraphicsPresets
{
    // the anisotropic filter of each preset level (a constant table in the assembly's data, no array)
    static ReadOnlySpan<int> AnisotropyOfLevel => [0, 2, 4, 8, 16];

    /// <summary>
    /// The text key of the preset box's entry for settings that hold no preset.
    /// </summary>
    public const string CustomKey = "!engine.graphics.preset.custom";

    /// <summary>
    /// The preset a new <see cref="RenderSettings"/> holds (the highest; the first start chooses by <see cref="Detected"/>).
    /// </summary>
    public const int Default = 4;

    // the original's values, S 00695860: ground, shadow quality, shadow detail, mirror quality, mirror strength, detail, objects, texture
    static readonly float[][] Original =
    {
        new[] { 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f },
        new[] { 0.25f, 0f, 1f / 6f, 0.25f, 0.25f, 1f / 3f, 0.25f, 1f / 3f },
        new[] { 0.5f, 0.5f, 1f / 3f, 0.5f, 0.5f, 2f / 3f, 0.5f, 2f / 3f },
        new[] { 0.75f, 0.75f, 2f / 3f, 0.75f, 0.75f, 1f, 0.75f, 1f },
        new[] { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f },
    };

    /// <summary>
    /// The five presets, lowest first.
    /// </summary>
    public static IReadOnlyList<GraphicsPreset> All { get; } = Enumerable.Range(0, 5).Select(Make).ToList();

    /// <summary>
    /// The preset the settings hold, or null (<c>Custom</c>).
    /// </summary>
    public static GraphicsPreset? Of(RenderSettings s) => All.FirstOrDefault(p => p.Holds(s));

    /// <summary>
    /// The original's shadow level of a shadow detail, <c>trunc(v · 6 + 0.5)</c> (<c>Scene::UpdateDetailFlagsAndTime</c> S 0067f6b0).
    /// </summary>
    public static int ShadowLevelOf(float shadowDetail) => (int)(shadowDetail * 6f + 0.5f);

    /// <summary>
    /// The original's reflection detail level of a mirror strength, <c>trunc(v · 4 + 0.5)</c> (S 0067f6b0).
    /// </summary>
    public static int ReflectionDetailOf(float mirrorStrength) => (int)(mirrorStrength * 4f + 0.5f);

    /// <summary>
    /// The original's shadow map side of a shadow quality, <c>128 &lt;&lt; trunc(q · 4)</c>, none (0) at level 0
    /// (<c>ShadowManager::SetQuality</c> S 00769600).
    /// </summary>
    public static int ShadowMapOf(float shadowQuality)
    {
        int level = Math.Clamp((int)(shadowQuality * 4f), 0, 4);
        return level == 0 ? 0 : 128 << level;
    }

    /// <summary>
    /// The preset the first start chooses for the graphics adapter (renderer.md §19): the original measures the device's fill
    /// rate at its first initialisation and picks preset 0 below 500 million pixels per second, 1 below 700, 2 below 1000, 3
    /// below 1500 and 4 from there (S 00695fc0, S 005798a0; app-shell.md §3.10). The remake measures nothing; it reads the kind
    /// of adapter Godot reports [inferred mapping, the maintainer's choice of 2026-10-25: integrated graphics a low preset,
    /// discrete the highest]:
    /// <list type="bullet">
    /// <item>a discrete GPU: 4, Highest (far above the original's top threshold);</item>
    /// <item>integrated graphics: 1, Low (the remake's cheap target, principle 6);</item>
    /// <item>another or unknown kind: 1, Low (the Compatibility renderer reports no kind, whatever the adapter);</item>
    /// <item>a virtual GPU or the CPU (software rendering): 0, Lowest.</item>
    /// </list>
    /// </summary>
    public static int Detected(Godot.RenderingDevice.DeviceType adapter) => adapter switch
    {
        Godot.RenderingDevice.DeviceType.DiscreteGpu => 4,
        Godot.RenderingDevice.DeviceType.IntegratedGpu => 1,
        Godot.RenderingDevice.DeviceType.VirtualGpu or Godot.RenderingDevice.DeviceType.Cpu => 0,
        _ => 1,
    };

    static GraphicsPreset Make(int level)
    {
        var o = Original[level];
        float ground = o[0], shadowQuality = o[1], shadowDetail = o[2], mirrorQuality = o[3], mirrorStrength = o[4], detail = o[5],
            objects = o[6], texture = o[7];
        var v = new List<(string, object)>();
        void Set(string name, object value) => v.Add((name, value));

        // the original's eight values, through the conversions its options use (OriginalOptions in core.game)
        Set(nameof(RenderSettings.GroundDetail), ground);
        bool shadows = shadowDetail > 1f / 6f;
        Set(nameof(RenderSettings.Shadows), shadows);
        if (shadows)
        {
            Set(nameof(RenderSettings.ShadowQuality), ShadowLevelOf(shadowDetail));
            // [the remake's own] twice the original's side: the remake's map is shared by its cascades and reaches further
            // (2.5 eye distances); the highest preset keeps the remake's default 4096
            Set(nameof(RenderSettings.ShadowMapSize), ShadowMapOf(shadowQuality) * 2);
            // one map as the original's at the middle preset, the remake's two cascades above it
            Set(nameof(RenderSettings.ShadowSplits), level <= 2 ? ShadowSplits.None : ShadowSplits.Two);
            Set(nameof(RenderSettings.ShadowFilter), ShadowFilter.Hard);
        }
        bool mirror = mirrorQuality > 0f;
        Set(nameof(RenderSettings.Reflections), mirror ? ReflectionMode.Planar : ReflectionMode.Off);
        if (mirror) Set(nameof(RenderSettings.MirrorQuality), mirrorQuality);
        Set(nameof(RenderSettings.ReflectionDetail), ReflectionDetailOf(mirrorStrength));
        Set(nameof(RenderSettings.ReflectionShadows), false);
        Set(nameof(RenderSettings.Detail), detail);
        // object details 1 keeps part 0 at every distance: the remake's Part0 (as the options' cObjectDetails sets it)
        if (objects >= 1f) Set(nameof(RenderSettings.BuildingLod), BuildingLodMode.Part0);
        else
        {
            Set(nameof(RenderSettings.BuildingLod), BuildingLodMode.ByDistance);
            Set(nameof(RenderSettings.ObjectDetails), objects);
        }
        Set(nameof(RenderSettings.TextureQuality), texture);

        // the remake's own [the remake's own values]: the original's look at every preset, the costly extras off
        Set(nameof(RenderSettings.TerrainDetail), TerrainDetail.Low);
        Set(nameof(RenderSettings.WaterLook), WaterStyle.Original);
        Set(nameof(RenderSettings.Msaa), MsaaLevel.Off);
        Set(nameof(RenderSettings.ScreenSpaceAA), level == 0 ? ScreenSpaceAA.Off : ScreenSpaceAA.Fxaa);
        Set(nameof(RenderSettings.Taa), false);
        Set(nameof(RenderSettings.Ssao), false);
        Set(nameof(RenderSettings.DepthOfField), false);
        Set(nameof(RenderSettings.Anisotropy), AnisotropyOfLevel[level]);
        Set(nameof(RenderSettings.Particles), level <= 1 ? ParticleDetail.Low : ParticleDetail.Faithful);
        // the original lights objects per vertex: the lowest preset keeps that
        Set(nameof(RenderSettings.PixelLight), level > 0);
        return new GraphicsPreset(level, v);
    }
}
