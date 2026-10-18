namespace Sadk.Presentation.Rendering;

/// <summary>
/// Which parts of the map cast shadows at a shadow quality level, as the original's shadow mask (<c>Scene +0x38</c>):
/// <c>Scene::ApplyShadowQuality</c> S 0067f420 sets the mask from the level (0 for levels 0..1, 8 at level 2, 0xC at
/// levels 3 and 4, 0x3FF from level 5), <c>Scene::RenderShadowMapPass</c> S 006810b0 copies it into
/// <c>CMapRenderer +0x9c</c> before <c>ShadowManager::RenderCasters</c> S 0069e2a0, and
/// <c>CMapRenderer::RenderWithExternalEffect</c> S 006884a0 draws a map part into the shadow map only when its bit is set
/// (<see cref="Landscape"/>, <see cref="Buoys"/>, <see cref="Buildings"/>, <see cref="Borders"/>, <see cref="Objects"/>).
/// <para>
/// The level is <c>round(setting × 6)</c> of the shadow slider (<c>Scene::UpdateDetailFlagsAndTime</c> S 0067f6b0, the
/// float at <c>Scene +0x20</c> times 6.0 plus 0.5, truncated), so it runs 0..6. The original also clears the mask when
/// shadows are switched off or the shader level is below 2 (S 0067f420); the remake's own switch for that is
/// <see cref="RenderSettings.Shadows"/>, which turns off the sun's shadow map as a whole.
/// </para>
/// <para>
/// The level is <see cref="RenderSettings.ShadowQuality"/>. Every part S 006884a0 draws consults it: the solid terrain
/// (<see cref="Landscape"/>), the water streets' buoys (<see cref="Buoys"/>), the map objects (<see cref="Objects"/>), the
/// buildings with everything <c>BuildingRenderer::RenderWithExternalEffect</c> S 006a0cc0 draws (the construction frames,
/// the ruins, the houses and their animated parts, the military flags: <see cref="Buildings"/>) and the border posts
/// (<see cref="Borders"/>). The characters, ships, animals and goods are not drawn by S 006884a0; their casting is not
/// governed by this mask.
/// </para>
/// </summary>
public static class ShadowCasters
{
    /// <summary>
    /// The terrain (<c>CLandscape::RenderWithExternalEffect</c>, bit 0x1 of S 006884a0).
    /// </summary>
    public const int Landscape = 0x1;

    /// <summary>
    /// The water streets' buoys (<c>StreetSet::RenderBuoysWithEffect</c>, bit 0x2 of S 006884a0).
    /// </summary>
    public const int Buoys = 0x2;

    /// <summary>
    /// The map objects (<c>MapObjLayer::RenderWithExternalEffect</c>, bit 0x4 of S 006884a0).
    /// </summary>
    public const int Objects = 0x4;

    /// <summary>
    /// The buildings (<c>BuildingRenderer::RenderWithExternalEffect</c>, bit 0x8 of S 006884a0).
    /// </summary>
    public const int Buildings = 0x8;

    /// <summary>
    /// The territory border posts (<c>BorderMgr::RenderWithEffect</c> S 006b2d80, bit 0x20 of S 006884a0).
    /// </summary>
    public const int Borders = 0x20;

    /// <summary>
    /// The highest level the original's slider gives (<c>round(1.0 × 6)</c>, S 0067f6b0).
    /// </summary>
    public const int MaxLevel = 6;

    /// <summary>
    /// The shadow mask at a level (S 0067f420): 0 below 2, 8 at 2, 0xC at 3 and 4, 0x3FF from 5.
    /// </summary>
    public static int Mask(int level) => level switch
    {
        <= 1 => 0,
        2 => 0x8,
        3 or 4 => 0xC,
        _ => 0x3FF,
    };

    /// <summary>
    /// Whether a map part (one of the bits above) casts shadows at a level.
    /// </summary>
    public static bool Casts(int level, int part) => (Mask(level) & part) != 0;

    /// <summary>
    /// <see cref="Casts"/> as a node's setting: on or off.
    /// </summary>
    public static Godot.GeometryInstance3D.ShadowCastingSetting CastSetting(int level, int part) =>
        Casts(level, part) ? Godot.GeometryInstance3D.ShadowCastingSetting.On : Godot.GeometryInstance3D.ShadowCastingSetting.Off;
}
