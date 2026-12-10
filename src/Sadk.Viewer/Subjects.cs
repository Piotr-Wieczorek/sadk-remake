using Godot;
using Sadk.Formats.Kex;
using Sadk.Formats.Settings;

namespace Sadk.Viewer;

/// <summary>
/// What the model viewer and the map viewer share for settlers and buildings: the colour tables, the process-wide
/// palette generator (the original's is one static for the whole run, animation-models.md §3.15 part 4), the player
/// colours and the materials of settlers and buildings.
/// </summary>
public static class Subjects
{
    public static SettlerColours? Colours { get; private set; }
    public static float[][] PlayerColours { get; private set; } = Enumerable.Range(0, 8).Select(_ => new[] { 1f, 1f, 1f }).ToArray();
    public static readonly PaletteGenerator Palettes = new();
    static GameSettings? loadedFor;
    static readonly Dictionary<string, Texture2D?> indexMaps = new(StringComparer.OrdinalIgnoreCase);

    public static void Load(GameSettings settings, List<string> log)
    {
        if (loadedFor == settings) return;
        loadedFor = settings;
        try
        {
            Colours = SettlerColours.Load(settings);
            PlayerColours = SettlerColours.PlayerColours(settings);
            log.AddRange(Colours.Log);
        }
        catch (Exception e) { log.Add($"settler colours: {e.Message}"); }
    }

    public static Vector3 PlayerColour(int index) =>
        index < 0 || index > 7 ? Vector3.One : new Vector3(PlayerColours[index][0], PlayerColours[index][1], PlayerColours[index][2]);

    /// <summary>
    /// A settler's material: its definition's index map and the next palette of the process (as the next settler
    /// created gets), with the given team colour.
    /// </summary>
    public static ShaderMaterial SettlerMaterial(SettlerDef def, GameSettings settings, List<string> log, Vector3 team)
    {
        var m = new ShaderMaterial { Shader = ShaderFiles.Settler };
        if (!indexMaps.TryGetValue(def.Color, out var index)) indexMaps[def.Color] = index = TextureLoader.Load(settings.Resolve(def.Color), log);
        if (index is not null) m.SetShaderParameter("index_tex", index);
        NewPalette(m, def);
        m.SetShaderParameter("player_color", team);
        return m;
    }

    public static void NewPalette(ShaderMaterial m, SettlerDef def)
    {
        if (Colours is null) return;
        var argb = Palettes.Build(Colours, def.SlotMap);
        var bytes = new byte[256 * 4];
        for (int i = 0; i < 256; i++)
        {
            uint c = argb[i];
            bytes[4 * i] = (byte)(c >> 16); bytes[4 * i + 1] = (byte)(c >> 8); bytes[4 * i + 2] = (byte)c; bytes[4 * i + 3] = 255;
        }
        m.SetShaderParameter("palette_tex", ImageTexture.CreateFromImage(Image.CreateFromData(16, 16, false, Image.Format.Rgba8, bytes)));
    }

    /// <summary>
    /// The materials of a building's file (rendering.md §3.9): the house (the mesh named House, else the first mesh)
    /// with house_shader.fx's light map and colour map, the GROUND mesh as the ground decal, other meshes unchanged.
    /// The house materials are added to <c>houses</c>.
    /// </summary>
    public static KexScene.MaterialHook BuildingMaterials(KexFile file, GameSettings settings, GameInstall install, List<string> log,
        List<ShaderMaterial> houses)
    {
        var house = file.Meshes.FirstOrDefault(m => m.Name == "House") ?? file.Meshes.FirstOrDefault();
        var colorMap = ColorMap(settings, log);
        return (m, mat) =>
        {
            var diffuse = mat.TextureFile("DiffuseColor");
            var tex = diffuse is null ? null : KexScene.Texture(diffuse, install, log);
            if (m.Name == "GROUND") return DecalMaterial(tex);
            if (m != house) return null;
            var light = mat.TextureFile("Self-Illumination");
            var sm = new ShaderMaterial { Shader = ShaderFiles.Building };
            if (tex is not null) sm.SetShaderParameter("diffuse_tex", tex);
            if (light is not null && KexScene.Texture(light, install, log) is { } lt)
            {
                sm.SetShaderParameter("light_tex", lt);
                sm.SetShaderParameter("has_light_map", true);
            }
            if (colorMap is not null)
            {
                sm.SetShaderParameter("color_map", colorMap);
                sm.SetShaderParameter("has_color_map", true);
            }
            houses.Add(sm);
            return sm;
        };
    }

    /// <summary>
    /// house_decal.fx: lit like an object, blended by the texture's alpha, no depth write.
    /// </summary>
    public static ShaderMaterial DecalMaterial(Texture2D? tex)
    {
        var d = new ShaderMaterial { Shader = ShaderFiles.Object(new ShaderFiles.ObjectStyle(0, false, Kind: ShaderFiles.ObjectKind.Decal)) };
        if (tex is not null) { d.SetShaderParameter("albedo_tex", tex); d.SetShaderParameter("has_tex", true); }
        return d;
    }

    static Texture2D? colorMap;
    static Texture2D? ColorMap(GameSettings settings, List<string> log) => colorMap ??= TextureLoader.Load(settings.Resolve(settings.BuildingColorMap), log);

    /// <summary>
    /// COLORMAP_OFFSET = (instanceId mod numVariations) / numVariations (rendering.md §3.9 "Colour variation").
    /// </summary>
    public static float ColorMapOffset(GameSettings settings, int instanceId)
    {
        int n = Math.Max(settings.BuildingVariations, 1);
        return (float)((uint)instanceId % (uint)n) / n;
    }
}
