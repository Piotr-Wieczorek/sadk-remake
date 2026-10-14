using Godot;
using Sadk.Formats.Kex;
using Sadk.Formats.Settings;

namespace Sadk.Viewer;

/// The model viewer's settlers and buildings: what the original draws with its own shaders instead of a mesh's
/// diffuse texture.
///
/// Settlers (sadk-resurrected docs/sim/animation-models.md §3.15): a mesh named by a `<Character>` of
/// settler_config.xml gets that character's colour-index texture and a palette drawn as the original draws it for a
/// new settler (*New palette* draws the next one, as the next settler created in the process would get).
/// Buildings (rendering.md §3.9): the mesh of a `<Building>` of buildings.xml is drawn with house_shader.fx's light
/// map and colour map, its `GROUND` mesh as the ground decal, and *Construction* shows the frame stages and the
/// building rising inside the finished frame.
///
/// Arguments for unattended checks: `--palette=<n>` (the n-th palette of the process), `--team=<0..8>` (0 white,
/// 1..8 the players' colours), `--construction=<0..2>`, `--variation=<n>`.
public partial class ModelViewer
{
    static GameSettings? settings;
    static SettlerColours? colours;
    static readonly PaletteGenerator palettes = new();
    static float[][]? playerColours;

    VBoxContainer extras = null!;
    DirectionalLight3D sun = null!;
    ShaderMaterial? settlerMaterial;
    SettlerDef? settler;
    BuildingGfx? building;
    readonly List<ShaderMaterial> buildingMaterials = new();
    readonly List<MeshInstance3D> houseMeshes = new();
    Node3D? frame;
    readonly List<(int Index, MeshInstance3D Mesh)> frameMeshes = new();
    float houseHeight = 1;

    void LoadSettings()
    {
        if (install is null || settings is not null) return;
        try
        {
            settings = GameSettings.Load(install.Data);
            colours = SettlerColours.Load(settings);
            playerColours = SettlerColours.PlayerColours(settings);
        }
        catch (Exception e) { info.Text += $"\nsettings: {e.Message}"; }
    }

    /// The original's light model with the default environment and the direction of this viewer's sun.
    void SetLight()
    {
        var env = settings?.DefaultEnvironment ?? new EnvData();
        var d = -sun.GlobalTransform.Basis.Z;
        OriginalLight.Set(new Vector3(env.LightColor[0], env.LightColor[1], env.LightColor[2]),
            new Vector3(env.Ambient[0], env.Ambient[1], env.Ambient[2]),
            OriginalLight.ShadowFactor(env.Elevation, env.ShadowIntensity), new Vector3(d.X, d.Y, -d.Z));
    }

    bool SamePath(string? dataPath, string rel) =>
        dataPath is not null && settings is not null && install is not null
        && string.Equals(Path.GetFullPath(settings.Resolve(dataPath)), Path.GetFullPath(install.Full(rel)), StringComparison.OrdinalIgnoreCase);

    /// The materials and skinning of the file about to be built.
    (KexScene.MaterialHook? Hook, bool Rigid) PrepareSubject(string rel, KexFile file, List<string> log)
    {
        foreach (var c in extras.GetChildren()) c.QueueFree();
        frame?.QueueFree(); frame = null; frameMeshes.Clear();
        buildingMaterials.Clear(); houseMeshes.Clear();
        settler = null; building = null; settlerMaterial = null;
        LoadSettings();
        if (settings is null || colours is null || install is null) return (null, false);

        settler = colours.Characters.FirstOrDefault(c => c.Meshes.Any(m => SamePath(m, rel)));
        if (settler is not null)
        {
            var index = TextureLoader.Load(settings.Resolve(settler.Color), log);
            settlerMaterial = new ShaderMaterial { Shader = ShaderFiles.Settler };
            settlerMaterial.SetShaderParameter("index_tex", index);
            int n = args.TryGetValue("palette", out var p) && int.TryParse(p, out int pn) ? Math.Max(pn, 1) : 1;
            for (int i = 0; i < n; i++) NewPalette();
            SetTeam(args.TryGetValue("team", out var t) && int.TryParse(t, out int tn) ? tn : 0);
            return ((_, _) => settlerMaterial, false);
        }

        building = settings.Buildings.Values.FirstOrDefault(b => SamePath(b.Mesh, rel) || SamePath(Lod0(b.Mesh), rel));
        if (building is null) return (null, false);
        // the house is the mesh named House, else the first mesh (BuildingDesc::LoadResources S 006d4060)
        var house = file.Meshes.FirstOrDefault(m => m.Name == "House") ?? file.Meshes.FirstOrDefault();
        var colorMap = TextureLoader.Load(settings.Resolve(settings.BuildingColorMap), log);
        return ((m, mat) =>
        {
            var diffuse = mat.TextureFile("DiffuseColor");
            var tex = diffuse is null ? null : KexScene.Texture(diffuse, install, log);
            if (m.Name == "GROUND")
            {
                // the ground decal: blended by the texture's alpha, no depth write (rendering.md §3.9 "Ground decal")
                var d = new ShaderMaterial { Shader = ShaderFiles.Object(new ShaderFiles.ObjectStyle(0, false, Kind: ShaderFiles.ObjectKind.Decal)) };
                if (tex is not null) { d.SetShaderParameter("albedo_tex", tex); d.SetShaderParameter("has_tex", true); }
                return d;
            }
            if (m != house) return null;
            var light = mat.TextureFile("Self-Illumination");
            var sm = new ShaderMaterial { Shader = ShaderFiles.Building };
            sm.SetShaderParameter("diffuse_tex", tex);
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
            buildingMaterials.Add(sm);
            return sm;
        }, true);
    }

    /// The LOD0 file of a building mesh: the path up to its first '.' + "LOD0" + the rest.
    static string Lod0(string mesh)
    {
        int dot = mesh.IndexOf('.');
        return dot < 0 ? mesh + "LOD0" : mesh[..dot] + "LOD0" + mesh[dot..];
    }

    /// After the model is built: the frame of a building and the controls of the subject.
    void SubjectBuilt(List<string> lines, List<string> log)
    {
        if (settler is not null)
        {
            lines.Insert(1, $"settler {settler.Name}, colour map {settler.SlotMap}");
            extras.AddChild(new Label { Text = "Settler colours", Modulate = new Color(1, 0.85f, 0.5f) });
            var row = new HBoxContainer();
            var again = new Button { Text = "New palette" };
            again.Pressed += () => { NewPalette(); ShowPalette(); };
            row.AddChild(again);
            var team = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            team.AddItem("No player (white)");
            for (int i = 0; i < 8; i++) team.AddItem($"Player colour {i}");
            team.Selected = args.TryGetValue("team", out var t) && int.TryParse(t, out int tn) ? Math.Clamp(tn, 0, 8) : 0;
            team.ItemSelected += i => SetTeam((int)i);
            row.AddChild(team);
            extras.AddChild(row);
            paletteLabel = new Label { Modulate = new Color(1, 1, 1, 0.6f), AutowrapMode = TextServer.AutowrapMode.WordSmart };
            extras.AddChild(paletteLabel);
            ShowPalette();
            return;
        }
        if (building is null || model is null || install is null || settings is null) return;
        lines.Insert(1, $"building {building.Name}" + (building.Frame is null ? "" : $", frame {building.Frame}"));
        foreach (var mi in AllMeshes(model))
            if (mi.Mesh is { } mesh && Enumerable.Range(0, mesh.GetSurfaceCount()).Any(i => buildingMaterials.Contains(mesh.SurfaceGetMaterial(i))))
                houseMeshes.Add(mi);
        // the cut height of a rising building: the house's height above its lowest point
        if (houseMeshes.Count > 0)
        {
            var box = houseMeshes.Select(m => m.GlobalTransform * m.GetAabb()).Aggregate((a, b) => a.Merge(b));
            houseHeight = box.Size.Y;
        }
        if (building.Frame is { } framePath && File.Exists(settings.Resolve(framePath)))
        {
            try
            {
                var ff = KexReader.Load(settings.Resolve(framePath));
                // the frame: one subset per KEX mesh "0" .. "N-1", lit diffuse, no alpha test (pass RenderFrame)
                frame = KexScene.Build(ff, null, install, log, 1f, (_, mat) =>
                {
                    var file = mat.TextureFile("DiffuseColor");
                    var fm = new ShaderMaterial { Shader = ShaderFiles.Object(new ShaderFiles.ObjectStyle(0, false)) };
                    if (file is not null && KexScene.Texture(file, install, log) is { } tex)
                    {
                        fm.SetShaderParameter("albedo_tex", tex);
                        fm.SetShaderParameter("has_tex", true);
                    }
                    return fm;
                });
                AddChild(frame);
                foreach (var mi in AllMeshes(frame))
                    if (int.TryParse(mi.Name.ToString(), out int k)) frameMeshes.Add((k, mi));
                lines.Add($"frame: {frameMeshes.Count} stages");
            }
            catch (Exception e) { log.Add($"frame {framePath}: {e.Message}"); }
        }
        extras.AddChild(new Label { Text = "Building", Modulate = new Color(1, 0.85f, 0.5f) });
        var cRow = new HBoxContainer();
        cRow.AddChild(new Label { Text = "Construction", CustomMinimumSize = new Vector2(110, 0) });
        var c = new HSlider { MinValue = 0, MaxValue = 2, Step = 0.01, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        c.Value = args.TryGetValue("construction", out var cs) && double.TryParse(cs, System.Globalization.CultureInfo.InvariantCulture, out var cv) ? cv : 2;
        constructionLabel = new Label { CustomMinimumSize = new Vector2(120, 0) };
        c.ValueChanged += v => SetConstruction((float)v);
        cRow.AddChild(c); cRow.AddChild(constructionLabel);
        extras.AddChild(cRow);
        var vRow = new HBoxContainer();
        vRow.AddChild(new Label { Text = "Variation", CustomMinimumSize = new Vector2(110, 0) });
        var variation = new SpinBox { MinValue = 0, MaxValue = Math.Max(settings.BuildingVariations - 1, 0), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        variation.Value = args.TryGetValue("variation", out var vs) && int.TryParse(vs, out int vn) ? vn : 0;
        variation.ValueChanged += v => SetVariation((int)v);
        vRow.AddChild(variation);
        extras.AddChild(vRow);
        extras.AddChild(new Label
        {
            Text = "0-1: the frame grows stage by stage; 1-2: the building rises inside the finished frame; 2: finished.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.6f),
        });
        SetVariation((int)variation.Value);
        SetConstruction((float)c.Value);
    }

    Label? paletteLabel, constructionLabel;

    void NewPalette()
    {
        if (colours is null || settler is null || settlerMaterial is null) return;
        var argb = palettes.Build(colours, settler.SlotMap);
        var bytes = new byte[256 * 4];
        for (int i = 0; i < 256; i++)
        {
            uint c = argb[i];
            bytes[4 * i] = (byte)(c >> 16); bytes[4 * i + 1] = (byte)(c >> 8); bytes[4 * i + 2] = (byte)c; bytes[4 * i + 3] = 255;
        }
        settlerMaterial.SetShaderParameter("palette_tex", ImageTexture.CreateFromImage(Image.CreateFromData(16, 16, false, Image.Format.Rgba8, bytes)));
    }

    void ShowPalette()
    {
        if (paletteLabel is not null) paletteLabel.Text = "ramp variants of the 16 slots: " + string.Join(" ", palettes.LastVariants);
    }

    void SetTeam(int i)
    {
        var c = i <= 0 || playerColours is null ? new[] { 1f, 1f, 1f } : playerColours[Math.Min(i - 1, 7)];
        settlerMaterial?.SetShaderParameter("player_color", new Vector3(c[0], c[1], c[2]));
    }

    /// COLORMAP_OFFSET = (instanceId mod numVariations) / numVariations (rendering.md §3.9 "Colour variation").
    void SetVariation(int v)
    {
        int n = Math.Max(settings?.BuildingVariations ?? 1, 1);
        foreach (var m in buildingMaterials) m.SetShaderParameter("color_map_offset", (float)(v % n) / n);
    }

    /// 0..1: the frame phase (built = 1 - remainingB), stage = min(N, trunc(0.5 + (N + 1) * built)), no building yet;
    /// 1..2: the main phase, the whole frame and the building cut at planeY = (height - 0.1) * p / 0.9, p =
    /// constrProgress; 2: finished, no frame (rendering.md §3.9 "Construction and upgrade display").
    void SetConstruction(float c)
    {
        int n = frameMeshes.Count;
        bool done = c >= 1.999f;
        int stage = c < 1 ? Math.Min(n, (int)(0.5f + (n + 1) * c)) : n;
        foreach (var (k, mi) in frameMeshes) mi.Visible = !done && k < stage;
        float p = Math.Clamp(c - 1, 0, 1);
        bool rising = !done && c >= 1 && p > 0;
        foreach (var mi in houseMeshes) mi.Visible = done || rising;
        foreach (var m in buildingMaterials)
        {
            m.Shader = rising ? ShaderFiles.BuildingCut : ShaderFiles.Building;
            m.SetShaderParameter("clip_y", (houseHeight - 0.1f) * p / 0.9f);
        }
        if (constructionLabel is not null)
            constructionLabel.Text = done ? "finished" : c < 1 ? $"frame stage {stage}/{n}" : $"rising, {p:0.00}";
    }
}
