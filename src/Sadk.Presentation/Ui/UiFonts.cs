using Godot;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Settings;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The original's three Garamond roles (<c>menumain.xml</c> and the other layouts: <c>Head_Garamond</c> for headings,
/// <c>Chapter_Garamond</c> for menu entries and chapters, <c>Subline_Garamond</c> for sublines).
/// </summary>
public enum GaramondRole
{
    Head,
    Chapter,
    Subline,
}

/// <summary>
/// The Garamond roles of the UI theme (<see cref="ThemeVariations.GaramondHead"/>, <see cref="ThemeVariations.GaramondChapter"/>,
/// <see cref="ThemeVariations.GaramondSubline"/>, <see cref="ThemeVariations.GaramondButton"/>) in the interface font the
/// player chose (<see cref="InterfaceSettings"/>):
/// <list type="bullet">
/// <item><description><see cref="InterfaceFont.Vector"/>: the theme's own: Instrument Serif through a <c>FontVariation</c>
/// (widened by its <c>variation_transform</c>), drawn with multichannel signed distance fields, given the original
/// glyphs' look by a shared material per role (<see cref="Material"/>, the shader <c>ui/text/garamond.gdshader</c>) whose
/// colours and widths are the variation's own theme items, so a mod's <c>ui/theme.tres</c> restyles them:
/// <c>garamond_body</c>, <c>garamond_highlight</c> and <c>garamond_shade</c> (the core, and the band inside the edge where
/// it faces the light and where it faces away), <c>garamond_rim</c> and <c>garamond_edge</c> (the rim at the edge, lit and
/// shaded), <c>garamond_outline</c> (colours) and <c>garamond_weight</c>, <c>garamond_outline_width</c>,
/// <c>garamond_rim_width</c>, <c>garamond_bevel</c>, <c>garamond_shadow_soft</c> (constants in hundredths of a screen
/// pixel).</description></item>
/// <item><description><see cref="InterfaceFont.Original"/>: the language folder's bitmap fonts at the sizes they were drawn for,
/// their look in their glyphs; the materials pass the text through.</description></item>
/// </list>
/// A label takes a role with <see cref="Style"/>, which sets its type variation and the role's material (a theme cannot
/// carry a material); a menu entry is made by <see cref="Button"/>. <see cref="Apply"/> runs after every rebuild of the UI
/// theme.
/// </summary>
public static class UiFonts
{
    /// <summary>
    /// The shader the roles' materials draw with.
    /// </summary>
    public const string ShaderPath = "ui/text/garamond.gdshader";

    static readonly Dictionary<GaramondRole, ShaderMaterial> materials = new();

    /// <summary>
    /// The interface font the theme was last made for.
    /// </summary>
    public static InterfaceFont Font { get; private set; } = InterfaceFont.Vector;

    /// <summary>
    /// The role's type variation.
    /// </summary>
    public static string Variation(GaramondRole role) => role switch
    {
        GaramondRole.Head => ThemeVariations.GaramondHead,
        GaramondRole.Chapter => ThemeVariations.GaramondChapter,
        _ => ThemeVariations.GaramondSubline,
    };

    /// <summary>
    /// The role's bitmap font in the language folder (the original's).
    /// </summary>
    public static string BitmapFont(GaramondRole role) => $"fonts/{role}_Garamond.fnt";

    /// <summary>
    /// The role's material, one object for the life of the game (<see cref="Apply"/> sets it up).
    /// </summary>
    public static ShaderMaterial Material(GaramondRole role)
    {
        if (!materials.TryGetValue(role, out var m)) materials[role] = m = new ShaderMaterial();
        return m;
    }

    /// <summary>
    /// Gives a label a role: its type variation (the role's, or <paramref name="variation"/>, a variation of a mod's own
    /// whose base type is the role's, so the mod can restyle its labels alone) and the role's material.
    /// </summary>
    public static Label Style(Label label, GaramondRole role, string? variation = null)
    {
        label.ThemeTypeVariation = variation ?? Variation(role);
        label.Material = Material(role);
        return label;
    }

    /// <summary>
    /// A menu entry in a role (the original's menu buttons are <c>Chapter_Garamond</c>): a button that draws no box
    /// (<see cref="ThemeVariations.GaramondButton"/>) around a label in the role, since a Godot button draws its text
    /// without a shadow. The label brightens while the pointer is over the button or it has the focus.
    /// <code><![CDATA[
    /// var quit = UiFonts.Button("!EXIT");
    /// quit.Pressed += () => intents.Emit("engine.quit");
    /// ]]></code>
    /// </summary>
    /// <param name="text">the label's text (a text key is translated)</param>
    /// <param name="role">the label's role</param>
    /// <param name="buttonVariation">a variation of the caller's own based on <see cref="ThemeVariations.GaramondButton"/></param>
    /// <param name="labelVariation">a variation of the caller's own based on the role's</param>
    public static Button Button(string text, GaramondRole role = GaramondRole.Chapter, string? buttonVariation = null, string? labelVariation = null)
    {
        var button = new Button { ThemeTypeVariation = buttonVariation ?? ThemeVariations.GaramondButton, FocusMode = Control.FocusModeEnum.All };
        var label = Style(new Label
        {
            Text = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        }, role, labelVariation);
        label.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        button.AddChild(label);
        // the button is as large as its label needs
        void Fit() => button.CustomMinimumSize = button.CustomMinimumSize.Max(label.GetCombinedMinimumSize());
        label.MinimumSizeChanged += Fit;
        button.Ready += Fit;
        void Lit() => label.Modulate = button.IsHovered() || button.HasFocus() ? Hover : Colors.White;
        button.MouseEntered += Lit;
        button.MouseExited += Lit;
        button.FocusEntered += Lit;
        button.FocusExited += Lit;
        return button;
    }

    /// <summary>
    /// How a menu entry's label is modulated while hovered or focused (brighter than white: the glyphs' colours are
    /// multiplied).
    /// </summary>
    public static Color Hover { get; set; } = new(1.3f, 1.25f, 1.15f);

    /// <summary>
    /// Puts the interface font into the theme (after <see cref="UiTheme.Rebuild"/>, which restored the theme files' own
    /// values). <paramref name="bitmapFont"/> loads a language-folder font (null when there is none yet: before the
    /// installation is mounted the vector font stands in).
    /// </summary>
    public static void Apply(InterfaceFont font, Func<string, FontFile?> bitmapFont)
    {
        Font = font;
        var theme = UiTheme.Current;
        var shader = LoadShader();
        foreach (var role in Enum.GetValues<GaramondRole>())
        {
            var m = Material(role);
            if (shader is not null) m.Shader = shader;
            string variation = Variation(role);
            var bitmap = font == InterfaceFont.Original ? bitmapFont(BitmapFont(role)) : null;
            if (bitmap is not null)
            {
                theme.SetFont("font", variation, bitmap);
                theme.SetFontSize("font_size", variation, bitmap.FixedSize > 0 ? bitmap.FixedSize : theme.GetFontSize("font_size", variation));
                // the bitmap glyphs carry their outline and shadow
                theme.SetColor("font_shadow_color", variation, Colors.Transparent);
                m.SetShaderParameter("enabled", false);
                continue;
            }
            m.SetShaderParameter("enabled", true);
            m.SetShaderParameter("px_range", (float)GodotLoaders.VectorMsdfPixelRange);
            m.SetShaderParameter("body_color", Item(theme, variation, "garamond_body", new Color(0.643f, 0.333f, 0f)));
            m.SetShaderParameter("highlight_color", Item(theme, variation, "garamond_highlight", new Color(1f, 1f, 0.745f)));
            m.SetShaderParameter("shade_color", Item(theme, variation, "garamond_shade", new Color(0.761f, 0.557f, 0.247f)));
            m.SetShaderParameter("rim_color", Item(theme, variation, "garamond_rim", new Color(0.643f, 0.333f, 0f)));
            m.SetShaderParameter("edge_color", Item(theme, variation, "garamond_edge", new Color(0.408f, 0.212f, 0f)));
            m.SetShaderParameter("outline_color", Item(theme, variation, "garamond_outline", new Color(0.216f, 0.11f, 0f, 0.85f)));
            m.SetShaderParameter("weight_px", Pixels(theme, variation, "garamond_weight", 0));
            m.SetShaderParameter("outline_px", Pixels(theme, variation, "garamond_outline_width", 100));
            m.SetShaderParameter("rim_px", Pixels(theme, variation, "garamond_rim_width", 80));
            m.SetShaderParameter("bevel_px", Pixels(theme, variation, "garamond_bevel", 160));
            m.SetShaderParameter("shadow_soft_px", Pixels(theme, variation, "garamond_shadow_soft", 150));
        }
    }

    static Shader? LoadShader()
    {
        var path = VfsResourceLoader.PathOf(ShaderPath);
        return ResourceLoader.Exists(path) ? ResourceLoader.Load<Shader>(path) : null;
    }

    static Color Item(Theme theme, string variation, string name, Color fallback) =>
        theme.HasColor(name, variation) ? theme.GetColor(name, variation) : fallback;

    // the theme's constants are integers: hundredths of a screen pixel
    static float Pixels(Theme theme, string variation, string name, int fallback) =>
        (theme.HasConstant(name, variation) ? theme.GetConstant(name, variation) : fallback) / 100f;
}
