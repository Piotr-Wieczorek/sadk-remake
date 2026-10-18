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
/// <para>
/// A text of the original's layouts takes the font they name with <see cref="StyleLayout"/>: the Garamond roles above, or
/// a plain role (<see cref="ThemeVariations.BodyArial"/>, <see cref="ThemeVariations.MiniSilk"/>,
/// <see cref="ThemeVariations.SmallNoAliasWhite"/>): with <see cref="InterfaceFont.Vector"/> the variation's own font, size,
/// colours, outline and shadow from the theme (the theme's plain font at the bitmap font's size where a theme file sets
/// none), or with <see cref="InterfaceFont.Original"/> the bitmap font (white, without outline and shadow: the glyphs carry
/// them). The core theme gives every font of the original its own vector style after its bitmap glyphs: <c>Body_Arial</c>
/// (Arial 11 px with a gold-brown edge and a dark shadow) as Liberation Sans 11 px, one pixel between glyphs, a cream face, a
/// gold-brown outline and a dark brown shadow; <c>small_no_alias_white</c> (the same glyphs in grey) the same in white, grey
/// and dark grey; <c>Mini_Silk</c> (a 5 × 7 pixel font in white with a dark brown edge, seven pixels a glyph) as Liberation
/// Mono Bold 10 px, one pixel between glyphs, a white face and a dark brown outline. A Godot outline on these
/// multichannel-distance-field fonts is measured in the field's texels (48 to the em, <c>FontFile.msdf_size</c>), so
/// <c>outline_size</c> 5 is about one screen pixel at 10 to 11 px.
/// </para>
/// <para>
/// With the vector fonts every role's line box is its bitmap font's (<see cref="LineBox"/>), so a text centred on its point
/// stands as the original's does, and every role's wrapped lines step by its bitmap font's <c>lineHeight</c>, as the
/// original's boxed text does.
/// </para>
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
    /// The font of a text whose layout names none: the original's <c>Body_Arial</c> (<c>Object::InitAndAttachToParent</c>
    /// S 004a56d0 sets it on every widget's text; a style-12 button falls back to it as well, <c>Button::Draw</c> S 004afd10).
    /// </summary>
    public const string DefaultLayoutFont = "Body_Arial";

    // the original's fonts by the names the layouts and the code give them (font=, matched without case as the original's
    // UiResourceManager::GetFont does), with the theme variation each takes and its Garamond role; the plain ones are the
    // theme's plain font after their bitmap font's size and line pitch (ingame-ui.md §3.10)
    static readonly (string Name, string Variation, GaramondRole? Role)[] layoutFonts =
    {
        ("Head_Garamond", ThemeVariations.GaramondHead, GaramondRole.Head),
        ("Chapter_Garamond", ThemeVariations.GaramondChapter, GaramondRole.Chapter),
        ("Subline_Garamond", ThemeVariations.GaramondSubline, GaramondRole.Subline),
        ("Body_Arial", ThemeVariations.BodyArial, null),
        ("Mini_Silk", ThemeVariations.MiniSilk, null),
        ("small_no_alias_white", ThemeVariations.SmallNoAliasWhite, null),
    };

    /// <summary>
    /// The Garamond role of a font the original's layouts name (<c>font="Subline_Garamond"</c>), or null for another font.
    /// </summary>
    public static GaramondRole? Role(string? font) => Find(font) is { } f ? f.Role : null;

    /// <summary>
    /// The theme variation of a font the original's layouts name (a Garamond role's, or a plain role's:
    /// <see cref="ThemeVariations.BodyArial"/>, <see cref="ThemeVariations.MiniSilk"/>,
    /// <see cref="ThemeVariations.SmallNoAliasWhite"/>), or null for a font the remake does not know.
    /// </summary>
    public static string? LayoutVariation(string? font) => Find(font)?.Variation;

    /// <summary>
    /// Gives a label the font a layout names (<see cref="DefaultLayoutFont"/> when it names none): its theme variation and,
    /// for a Garamond role, the role's material (<see cref="Style"/>). A font the remake does not know leaves the label's
    /// variation as it is.
    /// <code><![CDATA[
    /// UiFonts.StyleLayout(label, (string?)text.Attribute("font"));   // <text font="Subline_Garamond"/>
    /// ]]></code>
    /// </summary>
    public static Label StyleLayout(Label label, string? font)
    {
        if (Find(string.IsNullOrEmpty(font) ? DefaultLayoutFont : font) is not { } f) return label;
        string variation = f.Variation;
        if (f.Role is { } role) return Style(label, role, variation);
        label.ThemeTypeVariation = variation;
        label.Material = null;
        return label;
    }

    static (string Name, string Variation, GaramondRole? Role)? Find(string? font)
    {
        if (string.IsNullOrEmpty(font)) return null;
        foreach (var f in layoutFonts)
            if (f.Name.Equals(font, StringComparison.OrdinalIgnoreCase)) return f;
        return null;
    }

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
        // the plain roles: the theme's plain font at the bitmap font's size (unless a theme file sets one), or the bitmap font
        foreach (var (name, variation, role) in layoutFonts)
        {
            if (role is not null || bitmapFont($"fonts/{name}.fnt") is not { } plain) continue;
            if (font == InterfaceFont.Original)
            {
                theme.SetFont("font", variation, plain);
                theme.SetFontSize("font_size", variation, plain.FixedSize);
                // the bitmap glyphs carry their colour and shadow (Body_Arial's gold and dark edge); the text's colour multiplies
                // them as the original's vertex colour does (Text::Draw S 004b43c0)
                theme.SetColor("font_color", variation, Colors.White);
                theme.SetColor("font_shadow_color", variation, Colors.Transparent);
                theme.SetConstant("outline_size", variation, 0);
                theme.SetConstant("shadow_outline_size", variation, 0);
            }
            else
            {
                if (!theme.HasFontSize("font_size", variation) && plain.FixedSize > 0)
                    theme.SetFontSize("font_size", variation, plain.FixedSize);
                LineBox(theme, variation, plain);
            }
            LinePitch(theme, variation, plain);
        }
        foreach (var role in Enum.GetValues<GaramondRole>())
        {
            var m = Material(role);
            if (shader is not null) m.Shader = shader;
            string variation = Variation(role);
            var original = bitmapFont(BitmapFont(role));
            var bitmap = font == InterfaceFont.Original ? original : null;
            if (bitmap is not null)
            {
                theme.SetFont("font", variation, bitmap);
                theme.SetFontSize("font_size", variation, bitmap.FixedSize > 0 ? bitmap.FixedSize : theme.GetFontSize("font_size", variation));
                // the bitmap glyphs carry their outline and shadow
                theme.SetColor("font_shadow_color", variation, Colors.Transparent);
                LinePitch(theme, variation, bitmap);
                m.SetShaderParameter("enabled", false);
                continue;
            }
            if (original is not null)
            {
                LineBox(theme, variation, original);
                LinePitch(theme, variation, original);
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

    /// <summary>
    /// Gives a role's vector font the line box of the original's bitmap font: its ascent the bitmap's <c>base</c> and its
    /// descent the rest of the bitmap's <c>lineHeight</c>, by <c>spacing_top</c> and <c>spacing_bottom</c> (whole pixels) on a
    /// copy of the theme's <c>FontVariation</c> (or a variation around its plain font). A text is centred on its point by
    /// its line's height (<c>Text::Draw</c> S 004b43c0, <see cref="UiFonts"/>), so the vector text's baseline then stands
    /// where the bitmap font's does (within half a pixel) and a label is as high as the original's line.
    /// </summary>
    static void LineBox(Theme theme, string variation, FontFile original)
    {
        if (!theme.HasFont("font", variation)) return;
        int size = theme.HasFontSize("font_size", variation) ? theme.GetFontSize("font_size", variation) : ThemeDB.FallbackFontSize;
        var drawn = theme.GetFont("font", variation);
        int top = (int)MathF.Round(original.GetAscent(original.FixedSize) - drawn.GetAscent(size));
        int bottom = (int)MathF.Round(original.GetDescent(original.FixedSize) - drawn.GetDescent(size));
        if (top == 0 && bottom == 0) return;
        // a variation around a variation would draw with the outer one's settings alone (Godot builds its glyph caches from
        // the base font's data with those), so a theme's variation is copied with the spacing added
        var boxed = drawn is FontVariation v ? (FontVariation)v.Duplicate() : new FontVariation { BaseFont = drawn };
        boxed.SpacingTop += top;
        boxed.SpacingBottom += bottom;
        theme.SetFont("font", variation, boxed);
    }

    /// <summary>
    /// The line pitch of a role's wrapped text: the original's bitmap font's <c>lineHeight</c> (the boxed layout steps one
    /// <c>lineHeight</c> per line, ui-toolkit.md §3.1, <c>BuildTextInBox</c> S 004e3270), reached by the variation's
    /// <c>line_spacing</c> over the height of the font it draws with (a theme file's own <c>line_spacing</c> stays).
    /// </summary>
    static void LinePitch(Theme theme, string variation, FontFile original)
    {
        if (theme.HasConstant("line_spacing", variation)) return;
        int size = theme.HasFontSize("font_size", variation) ? theme.GetFontSize("font_size", variation) : ThemeDB.FallbackFontSize;
        var drawn = theme.GetFont("font", variation);
        float pitch = original.GetHeight(original.FixedSize);
        theme.SetConstant("line_spacing", variation, (int)MathF.Round(pitch - drawn.GetHeight(size)));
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
