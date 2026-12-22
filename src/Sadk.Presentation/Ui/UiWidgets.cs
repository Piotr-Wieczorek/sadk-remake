using Godot;
using Sadk.Engine.Text;
using Sadk.Presentation.Settings;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The layout interpreter (ingame-ui.md §3.1; docs/remake/mods.md §14 item 8): builds Godot controls from a layout's elements, one
/// control per widget, named after its element, placed by its deployment in its parent, with its shape, text and tooltip, and its
/// children that carry a <c>controltype</c> built under it. What control an element becomes is its kind's entry
/// (<see cref="UiWidgetKinds"/>: the registry in the current scope, then the engine's own kinds, else a plain control), the same
/// for every screen; a control that is an <see cref="IUiWidget"/> sets itself up from the element, any other control gets the
/// element's shape and text. An element's <c>action</c> attribute makes a button emit that intent when it is pressed
/// (<see cref="Intents"/>). A member that a class loads by name (no <c>controltype</c>) is built by its owner with
/// <see cref="Build"/> and the kind the class gives it.
/// <code><![CDATA[
/// var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture) { Intents = ctx.Intents };
/// var panel = ui.Build(ui.Templates.Element(layout.Root!), parent, parent.Size);
/// // in the layout: <btHello controltype="picturebutton" template="t_button" action="mymod.hello?times=2"/>
/// ]]></code>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class UiBuilder
{
    readonly Func<string, Texture2D?> texture;

    /// <param name="templates">the document <c>templates.xml</c></param>
    /// <param name="texture">loads a texture by its logical path</param>
    public UiBuilder(System.Xml.Linq.XDocument? templates, Func<string, Texture2D?> texture)
    {
        Templates = new UiTemplates(templates);
        this.texture = texture;
        // the default tip popup of this builder's widgets comes from the same templates (TipFor)
        TipLayout = UiTipLayout.Read(templates, Templates);
    }

    public UiTemplates Templates { get; }

    /// <summary>
    /// What the widgets' <c>action</c> attributes emit through (the screen's mod's emitter); null: an element's action is not
    /// bound, and the builder says so once.
    /// </summary>
    public Sadk.Engine.Intents.IntentEmitter? Intents { get; init; }

    bool reportedNoIntents;

    /// <summary>
    /// The default tip popup of this builder's widgets (<c>templates.xml &lt;tipDefault&gt;</c>), drawn with this builder's
    /// textures; null when its templates have none (the tips then show their text alone). The original's popup is one object
    /// for the whole game, created from the template once (<c>TipListenerDefault::CreateInstance</c> S 004c6490); in the remake
    /// each builder keeps its own, so a popup never draws with the textures of a screen that is gone.
    /// </summary>
    public UiTipLayout? TipLayout { get; }

    // the builder of each widget it built and of each root a screen gave it (Adopt)
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, UiBuilder> owners = new();

    /// <summary>
    /// Makes this the builder of <paramref name="root"/> and of the controls under it that no builder built (a screen that
    /// draws some of its widgets itself, such as the build menu's buttons): their tip popups take this builder's
    /// <see cref="TipLayout"/>. <see cref="Build"/> does this for every widget it builds.
    /// </summary>
    public void Adopt(Control root) => owners.AddOrUpdate(root, this);

    /// <summary>
    /// The builder of a control: the one that built it or adopted it, else its nearest ancestor's; null when none has one.
    /// </summary>
    public static UiBuilder? Of(Control c)
    {
        for (Node? n = c; n is not null; n = n.GetParent())
            if (n is Control k && owners.TryGetValue(k, out var ui)) return ui;
        return null;
    }

    /// <summary>
    /// The screen the <c>N%</c> values are fractions of (the layouts' reference size; the original converts at load time).
    /// </summary>
    public Vector2 Screen { get; set; } = new(1024, 768);

    /// <summary>
    /// Builds the widget of <paramref name="e"/> as a <paramref name="kind"/> (its <c>controltype</c> when null) under
    /// <paramref name="parent"/>, whose size the deployment is resolved against.
    /// </summary>
    public Control Build(UiElement e, Control parent, Vector2 parentSize, string? kind = null) => Make(e, parent, parentSize, kind, null);

    /// <summary>
    /// Builds the widget of <paramref name="e"/> as a <typeparamref name="T"/> whatever its <c>controltype</c> (a screen that
    /// draws one element with a widget of its own, such as the statistics' <c>filter</c> combo box), set up as
    /// <see cref="Build"/> sets up its kind.
    /// </summary>
    public T Build<T>(UiElement e, Control parent, Vector2 parentSize) where T : Control, new() => (T)Make(e, parent, parentSize, null, new T());

    /// <summary>
    /// <c>Object::FitToChildrenBounds</c> S 004a14f0 on the widget <paramref name="c"/> built from <paramref name="e"/> in a parent
    /// of <paramref name="parentSize"/>: the size that holds its visible children (<see cref="UiElement.FitToChildren"/>), the
    /// widget aligned again with it in its parent (<c>Deployment::SetSize</c> S 004bca30), and each child aligned again in the
    /// new size, moved and sized by what its deployment's rule changes (<c>NotifySizeChanged</c> S 004a0720 [inferred]). Like
    /// the original's, a second call is not a no-op where a child keeps a distance to a far edge: call it once per build.
    /// </summary>
    public void FitToChildren(Control c, UiElement e, Vector2 parentSize)
    {
        var children = new List<(UiElement Element, Control Node)>();
        foreach (var child in e.Created())
            if (c.GetNodeOrNull<Control>(child.Attr("name") ?? child.Name) is { } n) children.Add((child, n));
        if (UiElement.FitToChildren(children.Select(k => (new Rect2(k.Node.Position, k.Node.Size), k.Node.Visible)).ToList()) is not { } size) return;
        var old = c.Size;
        var r = e.Rect(parentSize, Screen, size);
        c.Position = r.Position;
        c.Size = r.Size;
        foreach (var (child, n) in children)
        {
            Rect2 before = child.Rect(old, Screen), after = child.Rect(r.Size, Screen);
            n.Position += after.Position - before.Position;
            n.Size += after.Size - before.Size;
        }
    }

    Control Make(UiElement e, Control parent, Vector2 parentSize, string? kind, Control? made)
    {
        // the widgets' tips are shown by the tip host (in place of Godot's tooltips)
        UiTipHost.Ensure();
        kind ??= e.ControlType;
        Control c = made ?? UiWidgetKinds.Create(kind);
        ScriptHold.Keep(c);
        c.Name = e.Attr("name") ?? e.Name;
        var r = e.Rect(parentSize, Screen);
        c.Position = r.Position;
        c.Size = r.Size;
        c.Visible = e.Bool("visible", true);
        c.MouseFilter = Control.MouseFilterEnum.Ignore;
        c.SetMeta(LayoutMeta, e.Name);
        Adopt(c);
        // <focus canReceiveFocus> (Focus::LoadFromXml; true from Focus::ctor S 004c1c30): whether the widget takes the hover
        if (!e.Child("focus").Bool("canReceiveFocus", true)) c.SetMeta(FocusMeta, false);
        parent.AddChild(c);
        if (c is IUiWidget w) w.Setup(this, e);
        else SetupPlain(c, e, label: kind == "label");
        if (e.Attr("action") is { Length: > 0 } action) BindAction(c, action);
        if (e.Tip is { Length: > 0 } tip)
        {
            c.TooltipText = tip;
            // the original's tip names the key of the element's hotkey: it follows the action the widget binds (SetKeyAction), else goes
            if (e.Attr("hotkey") is not null) SetKeyAction(c, "");
            c.SetMeta(UiTips.AlignMeta, (int)UiTips.Align(e.Child("tip").Attr("align")));
            if (c.MouseFilter == Control.MouseFilterEnum.Ignore) c.MouseFilter = Control.MouseFilterEnum.Pass;
        }
        foreach (var child in e.Created()) Build(child, c, r.Size);
        return c;
    }

    /// <summary>
    /// The meta key under which a built control keeps its element's name.
    /// </summary>
    public const string LayoutMeta = "ui_element";

    /// <summary>
    /// The meta key set to false on a widget whose layout turns <c>canReceiveFocus</c> off.
    /// </summary>
    public const string FocusMeta = "ui_focus";

    /// <summary>
    /// The widget can take the hover (<c>Focus +0x18</c>).
    /// </summary>
    public static bool CanReceiveFocus(Control c) => !c.HasMeta(FocusMeta) || c.GetMeta(FocusMeta).AsBool();

    /// <summary>
    /// A control that is no <see cref="IUiWidget"/> set up from its element as the original's plain object loads itself
    /// (<c>ShapedObject::LoadFromXml</c> S 004b5230, <c>Object::LoadFromXml</c> S 004a76c0): its <c>&lt;shape&gt;</c> under it
    /// and its <c>&lt;text&gt;</c> at its point, left-aligned in <c>Subline_Garamond</c> for a <paramref name="label"/>
    /// (<see cref="UiElement.Text"/>). A picture, a label and a container (<see cref="UiNode"/>) are set up so, and so is a
    /// mod's control of a kind that sets nothing up itself.
    /// </summary>
    public void SetupPlain(Control c, UiElement e, bool label)
    {
        Shape(c, e.Child("shape"), e);
        if (e.Text(label: label) is { } text) Text(c, text, centred: false);
    }

    /// <summary>
    /// The meta key under which a control keeps the intent its element's <c>action</c> names.
    /// </summary>
    public const string ActionMeta = "ui_action";

    /// <summary>
    /// Binds an element's <c>action</c> (an intent: <c>key</c> or <c>key?name=value&amp;name=value</c>) to the control: a button
    /// emits it through <see cref="Intents"/> when pressed; any control keeps it in <see cref="ActionMeta"/>, for a widget of a
    /// mod's that emits it itself (<see cref="Emit"/>). An action that is no intent is reported and left unbound [the remake's
    /// own: the original's layouts bind no behaviour, its classes wire their buttons in code].
    /// </summary>
    void BindAction(Control c, string action)
    {
        Sadk.Engine.Intents.Intent? intent = null;
        try { intent = Sadk.Engine.Intents.Intent.Parse(action); }
        catch (FormatException) { }
        if (intent is not { Key.Length: > 0 })
        {
            GD.PrintErr($"ui: {c.Name}: action \"{action}\" is no intent; not bound");
            return;
        }
        c.SetMeta(ActionMeta, action);
        if (c is BaseButton button) button.Pressed += () => Emit(intent);
    }

    /// <summary>
    /// Emits an intent through <see cref="Intents"/> (a widget's action); a builder without an emitter says so once and emits
    /// nothing.
    /// </summary>
    public void Emit(Sadk.Engine.Intents.Intent intent)
    {
        if (Intents is { } emitter)
        {
            emitter.Emit(intent);
            return;
        }
        if (reportedNoIntents) return;
        reportedNoIntents = true;
        GD.PrintErr($"ui: {intent.Key}: this screen's layout builder has no intent emitter (UiBuilder.Intents); its actions emit nothing");
    }

    /// <summary>
    /// A picture of a texture of <c>game/gfx/</c>, or null for none or an empty region.
    /// </summary>
    public AtlasTexture? Picture(string? textureName, string? mapping)
    {
        if (UiLayout.Region(textureName, mapping) is not { } p || texture(p.Texture) is not { } atlas) return null;
        return Atlas(atlas, p.Region);
    }

    public AtlasTexture? Picture(UiPicture? p) => p is not null && texture(p.Texture) is { } atlas ? Atlas(atlas, p.Region) : null;

    /// <summary>
    /// A whole texture of <c>game/gfx/</c> by its layout name (a curve's line texture, which its own texture coordinates
    /// address), or null.
    /// </summary>
    public Texture2D? Texture(string? textureName) =>
        textureName is { Length: > 0 } ? texture(UiLayout.TexturePath(textureName)) : null;

    /// <summary>
    /// A layout's mapping on a texture as the original addresses it. The original creates every texture with the default
    /// size (<c>CTexture::CreateD3DTexture</c> S 004e7a9e passes <c>D3DX_DEFAULT</c> for width and height), which rounds a
    /// side that is no power of two up to the next one and stretches the picture over it; a shape's texture coordinates
    /// are its mapping divided by that created size (<c>Shape::DrawQuad</c> S 004a88a0). A mapping on such a texture
    /// (<c>ui_loadingscreen</c>, 1024 × 768 in the file, mapped <c>0 0 1024 1024</c> in <c>menuLoading.xml</c>) is therefore
    /// scaled back to the file's pixels here.
    /// </summary>
    public static AtlasTexture Atlas(Texture2D atlas, Rect2 mapping) =>
        new() { Atlas = atlas, Region = FileRegion(atlas.GetSize(), mapping), FilterClip = true };

    /// <summary>
    /// A mapping on the texture the original created (each side rounded up to a power of two) in the pixels of the file of
    /// size <paramref name="fileSize"/> (<see cref="Atlas"/>).
    /// </summary>
    public static Rect2 FileRegion(Vector2 fileSize, Rect2 mapping)
    {
        var scale = new Vector2(fileSize.X / PowerOfTwo(fileSize.X), fileSize.Y / PowerOfTwo(fileSize.Y));
        return new Rect2(mapping.Position * scale, mapping.Size * scale);
    }

    static float PowerOfTwo(float side)
    {
        int n = Math.Max(1, (int)side), p = 1;
        while (p < n) p <<= 1;
        return p;
    }

    /// <summary>
    /// The widget's <c>&lt;shape&gt;</c> drawn over its rectangle (ingame-ui.md §3.1.6): one picture, or a nine-slice with
    /// <c>border</c> (edges stretched with <c>stretch="true"</c>, else tiled); <c>color</c> tints it. The mapping falls back to
    /// the widget's own <c>mapping</c> attribute (a button's). The picture sits on the whole-pixel rectangle the original draws
    /// (<see cref="UiPixelSnap"/>).
    /// </summary>
    public Control? Shape(Control c, UiElement shape, UiElement owner)
    {
        if (!shape.Exists) return null;
        var picture = Picture(shape.Attr("texture"), shape.Attr("mapping") ?? owner.Attr("mapping"));
        if (picture is null) return null;
        // border, or per side borderleft, borderright, bordertop, borderbottom (the dialogs' frames, the combo boxes)
        int border = shape.Int("border", 0);
        int left = shape.Int("borderleft", border), right = shape.Int("borderright", border);
        int top = shape.Int("bordertop", border), bottom = shape.Int("borderbottom", border);
        Control drawn;
        if (left > 0 || right > 0 || top > 0 || bottom > 0)
        {
            var mode = shape.Bool("stretch", false) ? NinePatchRect.AxisStretchMode.Stretch : NinePatchRect.AxisStretchMode.TileFit;
            drawn = new SnappedNinePatch
            {
                Texture = picture, PatchMarginLeft = left, PatchMarginRight = right, PatchMarginTop = top, PatchMarginBottom = bottom,
                AxisStretchHorizontal = mode, AxisStretchVertical = mode,
            };
        }
        else drawn = new SnappedTextureRect { Texture = picture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale };
        drawn.Name = "Shape";
        drawn.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (UiLayout.Colour(shape.Attr("color")) is { } colour) drawn.SelfModulate = colour;
        drawn.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        c.AddChild(drawn);
        c.MoveChild(drawn, 0);
        return drawn;
    }

    /// <summary>
    /// The widget's text: a label in the text's font (<see cref="UiFonts.StyleLayout"/>: a Garamond role or a plain role;
    /// <c>Body_Arial</c> when the text names none), colour and case. A label widget's text stands at its <c>pos</c> +
    /// <c>offset</c> (<see cref="Anchor(Label, Vector2, Vector2, string, Vector2?)"/>); <paramref name="centred"/> fills the control and centres the text in it, moved by
    /// the offset (the rows of the remake's own lists).
    /// </summary>
    public static Label Text(Control c, UiText text, bool centred)
    {
        var label = new Label { Name = "Text", Text = text.Content, MouseFilter = Control.MouseFilterEnum.Ignore, Uppercase = text.Upper };
        UiFonts.StyleLayout(label, text.Font);
        if (text.Colour is { } colour) label.SelfModulate = Clamped(colour);
        if (centred)
        {
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            label.Position += text.Offset;
            c.AddChild(label);
            return label;
        }
        c.AddChild(label);
        Anchor(label, screen => TextPlacement.Point(text.Pos, text.Offset, screen), text.Align, text.Wrap);
        return label;
    }

    /// <summary>
    /// A widget's tip popup: its rich tip when it has one (<see cref="UiTips.SetProvider"/>), else its text
    /// (<c>&lt;tip description&gt;</c>, a text key, localised) in the original's default popup (<see cref="UiTipPopup"/>: the frame
    /// of <c>templates.xml &lt;tipDefault&gt;</c> of the widget's builder, <see cref="Of"/>, its text block's font
    /// <c>Subline_Garamond</c>, centred); null when it has neither. <see cref="UiTipHost"/> places it in the corner of the
    /// cursor that the widget's <c>&lt;tip align&gt;</c> names.
    /// </summary>
    public static Control? TipFor(Control owner, string text)
    {
        if (UiTips.ProviderOf(owner) is not null) return UiTips.MakeRich(owner);
        if (text.Length == 0) return null;
        return new UiTipPopup(KeyHint(owner, TranslationServer.Translate(text)), Of(owner)) { Theme = UiTheme.Current };
    }

    /// <summary>
    /// The meta key under which a control keeps the input action whose keys its tip names (an empty string: the tip has the
    /// original's key hint but the element has no action, so the hint goes).
    /// </summary>
    public const string KeyActionMeta = "ui_key_action";

    /// <summary>
    /// Links a control's tip to the input action its hotkey triggers: the trailing key hint of the tip text (the original's
    /// <c>(S)</c>) shows the keys bound to <paramref name="action"/> when the tip opens, so it follows a rebinding; an empty
    /// <paramref name="action"/>, or one without a key, shows no hint.
    /// </summary>
    public static void SetKeyAction(Control c, string action) => c.SetMeta(KeyActionMeta, action);

    /// <summary>
    /// <paramref name="text"/> with its key hint (<see cref="KeyHints"/>) replaced by the keys now bound to the action the
    /// <paramref name="owner"/> is linked to (<see cref="SetKeyAction"/>); the text as it is for a control that is not.
    /// </summary>
    public static string KeyHint(Control owner, string text)
    {
        if (!owner.HasMeta(KeyActionMeta)) return text;
        var action = owner.GetMeta(KeyActionMeta).AsString();
        var keys = new List<string>();
        if (action.Length > 0 && InputMap.HasAction(action))
            foreach (var ev in InputMap.ActionGetEvents(action))
                if (InputBinding.From(ev) is { } b) keys.Add(b.Text);
        return KeyHints.Apply(text, keys);
    }

    /// <summary>
    /// A text colour as the original draws it: the four floats go into a vertex colour of one byte each, so values above 1
    /// (the dialog titles' <c>color="1.0 1.0 1.0 255"</c>) draw as 1.
    /// </summary>
    public static Color Clamped(Color c) => new(Math.Clamp(c.R, 0f, 1f), Math.Clamp(c.G, 0f, 1f), Math.Clamp(c.B, 0f, 1f), Math.Clamp(c.A, 0f, 1f));

    /// <summary>
    /// Keeps a text at its point as <c>Text::Draw</c> S 004b43c0 draws it (ui-toolkit.md §3.1, <see cref="TextPlacement"/>): the
    /// point in whole pixels from the screen's size (<paramref name="point"/>, e.g. <see cref="TextPlacement.Point"/> or
    /// <see cref="TextPlacement.CaptionPoint"/>, given the size of the label's viewport), the line aligned left, centred or
    /// right on it (<c>left</c>, <c>center</c>, <c>right</c>, <see cref="TextPlacement.LineLeft"/>) and always centred
    /// vertically on it: the line's top is the point less half the font's <c>lineHeight</c>, truncated
    /// (<see cref="TextPlacement.LabelTop"/>, <c>BuildGlyphQuads</c> S 004e2c60), so its baseline lies the font's <c>base</c>
    /// below that top in either interface font. With <paramref name="wrap"/> (<c>wrapSize</c>, <c>BuildTextInBox</c>
    /// S 004e3270) the lines wrap at its width, the first line is the one centred on the point, the next follow one line pitch
    /// apart, and the lines whose top lies below the point plus the box's height are left out.
    /// A centred or right-aligned wrapped text: [known] <c>BuildTextInBox</c> S 004e3270 stores the width of the whole string
    /// on one line (<c>GetTextWidth</c> S 004e2620, font +0x2444), and <c>BuildGlyphQuads</c> S 004e2c60 computes the start x once
    /// as the point less that width × the scale × 0.5 (centre, flag 8) or × 1 (right, flag 0x10), saves it (004e2d03) and starts
    /// every wrapped line there (004e2dbd): all lines are left-aligned at that x (<see cref="WrappedStartX"/>). Presentation only.
    /// The text is placed again when its size, its text's size, its theme or the viewport's size changes; the returned action
    /// places it again on demand.
    /// </summary>
    public static Action Anchor(Label label, Func<Vector2I, Vector2I> point, string align, Vector2? wrap = null)
    {
        label.VerticalAlignment = VerticalAlignment.Top;
        bool wrapped = wrap is { X: > 0 };
        label.HorizontalAlignment = wrapped ? HorizontalAlignment.Left
            : align switch { "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Left };
        if (wrapped)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.CustomMinimumSize = new Vector2(wrap!.Value.X, 0);
            label.Size = new Vector2(wrap.Value.X, 0);
        }
        void Place()
        {
            var font = label.GetThemeFont("font");
            int size = label.GetThemeFontSize("font_size");
            // the line box of the label's font: a bitmap font's base and lineHeight, a vector font's from UiFonts.LineBox
            float ascent = font?.GetAscent(size) ?? 0f, descent = font?.GetDescent(size) ?? label.Size.Y;
            if (wrapped && wrap!.Value.Y > 0)
            {
                float pitch = ascent + descent + label.GetThemeConstant("line_spacing");
                int lines = (int)MathF.Floor(wrap.Value.Y / Math.Max(1f, pitch) + 0.5f) + 1;
                if (label.MaxLinesVisible != lines) label.MaxLinesVisible = lines;
            }
            // a Control never shrinks to a smaller minimum size by itself: a label measured once with the fallback font
            // (before its theme reached it) would keep that larger box; a single line is as large as its text
            if (!wrapped && label.Size != label.GetCombinedMinimumSize()) label.Size = label.GetCombinedMinimumSize();
            var at = point(ScreenOf(label));
            // a wrapped text's lines all start where its whole string would start on one line (WrappedStartX)
            float whole = wrapped && font is not null ? font.GetStringSize(label.Text, HorizontalAlignment.Left, -1, size).X : label.Size.X;
            int x = TextPlacement.LineLeft(at.X, whole, align);
            // a stylebox's top margin would push the line down: the label starts that much higher
            float margin = label.GetThemeStylebox("normal")?.GetMargin(Side.Top) ?? 0f;
            label.Position = new Vector2(x, TextPlacement.LabelTop(at.Y, ascent, descent) - margin);
        }
        Viewport? viewport = null;
        void Watch()
        {
            if (viewport is not null || !label.IsInsideTree()) return;
            viewport = label.GetViewport();
            viewport.SizeChanged += Place;
        }
        label.Resized += Place;
        label.MinimumSizeChanged += Place;
        label.ThemeChanged += Place;
        label.TreeEntered += () =>
        {
            Watch();
            Place();
        };
        label.TreeExiting += () =>
        {
            if (viewport is not null) viewport.SizeChanged -= Place;
            viewport = null;
        };
        Watch();
        Place();
        return Place;
    }

    /// <summary>
    /// <see cref="Anchor(Label, Func{Vector2I, Vector2I}, string, Vector2?)"/> at a point of the layout in pixels (a text's
    /// <c>pos</c> and <c>offset</c>, <see cref="TextPlacement.Point"/>).
    /// </summary>
    public static Action Anchor(Label label, Vector2 pos, Vector2 offset, string align, Vector2? wrap = null) =>
        Anchor(label, screen => TextPlacement.Point(pos, offset, screen), align, wrap);

    /// <summary>
    /// The screen a text's place is a fraction of (<c>Gfx_GetScreenWidth</c> / <c>Gfx_GetScreenHeight</c> in
    /// <c>Text::Draw</c> S 004b43c0): the size of the control's viewport, the layouts' reference screen (<see cref="Screen"/>'s
    /// default, 1024 × 768) while it is in none.
    /// </summary>
    public static Vector2I ScreenOf(Control c)
    {
        var size = c.IsInsideTree() ? c.GetViewportRect().Size : new Vector2(1024, 768);
        return new Vector2I(Math.Max(1, (int)size.X), Math.Max(1, (int)size.Y));
    }

    /// <summary>
    /// The x every line of a wrapped text starts at (<c>BuildGlyphQuads</c> S 004e2c60, 004e2c90-004e2cc7): the point, less half
    /// (centre) or all (right) of the whole string's single-line width.
    /// </summary>
    public static float WrappedStartX(float at, string align, float wholeWidth) => align switch
    {
        "center" => at - wholeWidth * 0.5f,
        "right" => at - wholeWidth,
        _ => at,
    };
}

/// <summary>
/// A picture, label or container of a layout (<c>picture</c>, <c>label</c>, <c>container</c>, and the kinds the remake builds as
/// plain objects, <see cref="UiWidgetKinds.Base"/>): a plain control with its shape and text (<see cref="UiBuilder.SetupPlain"/>).
/// A mod's kind may derive from it.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public partial class UiNode : Control, IUiWidget, IUiTipOwner
{
    /// <summary>
    /// The widget's text is a label's (<c>controltype="label"</c>: left-aligned in <c>Subline_Garamond</c> when its layout names
    /// neither, <see cref="UiElement.Text"/>).
    /// </summary>
    public bool IsLabel { get; init; }

    /// <summary>
    /// Sets the widget up from its element (<see cref="UiBuilder.SetupPlain"/>); a kind of its own adds its members after the base.
    /// </summary>
    public virtual void Setup(UiBuilder ui, UiElement e) => ui.SetupPlain(this, e, IsLabel);

    // the text label once found (Label); the child count when it was looked for and the widget had none
    Label? label;
    int childrenWithoutLabel = -1;

    /// <summary>
    /// The text label (the child <c>Text</c>, <see cref="UiBuilder.Text"/>), when the widget has a text. The interface reads it
    /// every frame (a statistics row's counts), so the label is kept once found and looked up by name again only when the kept
    /// one was freed or left the widget, and a widget without one looks again only when its children changed in number.
    /// </summary>
    [Sadk.Engine.HotPath]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Sadk.HotPath", "SADK1004",
        Justification = "looked up by name only when no label is kept and the children changed: once per widget")]
    public Label? Label
    {
        get
        {
            if (IsInstanceValid(label) && label!.GetParent() == this) return label;
            int children = GetChildCount();
            if (label is null && children == childrenWithoutLabel) return null;
            label = GetNodeOrNull<Label>("Text");
            childrenWithoutLabel = label is null ? children : -1;
            return label;
        }
    }

    /// <summary>
    /// The shape drawn, when the widget has one.
    /// </summary>
    public Control? ShapeNode => GetNodeOrNull<Control>("Shape");

    public Control? MakeTip() => UiBuilder.TipFor(this, TooltipText);

    public override string _GetTooltip(Vector2 atPosition) => "";
}

/// <summary>
/// A button of a layout (<c>Button</c>, <c>PictureButton</c>, <c>RoundIngameButton</c>; ingame-ui.md §3.1.9): its pictures per
/// state on the shape's texture (<see cref="UiButtonMappings"/>: <c>mapping</c>, <c>mapping_cursorover</c>,
/// <c>mapping_cursoroverandpressed</c>, <c>mapping_marked</c>), the <c>&lt;background&gt;</c> drawn over it (the icon), and its
/// text centred. <see cref="Marked"/> shows the marked picture, for style 12 also while hovered or pressed.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public partial class UiButton : TextureButton, IUiWidget, IUiTipOwner
{
    Texture2D? normal, marked;
    // style 12: the marked picture wins over hover and press (Button::UpdateMapping S 004af080); the hover and pressed
    // pictures it covers while marked
    bool markedOverAll;
    Texture2D? idleHover, idlePressed;
    bool isMarked;

    /// <summary>
    /// The icon drawn over the button (<c>&lt;background&gt;</c>), when it has one.
    /// </summary>
    public TextureRect? Icon { get; private set; }

    /// <summary>
    /// The text label, when the button has a text.
    /// </summary>
    public Label? Label { get; private set; }

    /// <summary>
    /// The icon the layout gives (shown again when the button is cleared).
    /// </summary>
    public Texture2D? DefaultIcon { get; private set; }

    /// <summary>
    /// The button's tip popup (<see cref="UiBuilder.TipFor"/>); a button kind with its own popup overrides it.
    /// </summary>
    public virtual Control? MakeTip() => UiBuilder.TipFor(this, TooltipText);

    public override string _GetTooltip(Vector2 atPosition) => "";

    /// <summary>
    /// Sets the button up from its element once it stands in its parent (<see cref="UiBuilder.Build"/>); a button kind of its
    /// own adds its members after the base.
    /// </summary>
    public virtual void Setup(UiBuilder ui, UiElement e)
    {
        IgnoreTextureSize = true;
        StretchMode = StretchModeEnum.Scale;
        FocusMode = FocusModeEnum.None;
        MouseFilter = MouseFilterEnum.Stop;
        Style = e.Int("type", UiButtonMappings.DefaultStyle);
        var shapeTexture = e.Child("shape").Attr("texture");
        var mappings = UiButtonMappings.Of(e);
        normal = ui.Picture(shapeTexture, mappings.Normal);
        TextureNormal = normal;
        TextureHover = ui.Picture(shapeTexture, mappings.Hover) ?? normal;
        TexturePressed = ui.Picture(shapeTexture, mappings.Pressed) ?? TextureHover;
        marked = ui.Picture(shapeTexture, mappings.Marked);
        markedOverAll = mappings.MarkedOverAll;
        var background = e.Child("background");
        if (background.Exists)
        {
            DefaultIcon = ui.Picture(background.Attr("texture") ?? shapeTexture, background.Attr("mapping"));
            Icon = new TextureRect
            {
                Name = "Icon", Texture = DefaultIcon, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
            };
            Icon.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(Icon);
        }
        if (e.Text() is { } text) Caption(ui, e, text);
        // Button::OnClicked S 004b12d0: every click sounds uiClick0 (before the parent and the observers hear it)
        Pressed += () => { if (ClickSound) Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Click); };
    }

    /// <summary>
    /// Whether a click plays <c>uiClick0</c> (<c>Button::OnClicked</c> S 004b12d0, the primary vtable's slot 34); false for a
    /// class whose slot 34 is empty, e.g. the sacrifice bar's incoming row (<c>SacrificePanelButtonAntiBuff</c>, vtable 007f3414:
    /// S 005657b0), or does not call it, e.g. the temple's sacrifice button (<c>SacrificeButton::OnClicked</c> S 0062f390).
    /// </summary>
    public bool ClickSound { get; set; } = true;

    /// <summary>
    /// The button's style (<c>type</c>; 12 when the layout gives none, <c>Button::LoadFromXml</c> S 004b01a1), which decides its
    /// caption's font, place and colours.
    /// </summary>
    public int Style { get; private set; } = 12;

    // the caption's fonts idle and while the cursor is over the button or presses it (the Focus states 1 and 2), and the
    // colours the style draws it in (null: the text's own)
    string? fontIdle, fontActive;
    Color? colourIdle, colourActive;

    /// <summary>
    /// The caption as the original lays it out and draws it (ui-toolkit.md §3.4): <c>LayoutCaption</c> S 004afa10 puts the text
    /// at the button's centre, 0.001 of the screen height higher, then moves it by the style (styles 1 to 3 and 7 to 11:
    /// <c>Subline_Garamond</c>, 1 pixel down; 4 and 5: <c>Subline_Garamond</c> left-aligned at x = 32, 4 pixels down; 0 and
    /// the other numbers: <c>Body_Arial</c>, 0.002 of the screen height up; 12: no change); the text's <c>offset</c> applies
    /// on top (its <c>pos</c> is replaced), in the original's arithmetic (<see cref="TextPlacement.CaptionPoint"/>, the screen
    /// being the viewport's size). <c>Draw</c> S 004afd10 colours it (229, 209, 196) idle and white while hovered or
    /// pressed, style 4 grey 0.75 and white, style 12 in the text's colour; style 6 draws no caption. Style 12 draws in the
    /// button's <c>font</c>, while hovered or pressed in its <c>font_cursorover</c> (the <c>font</c> when it names none),
    /// else in the text's font, else <c>Body_Arial</c>.
    /// </summary>
    void Caption(UiBuilder ui, UiElement e, UiText text)
    {
        // the style's look (UiButtonStyles: the original's numbers, or a mod's)
        var style = UiButtonStyles.Of(Style);
        var label = new Label { Name = "Text", Text = text.Content, MouseFilter = MouseFilterEnum.Ignore, Uppercase = text.Upper, Visible = !style.CaptionHidden };
        AddChild(label);
        Label = label;
        string align = style.Align ?? text.Align;
        if (style.Font is { } font) fontIdle = fontActive = font;
        else
        {
            fontIdle = e.Attr("font") ?? text.Font;
            fontActive = e.Attr("font_cursorover") ?? fontIdle;
        }
        (colourIdle, colourActive) = (style.Colour, style.ColourActive);
        UiFonts.StyleLayout(label, fontIdle);
        // style 12 keeps the text's colour (and what code sets later, a good button's count colours)
        if ((colourIdle ?? (text.Colour is { } own ? UiBuilder.Clamped(own) : null)) is { } c) label.SelfModulate = c;
        // the caption's point per style, from the button's size when it is laid out (LayoutCaption runs only from Create
        // S 004b0280 and LoadFromXml S 004afed0)
        // [TODO] S 004afa10: LayoutCaption also places the widget's own second text (Object +0x3c, Body_Arial) right-aligned
        // at x 0 and the caption's y; Button::Draw S 004afd10 draws only the caption, that second text only through
        // Object::Render for style 7, and the remake builds no such text for a button
        var size = Size;
        UiBuilder.Anchor(label, screen => TextPlacement.CaptionPoint(size, style, text.Offset, screen), align, text.Wrap);
        void Lit() => SetCaptionState(GetDrawMode() is DrawMode.Hover or DrawMode.Pressed or DrawMode.HoverPressed);
        MouseEntered += Lit;
        MouseExited += Lit;
        ButtonDown += () => SetCaptionState(true);
        ButtonUp += Lit;
    }

    bool captionActive;

    void SetCaptionState(bool active)
    {
        if (Label is null || active == captionActive) return;
        captionActive = active;
        var font = active ? fontActive : fontIdle;
        if (font != (active ? fontIdle : fontActive)) UiFonts.StyleLayout(Label, font);
        if ((active ? colourActive : colourIdle) is { } c) Label.SelfModulate = c;
    }

    /// <summary>
    /// The marked picture is shown (a toggled button, the chosen tab); for style 12 also while hovered or pressed
    /// (<c>Button::UpdateMapping</c> S 004af080 asks <c>marked</c> first).
    /// </summary>
    public bool Marked
    {
        get => isMarked;
        set
        {
            bool was = isMarked;
            isMarked = value;
            TextureNormal = value && marked is not null ? marked : normal;
            if (!markedOverAll || was == value) return;
            if (value)
            {
                (idleHover, idlePressed) = (TextureHover, TexturePressed);
                TextureHover = TexturePressed = TextureNormal;
            }
            else (TextureHover, TexturePressed) = (idleHover, idlePressed);
        }
    }

    /// <summary>
    /// The pictures of the button's normal and marked state, for a tab control that sets its own.
    /// </summary>
    public void SetPictures(Texture2D? normalPicture, Texture2D? markedPicture)
    {
        bool wasMarked = isMarked;
        Marked = false;
        normal = normalPicture;
        marked = markedPicture;
        TextureHover = normalPicture;
        TexturePressed = markedPicture ?? normalPicture;
        Marked = wasMarked;
    }
}

/// <summary>
/// One entry of a good list (<c>ai::ui::GoodListEntry</c>, 0x38 bytes; S 0064a3b0, S 0064a150, S 006308b0): the good, the
/// counts (amount, maximum, the extra count after a <c>+</c>), the indicator flags, the unit the button focuses (null: none, the
/// default entry's unique −1, <c>GoodListEntry::Init</c> S 0062fdc0), the unit's progress (−1 none). <see cref="NotAvailable"/>
/// is the original's <c>goodNotAvailable</c> icon (<c>templates.xml</c> <c>goodIngameButton</c>), shown while the arrow is not.
/// </summary>
[Sadk.Engine.ModApi]
public readonly record struct GoodSlot(Sadk.Engine.Registry.RegistryEntry? Good, int Amount = 0, int Max = 0, int Extra = 0, bool Arrow = false,
    bool NotAvailable = false, bool Moving = false, bool Working = false, Sadk.Engine.Simulation.EntityId? Unit = null)
{
    /// <summary>
    /// A soldier in a fight (entry <c>+0x27</c>, <c>GoodListEntry::InitFromSettler</c> S 0062fed0): the "fighting" mark, which
    /// hides "moving".
    /// </summary>
    public bool Fighting { get; init; }

    /// <summary>
    /// A soldier paired for an exchange (entry <c>+0x26</c>, S 0062fed0): the "upgrading" mark.
    /// </summary>
    public bool Upgrading { get; init; }

    /// <summary>
    /// A soldier's life ratio (entry <c>+0x2c</c>, S 0062fed0), −1 for none: a value of 0 or more shows the button's health bar.
    /// </summary>
    public float Progress { get; init; } = -1f;

    /// <summary>
    /// The kind of the button's rich tip (entry <c>+0x30 tooltipKind</c>): the good tip (<c>GoodListEntry::Init</c> S 0062fdc0,
    /// kind 2), the soldier tip for an entry made from a settler (<c>InitFromSettler</c> S 0062fed0, kind 3, with <see cref="Unit"/>
    /// as its data).
    /// </summary>
    public string TipKind { get; init; } = RichTipKinds.Good;

    /// <summary>
    /// The rich tip's data (<c>GoodButton::SetEntry</c> S 00630530): the unit for a soldier tip with a valid unit, else the good.
    /// </summary>
    public object? TipData => TipKind == RichTipKinds.Soldier && Unit is { IsValid: true } unit ? unit : Good;

    /// <summary>
    /// The count text of <c>GoodButton::SetEntry</c> S 00630530 when the list shows counts: <c>amount/max</c> with a maximum,
    /// else <c>amount+extra</c> (a signed extra keeps its own sign) with an extra, else <c>amount</c>; and its colour: full
    /// (green) when the amount reaches the maximum, empty (red) below it or when nothing is there, normal otherwise.
    /// </summary>
    public (string Text, CountColour Colour) Count()
    {
        if (Max >= 1) return ($"{(uint)Amount}/{(uint)Max}", Amount == Max ? CountColour.Full : CountColour.Empty);
        if (Extra == 0) return ($"{(uint)Amount}", Amount < 1 ? CountColour.Empty : CountColour.Normal);
        return ($"{(uint)Amount}{(Extra < 1 ? "" : "+")}{(uint)Extra}", Amount + Extra < 1 ? CountColour.Empty : CountColour.Normal);
    }
}

/// <summary>
/// The colours of a good button's count (<c>GoodButton::ctor</c> S 0062fff0).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public enum CountColour
{
    Normal,
    Full,
    Empty,
}

/// <summary>
/// A good button (<c>nMenu::GoodButton</c>, template <c>goodIngameButton</c>): the good's icon over the button, the count text
/// and the indicator pictures <c>arrow</c>, <c>notAvailable</c>, <c>moving</c>, <c>working</c> (<c>upgrading</c> and
/// <c>fighting</c> are built and stay hidden here).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public partial class UiGoodButton : UiButton
{
    /// <summary>
    /// The count colours (<c>GoodButton::ctor</c> S 0062fff0: full 0 1 0 1, empty 1 0 0 1, normal 1 0.81 0.62 1).
    /// </summary>
    public static Color FullColour => new(0f, 1f, 0f, 1f);
    public static Color EmptyColour => new(1f, 0f, 0f, 1f);
    public static Color NormalColour => new(1f, 0.81f, 0.62f, 1f);

    readonly Dictionary<string, Control> indicators = new(StringComparer.Ordinal);

    /// <summary>
    /// The entry shown; null when cleared.
    /// </summary>
    public GoodSlot? Entry { get; private set; }

    /// <summary>
    /// The picture of an empty button (<c>GoodButton::Clear</c> S 006309b0 applies <c>IconConfig</c>'s empty good icon,
    /// <c>iconconfig.xml &lt;Goods&gt;&lt;EmptyGood&gt;</c>); null keeps the layout's icon.
    /// </summary>
    public Texture2D? EmptyIcon { get; set; }

    public override void Setup(UiBuilder ui, UiElement e)
    {
        base.Setup(ui, e);
        foreach (var name in new[] { "arrow", "notAvailable", "upgrading", "moving", "fighting", "working" })
        {
            var member = e.Child(name);
            if (!member.Exists) continue;
            var c = ui.Build(member, this, Size, "picture");
            c.Visible = false;
            indicators[name] = c;
        }
        // the health bar (template progressbarSmallestGreen), shown for an entry with a progress
        if (e.Child("health") is { Exists: true } health)
        {
            var bar = ui.Build(health, this, Size, "progressbar");
            bar.Visible = false;
            indicators["health"] = bar;
        }
        if (Label is not null) Label.Text = "";
    }

    /// <summary>
    /// <c>GoodButton::SetEntry</c> S 00630530: the count (when <paramref name="showCount"/>) or no text, the indicators (the arrow
    /// hides "not available"), the tip (the entry's rich tip, <see cref="GoodSlot.TipKind"/>, with the good's name as its
    /// description) and the icon.
    /// </summary>
    public void Set(GoodSlot entry, bool showCount, Texture2D? icon, string? tooltip)
    {
        Entry = entry;
        if (Label is not null)
        {
            if (showCount)
            {
                var (text, colour) = entry.Count();
                Label.Text = text;
                Label.SelfModulate = colour switch { CountColour.Full => FullColour, CountColour.Empty => EmptyColour, _ => NormalColour };
            }
            else Label.Text = "";
        }
        Show("notAvailable", entry.NotAvailable && !entry.Arrow);
        Show("arrow", entry.Arrow);
        Show("moving", entry.Moving && !entry.Fighting);
        Show("working", entry.Working);
        Show("upgrading", entry.Upgrading);
        Show("fighting", entry.Fighting);
        Show("health", entry.Progress >= 0f);
        if (entry.Progress >= 0f && indicators.GetValueOrDefault("health") is UiProgress bar) bar.Value = entry.Progress;
        UiTips.SetProvider(this, entry.TipKind, entry.TipData);
        TooltipText = tooltip ?? "";
        if (Icon is not null) Icon.Texture = icon ?? DefaultIcon;
    }

    /// <summary>
    /// <c>GoodButton::UpdateArrowFromGoodFlags</c> S 0062fd30: the arrow shows whether the store collects the good.
    /// </summary>
    public void SetArrow(bool on) => Show("arrow", on);

    /// <summary>
    /// An empty button (<c>GoodButton::Clear</c> S 006309b0): no good, no text, no indicators, no tip (the default provider with
    /// an empty description), the empty picture.
    /// </summary>
    public void Clear()
    {
        Entry = null;
        if (Label is not null) Label.Text = "";
        foreach (var c in indicators.Values) c.Visible = false;
        UiTips.ClearProvider(this);
        TooltipText = "";
        if (Icon is not null) Icon.Texture = EmptyIcon ?? DefaultIcon;
    }

    /// <summary>
    /// Whether an indicator is shown.
    /// </summary>
    public bool Shows(string indicator) => indicators.TryGetValue(indicator, out var c) && c.Visible;

    /// <summary>
    /// Shows or hides an indicator picture of the button's template (<c>arrow</c>, <c>notAvailable</c>, <c>upgrading</c>,
    /// <c>moving</c>, <c>fighting</c>, <c>working</c>, <c>health</c>) until the button is written again (<see cref="Set"/>,
    /// <see cref="Clear"/>); false when the template has no such indicator.
    /// </summary>
    public bool SetIndicator(string indicator, bool on)
    {
        if (!indicators.TryGetValue(indicator, out var c)) return false;
        c.Visible = on;
        return true;
    }

    void Show(string name, bool on)
    {
        if (indicators.TryGetValue(name, out var c)) c.Visible = on;
    }
}

/// <summary>
/// A good list (<c>nMenu::GoodList</c>, template <c>goodList</c>; S 006494d0, S 0064b2bd, S 00649100): good buttons from the member
/// <c>items</c> (<c>GoodList::LoadFromXml</c> S 0064b270: <c>count</c> sets the number first, then every button loads
/// <c>items</c> and, with <c>itemsPerLine</c> below 1, also its own member <c>item&lt;i&gt;</c>). [known] <c>GoodList::LayoutItems</c>
/// S 00649370: with <c>itemsPerLine</c> above 0, item <c>k</c> at <c>(itemsOffsetX + (k mod itemsPerLine) · itemsSpreadX,
/// itemsOffsetY + (k div itemsPerLine) · itemsSpreadY)</c>; below 1 nothing is placed and each button keeps its own layout
/// place. <c>collapse</c> shows the counts (default on, a box's constructor may switch it off first), <c>sort</c> sorts the
/// entries, <c>count</c> sets the number of buttons.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed partial class UiGoodList : Control
{
    readonly List<UiGoodButton> items = new();
    UiBuilder? ui;
    UiElement? element;
    Vector2 offset, spread;
    int perLine;

    /// <summary>
    /// The counts are shown (<c>aggregate</c>, +0x1ad).
    /// </summary>
    public bool ShowCounts { get; set; } = true;

    public IReadOnlyList<UiGoodButton> Items => items;

    /// <summary>
    /// The picture of its empty buttons (<see cref="UiGoodButton.EmptyIcon"/>).
    /// </summary>
    public Texture2D? EmptyIcon
    {
        get => emptyIcon;
        set
        {
            emptyIcon = value;
            foreach (var b in items) b.EmptyIcon = value;
        }
    }

    Texture2D? emptyIcon;

    /// <summary>
    /// A button was clicked: its index.
    /// </summary>
    public event Action<int>? Clicked;

    /// <summary>
    /// Builds the list of <paramref name="e"/> under <paramref name="parent"/>; <paramref name="showCounts"/> is the box
    /// constructor's value before the layout's <c>collapse</c>; <paramref name="count"/> the number of buttons when the layout
    /// gives none.
    /// </summary>
    public static UiGoodList Build(UiBuilder ui, UiElement e, Control parent, Vector2 parentSize, bool showCounts, int count)
    {
        var list = new UiGoodList { Name = e.Name, MouseFilter = MouseFilterEnum.Ignore };
        ScriptHold.Keep(list);
        var r = e.Rect(parentSize, ui.Screen);
        list.Position = r.Position;
        list.Size = r.Size;
        list.ui = ui;
        list.element = e;
        list.ShowCounts = e.Bool("collapse", showCounts);
        list.offset = new Vector2(e.Int("itemsOffsetX", 0), e.Int("itemsOffsetY", 0));
        list.spread = new Vector2(e.Int("itemsSpreadX", 0), e.Int("itemsSpreadY", 0));
        list.perLine = e.Int("itemsPerLine", 0);
        parent.AddChild(list);
        list.Resize(e.Int("count", count));
        list.LayoutItems();
        return list;
    }

    /// <summary>
    /// The number of buttons (<c>GoodList::SetItemCount</c> S 00649630), laid out again when <paramref name="layout"/>.
    /// </summary>
    /// <param name="n">the number of buttons</param>
    /// <param name="layout">run <c>LayoutItems</c> after (the original's <c>doLayout</c>)</param>
    public void SetCount(int n, bool layout = true)
    {
        if (items.Count == n) return;
        Resize(n);
        if (layout) LayoutItems();
    }

    // the buttons made from the member items (and item<k> when itemsPerLine is below 1). A deviation: SetItemCount S 00649630
    // makes the buttons it adds after the load as bare GoodButtons (ctor + InitAndAttachToParent, no XML); the remake builds
    // every button from the layout, so a list that grows later shows its buttons as laid out
    void Resize(int n)
    {
        if (ui is null || element is null) return;
        var template = element.Child("items");
        while (items.Count > n)
        {
            items[^1].QueueFree();
            items.RemoveAt(items.Count - 1);
        }
        while (items.Count < n)
        {
            int k = items.Count;
            var own = element.Child($"item{k}");
            var e = perLine < 1 && own.Exists ? template.Then(own) : template;
            var b = (UiGoodButton)ui.Build(e, this, Size, "goodbutton");
            b.Name = $"item{k}";
            b.EmptyIcon = emptyIcon;
            b.Pressed += () => Clicked?.Invoke(k);
            items.Add(b);
        }
    }

    /// <summary>
    /// <c>GoodList::LayoutItems</c> S 00649370: the grid by <c>itemsPerLine</c> (nothing below 1).
    /// </summary>
    public void LayoutItems()
    {
        if (perLine < 1) return;
        var at = offset;
        int col = 0;
        foreach (var b in items)
        {
            b.Position = at;
            if (++col == perLine)
            {
                at = new Vector2(offset.X, at.Y + spread.Y);
                col = 0;
            }
            else at = new Vector2(at.X + spread.X, at.Y);
        }
    }

    /// <summary>
    /// <c>GoodList::SetEntries</c> S 00649100: entry <c>i</c> on button <c>i</c> while buttons last, the rest cleared.
    /// </summary>
    public void SetEntries(IReadOnlyList<GoodSlot> entries, Func<GoodSlot, (Texture2D? Icon, string? Tip)> look)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (i < entries.Count)
            {
                var (icon, tip) = look(entries[i]);
                items[i].Set(entries[i], ShowCounts, icon, tip);
            }
            else items[i].Clear();
        }
    }

    /// <summary>
    /// The rectangle around the visible buttons, relative to the list (<c>Object::FitToChildrenBounds</c>).
    /// </summary>
    public Rect2 VisibleBounds()
    {
        Rect2? r = null;
        foreach (var b in items)
            if (b.Visible) r = r is { } a ? a.Merge(new Rect2(b.Position, b.Size)) : new Rect2(b.Position, b.Size);
        return r ?? new Rect2();
    }
}

/// <summary>
/// A slider (<c>nUi::Slider2</c>, template <c>slider</c>; ui-toolkit.md §3.8), horizontal (the class's orientation 1, which
/// every XML slider has: [known] <c>nUi::Factory::CreateObject</c> S 004c28a0 calls <c>Slider2::Init</c> S 004d0040 (vtbl+0x88)
/// with snapCount 0 and orientation 1 at 004c2a6b, and <c>Slider2::LoadFromXml</c> S 004d04b0 reads no orientation): its track (the shape), the
/// <c>throttle</c> moved along the track for the value 0..1, the <c>leftUp</c> and <c>rightDown</c> buttons, and with
/// <c>useText</c> the value label <c>text</c>.
/// <list type="bullet">
/// <item><description>The track (<c>GetTrackStart</c> S 004cf720, <c>GetTrackEnd</c> S 004cf820) runs from the right edge of
/// <c>leftUp</c> (0 when it is hidden) to the left edge of <c>rightDown</c> (the slider's width when it is hidden) less the
/// throttle's width, so the throttle stays between the two arrows; it stands at <c>start + v · (end − start)</c>, its y kept
/// (<c>UpdateThumbPosition</c> S 004cff30).</description></item>
/// <item><description><c>SetValue</c> S 004d0200: snapped to <c>snapCount</c> steps when that is above 1, clamped to 0..1; a
/// changed value moves the throttle and, when notifying, raises <see cref="ValueChanged"/>.</description></item>
/// <item><description>A left press on the slider starts a drag that lasts until the press ends, also off the slider; while
/// it lasts <c>v = (cursor − throttle width ÷ 2 − start) ÷ (end − start)</c> (not divided when the range is 0), only while
/// the slider is visible and enabled (<c>Update</c> S 004d02f0).</description></item>
/// <item><description>The arrows step by <c>1 ÷ snapCount</c>, 1 ÷ 10 when it is 0 (<c>OnChildClicked</c> S 004d0790); the
/// wheel over the slider by ±0.1 (<c>OnMouseWheel</c> S 004d0830); a double click sets 0.5 (S 004d0770).</description></item>
/// <item><description>Hovered, the track shows <c>mapping_cursorover</c> and the throttle its own <c>mapping_cursorover</c>
/// (<c>OnMouseEnter</c> S 004cf4a0, <c>OnMouseLeave</c> S 004cf5e0; each only when that mapping is not zero).</description></item>
/// <item><description><c>UpdateValueText</c> S 004cfdf0: with <c>useText</c> the label shows <c>textFormat</c> (a C format,
/// default <c>%.0f%%</c>) of <c>textValMin + (textValMax − textValMin) · v</c>.</description></item>
/// </list>
/// </summary>
public partial class UiSlider : Control, IUiWidget
{
    TextureRect? track, throttle;
    UiButton? leftUp, rightDown;
    Label? valueText;
    Texture2D? trackNormal, trackOver, throttleNormal, throttleOver;
    bool dragging, useText;
    float value, textMin, textMax;
    int snapCount;
    string textFormat = "%.0f%%";

    /// <summary>
    /// The player holds the throttle.
    /// </summary>
    public bool Dragging => dragging;

    /// <summary>
    /// The number of snap positions (<c>snapCount</c>; 0 or 1: none). The layout's, or set by the code a slider serves when its
    /// positions follow what it shows (the player cards' scroll, <c>PlayerCardStrip</c>); the value is snapped again, without
    /// notifying.
    /// </summary>
    public int SnapCount
    {
        get => snapCount;
        set
        {
            snapCount = Math.Max(0, value);
            SetValue(this.value, notify: false);
        }
    }

    /// <summary>
    /// The arrows' step: <c>1 ÷ snapCount</c>, 1 ÷ 10 when <c>snapCount</c> is 0 (S 004d0790).
    /// </summary>
    public float Step => 1f / (snapCount == 0 ? 10 : snapCount);

    /// <summary>
    /// The value 0..1; setting it is <see cref="SetValue"/> without notifying.
    /// </summary>
    public float Value
    {
        get => value;
        set => SetValue(value, notify: false);
    }

    /// <summary>
    /// The player moved the slider: the new value.
    /// </summary>
    public event Action<float>? ValueChanged;

    /// <summary>
    /// Sets the slider up from its element (<c>Slider2::LoadFromXml</c> S 004d04b0); a kind of its own adds its members after the base.
    /// </summary>
    public virtual void Setup(UiBuilder ui, UiElement e)
    {
        MouseFilter = MouseFilterEnum.Stop;
        track = ui.Shape(this, e.Child("shape"), e) as TextureRect;
        trackNormal = track?.Texture;
        if (NonZero(e.Attr("mapping_cursorover") ?? e.Attr("mapping")) is { } trackHover) trackOver = ui.Picture(e.Child("shape").Attr("texture"), trackHover);
        var t = e.Child("throttle");
        if (t.Exists)
        {
            var r = t.Rect(Size, ui.Screen);
            var throttleTexture = t.Child("shape").Attr("texture");
            throttleNormal = ui.Picture(throttleTexture, t.Attr("mapping") ?? t.Child("shape").Attr("mapping"));
            if (NonZero(t.Attr("mapping_cursorover")) is { } throttleHover) throttleOver = ui.Picture(throttleTexture, throttleHover);
            throttle = new TextureRect
            {
                Name = "throttle", Texture = throttleNormal,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
                Position = r.Position, Size = r.Size, MouseFilter = MouseFilterEnum.Ignore,
            };
            AddChild(throttle);
        }
        if (e.Child("leftUp") is { Exists: true } l) leftUp = (UiButton)ui.Build(l, this, Size, "button");
        if (e.Child("rightDown") is { Exists: true } rd) rightDown = (UiButton)ui.Build(rd, this, Size, "button");
        if (leftUp is not null) leftUp.Pressed += () => SetValue(value - Step, notify: true);
        if (rightDown is not null) rightDown.Pressed += () => SetValue(Step + value, notify: true);
        useText = e.Bool("useText", false);
        textMin = e.Float("textValMin", 0f);
        textMax = e.Float("textValMax", 0f);
        textFormat = e.Attr("textFormat") ?? textFormat;
        if (e.Child("text") is { Exists: true } text) valueText = (ui.Build(text, this, Size, "label") as UiNode)?.Label;
        snapCount = e.Int("snapCount", 0);
        // LoadFromXml S 004d04b0: SetValue(value) and then the throttle placed, also when the value did not change
        SetValue(e.Float("value", 0f), notify: false);
        PlaceThrottle();
        MouseEntered += () => Hover(true);
        MouseExited += () => Hover(false);
    }

    static string? NonZero(string? mapping) =>
        mapping is not null && mapping.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(v => v != "0") ? mapping : null;

    void Hover(bool over)
    {
        if (track is not null && trackOver is not null) track.Texture = over ? trackOver : trackNormal;
        if (throttle is not null && throttleOver is not null) throttle.Texture = over ? throttleOver : throttleNormal;
    }

    /// <summary>
    /// <c>Slider2::SetValue</c> S 004d0200: the value snapped and clamped; false when it did not change. A change moves the
    /// throttle and, with <paramref name="notify"/>, raises <see cref="ValueChanged"/>.
    /// </summary>
    public bool SetValue(float v, bool notify)
    {
        float old = value;
        value = Snap(v, snapCount);
        if (old == value) return false;
        PlaceThrottle();
        if (notify) ValueChanged?.Invoke(value);
        return true;
    }

    /// <summary>
    /// The value <c>SetValue</c> S 004d0200 keeps of <paramref name="v"/>: with more than one snap position
    /// <c>floor(v · (snapCount − 1) + 0.5) ÷ (snapCount − 1)</c>, then clamped to 0..1.
    /// </summary>
    public static float Snap(float v, int snapCount)
    {
        if (snapCount > 1)
        {
            float steps = snapCount - 1;
            v = (float)Math.Floor(v * steps + 0.5f) / steps;
        }
        if (v < 0f) v = 0f;
        if (v > 1f) v = 1f;
        return v;
    }

    /// <summary>
    /// The throttle's track on a horizontal slider of width <paramref name="width"/>: from the right edge of <c>leftUp</c>
    /// (0 without a visible one; <c>GetTrackStart</c> S 004cf720) to the left edge of <c>rightDown</c> (the width without a
    /// visible one) less the throttle's width (<c>GetTrackEnd</c> S 004cf820).
    /// </summary>
    public static (float Start, float End) Track(Rect2? leftUp, Rect2? rightDown, float width, float throttleWidth) =>
        (leftUp is { } l ? l.Position.X + l.Size.X : 0f, (rightDown is { } r ? r.Position.X : width) - throttleWidth);

    (float Start, float End) TrackNow => Track(leftUp is { Visible: true } l ? new Rect2(l.Position, l.Size) : null,
        rightDown is { Visible: true } r ? new Rect2(r.Position, r.Size) : null, Size.X, throttle?.Size.X ?? 0f);

    /// <summary>
    /// <c>GetTrackStart</c> S 004cf720.
    /// </summary>
    public float TrackStart => TrackNow.Start;

    /// <summary>
    /// <c>GetTrackEnd</c> S 004cf820.
    /// </summary>
    public float TrackEnd => TrackNow.End;

    /// <summary>
    /// The throttle's left edge.
    /// </summary>
    public float ThrottleX => throttle?.Position.X ?? 0f;

    void PlaceThrottle()
    {
        if (throttle is not null)
        {
            var (start, end) = TrackNow;
            throttle.Position = new Vector2(start + value * (end - start), throttle.Position.Y);
        }
        // UpdateValueText S 004cfdf0: the number computed in single precision (FSTP float), widened to a double for the formatter
        if (useText && valueText is not null) valueText.Text = Printf(textFormat, (float)((textMax - textMin) * value + textMin));
    }

    /// <summary>
    /// The value text's C format of one number ([known] <c>UpdateValueText</c> S 004cfdf0 hands it with one double to the CRT
    /// formatter S 006f6ab6 into 128 bytes, then <c>Text::SetText</c> S 004b3fe0 without localisation): <c>%%</c> and <c>%f</c> with
    /// an optional precision, the only shipped format being <c>%.0f%%</c> (<c>menuoptions.xml</c>).
    /// [TODO] S 004cfdf0: the CRT's other conversions (flags, width, %e/%g/%d, the 127-character cut) are written out literally
    /// here; and whether "F" rounds a midpoint such as 12.5 as the game's MSVC 2005 runtime does needs a test against the game.
    /// </summary>
    public static string Printf(string format, double v)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < format.Length; i++)
        {
            if (format[i] != '%' || i + 1 >= format.Length)
            {
                sb.Append(format[i]);
                continue;
            }
            if (format[i + 1] == '%')
            {
                sb.Append('%');
                i++;
                continue;
            }
            int j = i + 1, precision = 6;
            if (format[j] == '.')
            {
                int k = j + 1;
                while (k < format.Length && char.IsDigit(format[k])) k++;
                precision = k > j + 1 ? int.Parse(format[(j + 1)..k], System.Globalization.CultureInfo.InvariantCulture) : 0;
                j = k;
            }
            if (j < format.Length && format[j] == 'f')
            {
                sb.Append(v.ToString("F" + precision, System.Globalization.CultureInfo.InvariantCulture));
                i = j;
            }
            else sb.Append(format[i]);
        }
        return sb.ToString();
    }

    float At(Vector2 local)
    {
        var (start, end) = TrackNow;
        float v = local.X - (throttle?.Size.X ?? 0f) * 0.5f - start;
        return end - start != 0f ? v / (end - start) : v;
    }

    // Update S 004d02f0 drags only while the slider is enabled with enabled ancestors and visible
    bool Live => IsVisibleInTree();

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            AcceptEvent();
            if (mb.Pressed && mb.DoubleClick)
            {
                SetValue(0.5f, notify: true);
                return;
            }
            dragging = mb.Pressed && Live;
            if (dragging) SetValue(At(mb.Position), notify: true);
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            AcceptEvent();
            SetValue(value + (wheel.ButtonIndex == MouseButton.WheelUp ? 0.1f : -0.1f), notify: true);
        }
        else if (e is InputEventMouseMotion mm && dragging)
        {
            AcceptEvent();
            if (Live) SetValue(At(mm.Position), notify: true);
        }
    }
}

/// <summary>
/// A tab control (<c>nUi::TabControl</c>, template <c>tabControl</c>; ingame-ui.md §3.1.9, ui-toolkit.md §3.12): <c>count</c> pages
/// <c>tab0..</c> (template <c>tabBox</c>, hidden until chosen) and buttons <c>tabButton0..</c> with the pictures
/// <c>mappingTabActive</c> and <c>mappingTabInactive</c>; <c>defaultTab</c> is shown first, at once (<c>LoadFromXml</c> S 004bad00
/// sets the fade time to 0 for it). Afterwards a page is changed with the fade <c>fadetime</c> (0.3 s in the template, linear):
/// the old page fades out, the new one fades in from 0 (<c>ApplyTabState</c> S 004b9f60). A click on the shown page's button
/// does nothing (<c>OnChildClicked</c> S 004ba120).
/// </summary>
public partial class UiTabs : Control, IUiWidget
{
    /// <summary>
    /// The layout's <c>defaultTab</c>, the page shown first (−1 without the attribute, and an index outside the pages: none).
    /// </summary>
    public int DefaultTab { get; private set; }

    /// <summary>
    /// The page fade's seconds (<c>fadetime</c>, <c>TabControl +0x2ec</c>; 0: the pages change at once).
    /// </summary>
    public float FadeTime { get; private set; }

    readonly List<Control> pages = new();
    readonly List<UiButton> buttons = new();

    public IReadOnlyList<Control> Pages => pages;
    public IReadOnlyList<UiButton> Buttons => buttons;

    /// <summary>
    /// The page shown.
    /// </summary>
    public int Active { get; private set; } = -1;

    /// <summary>
    /// A page was chosen.
    /// </summary>
    public event Action<int>? Selected;

    /// <summary>
    /// Sets the tab control up from its element (<c>TabControl::LoadFromXml</c> S 004bad00); a kind of its own adds its members after the base.
    /// </summary>
    public virtual void Setup(UiBuilder ui, UiElement e)
    {
        int count = e.Int("count", 0);
        FadeTime = e.Float("fadetime", 0f);
        var buttonTexture = e.Child("tabButton0").Child("shape").Attr("texture");
        var active = ui.Picture(buttonTexture, e.Attr("mappingTabActive"));
        var inactive = ui.Picture(buttonTexture, e.Attr("mappingTabInactive"));
        for (int i = 0; i < count; i++)
        {
            var page = ui.Build(e.Child($"tab{i}"), this, Size, "picture");
            page.Name = $"tab{i}";
            page.Visible = false;
            pages.Add(page);
        }
        for (int i = 0; i < count; i++)
        {
            int index = i;
            var b = (UiButton)ui.Build(e.Child($"tabButton{i}"), this, Size, "button");
            b.Name = $"tabButton{i}";
            if (active is not null || inactive is not null) b.SetPictures(inactive, active);
            b.Pressed += () => Click(index);
            buttons.Add(b);
        }
        // LoadFromXml S 004bad00: every page deactivated, then defaultTab at once; without the attribute −1, the current page
        // (none after the load), so no page is shown
        DefaultTab = e.Int("defaultTab", -1);
        Select(DefaultTab, notify: false, fade: false);
    }

    /// <summary>
    /// <c>TabControl::SelectTab</c> S 004ba0e0: the shown page deactivated, then page <paramref name="index"/> shown and its button
    /// marked; an index outside the pages leaves the old page deactivated and changes nothing else (as the original). With
    /// <paramref name="fade"/> the pages fade over <see cref="FadeTime"/>; without, they change at once (a panel made anew, which
    /// the original loads with the fade time 0).
    /// </summary>
    public void Select(int index, bool notify = true, bool fade = true)
    {
        ApplyTabState(Active, false, fade);
        if (!ApplyTabState(index, true, fade)) return;
        Active = index;
        if (notify) Selected?.Invoke(index);
    }

    /// <summary>
    /// <c>TabControl::OnChildClicked</c> S 004ba120: a click on a page's button shows that page with the fade, unless it is shown.
    /// </summary>
    public void Click(int index)
    {
        if (index == Active) return;
        Select(index);
    }

    /// <summary>
    /// <c>TabControl::ApplyTabState</c> S 004b9f60: the page's running fade stopped (<c>ClearAnimations</c>); deactivated, it fades
    /// out over <see cref="FadeTime"/> (or hides at once), activated, it fades in from 0 (or shows opaque at once); its button
    /// takes the active or the inactive picture. False for an index outside the pages.
    /// </summary>
    bool ApplyTabState(int index, bool active, bool fade)
    {
        if (index < 0 || index >= pages.Count) return false;
        var page = pages[index];
        UiTips.ClearAnimations(page);
        bool faded = fade && FadeTime != 0f;
        if (!active)
        {
            if (faded) UiTips.FadeOut(page, eased: false, seconds: FadeTime);
            else page.Visible = false;
        }
        else if (faded) UiTips.FadeIn(page, eased: false, seconds: FadeTime);
        else
        {
            page.Modulate = new Color(page.Modulate, 1f);
            page.Visible = true;
        }
        if (index < buttons.Count) buttons[index].Marked = active;
        return true;
    }
}

/// <summary>
/// A progress bar (<c>nUi::ProgressBar</c>, template <c>progressbar</c>; ingame-ui.md §3.1.9): the frame (its shape), the member
/// <c>bar</c> and the member <c>tip</c>.
/// <para>
/// The value starts at 0 (<c>ProgressBar::ctor</c> S 004bd280, <c>+0x760</c>), and no layout sets it (<c>LoadFromXml</c>
/// S 004bd470 reads only the bar's x and width and the tip's place). The fill is applied only when a value is written
/// (<c>UpdateFill</c> S 004bd580, whose eleven callers each write <c>+0x760</c> first): the value clamped to 0..1, the bar's
/// width set to value × its layout width (the bar's picture is drawn over that width, not cut) and the tip moved to its layout
/// x plus that width. A bar that was never written therefore shows its layout: the whole bar, the tip at its layout place.
/// The original keeps the full width as a fraction of the screen and rescales it when the viewport changes
/// (<c>ApplyViewportToStates</c> S 004bd1e0) as it does every deployment, so that it keeps its pixels ([known] <c>Root::OnViewportChanged</c> S 004914a0 /
/// <c>CGraphicDevice::UpdateViewport</c> S 004d6650: scale = old ÷ new per axis, applied to screen fractions by S 004aabb0); the remake
/// keeps it in pixels.
/// </para>
/// </summary>
public partial class UiProgress : Control, IUiWidget
{
    Control? bar, tip;
    float barWidth, tipX;
    float value;

    /// <summary>
    /// Sets the bar up from its element (<c>ProgressBar::LoadFromXml</c> S 004bd470); a kind of its own adds its members after the base.
    /// </summary>
    public virtual void Setup(UiBuilder ui, UiElement e)
    {
        ui.Shape(this, e.Child("shape"), e);
        var b = e.Child("bar");
        if (b.Exists)
        {
            bar = ui.Build(b, this, Size, "picture");
            barWidth = bar.Size.X;
        }
        var t = e.Child("tip");
        if (t.Exists)
        {
            tip = ui.Build(t, this, Size, "picture");
            tipX = tip.Position.X;
        }
    }

    /// <summary>
    /// The value last written (0 before any); writing it applies the fill (<c>UpdateFill</c> S 004bd580).
    /// </summary>
    public float Value
    {
        get => value;
        set
        {
            this.value = value;
            // UpdateFill clamps a copy: above 1 is 1, below 0 is 0 (a NaN stays NaN there; the remake draws it empty)
            float fill = float.IsNaN(value) ? 0f : Math.Clamp(value, 0f, 1f);
            if (bar is not null)
            {
                bar.Size = new Vector2(barWidth * fill, bar.Size.Y);
                bar.Visible = fill > 0f;
            }
            if (tip is not null) tip.Position = new Vector2(tipX + barWidth * fill, tip.Position.Y);
        }
    }
}

/// <summary>
/// The widget kinds of every layout (docs/remake/mods.md §14.5): a lower-case <c>controltype</c> → a new control, which every
/// <see cref="UiBuilder"/> makes for an element of that type, the same in every screen. The registry is asked first, in the current
/// scope (<see cref="Sadk.Engine.Mods.RegistrySet.Current"/>: the mod set's, or a match's or a screen's inside it), then the
/// engine's own kinds (<see cref="Base"/>, which no scope holds); an element of a kind neither knows is a plain control
/// (<see cref="UiNode"/>). core.game registers the kinds of its screens' widgets (a key binding, a sacrifice button, a clock
/// symbol, the chat; the avatars in a match's scope, which hold the match's models), core.mainmenu the main menu's (its
/// buttons, the campaign's scroller). A mod's kind is a control of its own, set up from its element when it is an
/// <see cref="IUiWidget"/>; an entry under another kind's name replaces that kind in every layout. They go with the mod.
/// <code><![CDATA[
/// ctx.Register(UiWidgetKinds.Registry, "mymod.dial", () => new DialWidget());
/// // in a layout: <speed controltype="mymod.dial" template="t_dial" … />
/// ]]></code>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class UiWidgetKinds
{
    /// <summary>
    /// The kinds by their lower-case <c>controltype</c>.
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<Func<Control>> Registry = new("engine.widgetKinds");

    /// <summary>
    /// The engine's own kinds, the original's <c>controltype</c>s whose widget lives in the engine (<c>nUi::Factory::CreateObject</c>
    /// S 004c28a0 makes the toolkit's; ui-toolkit.md §3): <c>picture</c>, <c>label</c>, <c>container</c> (<see cref="UiNode"/>),
    /// <c>button</c>, <c>picturebutton</c>, <c>roundingamebutton</c>, <c>overlaybutton</c> (<see cref="UiButton"/>),
    /// <c>goodbutton</c> (<see cref="UiGoodButton"/>), <c>slider2</c> (<see cref="UiSlider"/>), <c>sliderex</c>
    /// (<see cref="UiSliderEx"/>), <c>tabcontrol</c> (<see cref="UiTabs"/>), <c>progressbar</c> (<see cref="UiProgress"/>),
    /// <c>comboboxnew</c> and <c>dropdownmenu</c> (<see cref="UiCombo"/>), <c>listbox2</c> (<see cref="UiList"/>), <c>editex</c>
    /// (<see cref="UiEdit"/>), and the remake's <c>flash</c> (<see cref="UiFlash"/>, the fight box's members).
    /// [TODO] the original's <c>textblock</c> (<see cref="UiTextBlock"/>, which the cinematic's mission text builds by name),
    /// <c>shapedobject</c> and the lobby's <c>inventorybutton</c> are built as plain controls (<see cref="UiNode"/>), as the
    /// screens that show them draw them today.
    /// </summary>
    public static IReadOnlyDictionary<string, Func<Control>> Base { get; } = new Dictionary<string, Func<Control>>(StringComparer.Ordinal)
    {
        ["picture"] = () => new UiNode(),
        ["label"] = () => new UiNode { IsLabel = true },
        ["container"] = () => new UiNode(),
        ["textblock"] = () => new UiNode(),
        ["shapedobject"] = () => new UiNode(),
        ["inventorybutton"] = () => new UiNode(),
        ["button"] = () => new UiButton(),
        ["picturebutton"] = () => new UiButton(),
        ["roundingamebutton"] = () => new UiButton(),
        ["overlaybutton"] = () => new UiButton(),
        ["goodbutton"] = () => new UiGoodButton(),
        ["slider2"] = () => new UiSlider(),
        ["sliderex"] = () => new UiSliderEx(),
        ["tabcontrol"] = () => new UiTabs(),
        ["progressbar"] = () => new UiProgress(),
        ["comboboxnew"] = () => new UiCombo(),
        ["dropdownmenu"] = () => new UiCombo(),
        ["listbox2"] = () => new UiList(),
        ["editex"] = () => new UiEdit(),
        [UiFlash.Kind] = () => new UiFlash(),
    };

    /// <summary>
    /// A new control of the kind: the registry's entry in the current scope, else the engine's (<see cref="Base"/>), else a plain
    /// control (null or an unknown kind).
    /// </summary>
    public static Control Create(string? kind)
    {
        if (kind is null) return new UiNode();
        if (Registry.Current.TryGet(kind, out var make) || Base.TryGetValue(kind, out make)) return make();
        return new UiNode();
    }

    /// <summary>
    /// Whether a kind is known: registered in the current scope or the engine's own.
    /// </summary>
    public static bool Knows(string kind) => Registry.Current.Contains(kind) || Base.ContainsKey(kind);
}
