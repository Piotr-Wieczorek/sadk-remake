using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// The kinds of the original's rich tips (<c>Tooltip::CreateByKind</c> S 0062bc70 kinds 0..4), named by their templates
/// (<c>Tooltip::Open</c> S 006464c0); the keys of <see cref="UiTips.RegisterProvider"/>.
/// </summary>
public static class RichTipKinds
{
    /// <summary>Kind 0, <c>nMenu::TooltipBuilding</c>: a building type (the build menu's buttons, the construction box's picture).</summary>
    public const string Building = "tipBuilding";

    /// <summary>Kind 1, <c>nMenu::TooltipSacrifice</c>: a sacrifice.</summary>
    public const string Sacrifice = "tipSacrifice";

    /// <summary>Kind 2, <c>nMenu::TooltipGood</c>: a good (good buttons, the goods bar, the production box's products).</summary>
    public const string Good = "tipGood";

    /// <summary>Kind 3, <c>nMenu::TooltipSoldier</c>: a soldier by its id (the garrison's buttons, the world tooltip).</summary>
    public const string Soldier = "tipSoldier";

    /// <summary>Kind 4, <c>nMenu::TooltipInfoboxBuilding</c>: a building type (the info boxes' help button).</summary>
    public const string InfoboxBuilding = "tipInfoboxBuilding";
}

/// <summary>
/// A rich tip popup (<c>nMenu::Tooltip</c>, ingame-ui.md §3.2.2): built from its template in <c>templates.xml</c>, named by its kind
/// (<c>Tooltip::Open</c> S 006464c0: <c>tipBuilding</c>, <c>tipSacrifice</c>, <c>tipGood</c>, <c>tipSoldier</c>,
/// <c>tipInfoboxBuilding</c>), with the helpers its <c>ShowFor</c> functions fill it with: texts by member name, the good slots
/// (<see cref="FillGoodSlots"/>) and the two-colour label lines (<see cref="LabelValue"/>). The tip host places and fades it
/// (<see cref="UiTipHost"/>). [known] <c>Tooltip::Open</c> S 006464c0 returns when the popup is attached, else attaches it to
/// the root, applies the kind's template (0 <c>tipBuilding</c>, 1 <c>tipSacrifice</c>, 2 <c>tipGood</c>, 3 <c>tipSoldier</c>,
/// 4 <c>tipInfoboxBuilding</c>), turns its focus off and starts a linear <c>FadeIn(0.2)</c>, which <c>Tip::Update</c> S 004b5a70
/// replaces at once (<c>ClearAnimations</c> S 004a23a0, then the eased <c>FadeIn(0.2)</c> from 0).
/// </summary>
public partial class UiRichTip : Control, IUiTipPopup
{
    /// <summary>
    /// The colours of a label line's label and value (<c>nMenu_Tooltip_FormatLabelValue</c> S 00646e90: the floats at
    /// S 008809a0 and S 008809b0).
    /// </summary>
    public static (Color Label, Color Value) LabelValueColours => (new Color(0.8f, 0.8f, 0.7f, 1f), new Color(1f, 1f, 1f, 1f));

    /// <summary>
    /// The member every good slot shows its amount in (<c>Tooltip::FillGoodSlots</c> S 00646830).
    /// </summary>
    public const string AmountMember = "goodnum";

    readonly string kind = UiTips.DefaultKind;

    public UiRichTip() { }

    /// <param name="ui">the builder with <c>templates.xml</c></param>
    /// <param name="kind">the template's name</param>
    public UiRichTip(UiBuilder ui, string kind)
    {
        this.kind = kind;
        Name = kind;
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = UiTheme.Current;
        Ui = ui;
        if (ui.Templates.Template(kind) is not { } template)
        {
            GD.PrintErr($"core.game.tip: templates.xml has no <{kind}>; its tooltip is empty");
            return;
        }
        Template = template;
        var root = Root = ui.Build(template, this, ui.Screen, "picture");
        root.Position = Vector2.Zero;
        CustomMinimumSize = root.Size;
        Size = root.Size;
    }

    public string Kind => kind;

    /// <summary>
    /// The builder the popup was made with.
    /// </summary>
    protected UiBuilder? Ui { get; }

    /// <summary>
    /// The template, null when <c>templates.xml</c> has none.
    /// </summary>
    public UiElement? Template { get; }

    /// <summary>
    /// The popup's root (the template's widget), null without a template.
    /// </summary>
    public Control? Root { get; }

    /// <summary>
    /// A member by name anywhere under the popup (<c>nUi::Object::FindObjectByName</c>).
    /// </summary>
    public Control? Find(string name) => Root?.FindChild(name, true, false) as Control;

    /// <summary>
    /// A member's text, empty when it has none.
    /// </summary>
    public string TextOf(string name) => Find(name) is UiNode { Label: { } l } ? l.Text : "";

    /// <summary>
    /// Sets a member's text (<c>nUi::Text::SetText</c>, already localised); nothing when the member or its text is missing.
    /// </summary>
    public void SetText(string name, string text)
    {
        if (Find(name) is UiNode { Label: { } l }) l.Text = text;
    }

    /// <summary>
    /// <c>Tooltip::FillGoodSlots</c> S 00646830 over <c>Tooltip::ApplyGoodSlots</c> S 006465e0: the members
    /// <c>&lt;prefix&gt;0 .. &lt;prefix&gt;N−1</c> show the goods in order: each slot is shown with the good's icon of
    /// <c>iconconfig.xml</c>; without one only the slot's mapping is set to <c>0 0 1024 1024</c> (pixels) and its texture is left
    /// as it is; its amount in <c>goodnum</c> (<c>Text::SetTextInt</c>); the slots past the list are hidden.
    /// A deviation: the original's popup is one object per kind (<c>TooltipCache_GetOrCreate</c> S 0062bfd0), so an iconless slot
    /// keeps the previous good's icon texture at that mapping; the remake makes a new popup each time, whose slot has the
    /// template's texture (<c>t_good</c>: <c>ui_ingame</c>, <c>0 0 1024 1024</c>).
    /// </summary>
    public void FillGoodSlots(IReadOnlyList<GoodAmount> goods, int slotCount, string prefix, Func<GoodDef, Texture2D?> icon)
    {
        for (int i = 0; i < slotCount; i++)
        {
            if (Find($"{prefix}{i}") is not UiNode slot) continue;
            if (i >= goods.Count)
            {
                slot.Visible = false;
                continue;
            }
            slot.Visible = true;
            if (slot.ShapeNode is TextureRect picture)
            {
                if (goods[i].Good?.Entry?.Definition is GoodDef good && icon(good) is { } texture) picture.Texture = texture;
                else if (picture.Texture is AtlasTexture { Atlas: { } atlas })
                    picture.Texture = UiBuilder.Atlas(atlas, new Rect2(0, 0, 1024, 1024));
            }
            if (Find(slot, AmountMember) is UiNode { Label: { } amount })
                amount.Text = goods[i].Amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    static Control? Find(Control root, string name) => root.FindChild(name, true, false) as Control;

    /// <summary>
    /// A two-colour line in a text block ([known] <c>nMenu_Tooltip_FormatLabelValue</c> S 00646e90: <c>&lt;r g b a&gt;</c> label
    /// <c>' '</c> <c>&lt;r g b a&gt;</c> value, the colours the floats at 008809a0 (0.8, 0.8, 0.7, 1) and 008809b0 (white); the texts
    /// already localised as the caller wants them), wrapped in the block's size, in the font of the block's element
    /// (<paramref name="font"/>, else the layout's <c>&lt;text font&gt;</c>). [inferred: laid out by a Godot rich text; how
    /// <c>nUi::TextBlock</c> (S 004b7ae0) parses the tags, wraps and spaces the lines was not compared]
    /// </summary>
    public RichTextLabel? LabelValue(string member, string label, string value, string? font = null)
    {
        if (Find(member) is not { } block || Template is null) return null;
        var e = Template.Child(member);
        var (labelColour, valueColour) = LabelValueColours;
        var rich = Rich(block, font ?? e.Attr("font") ?? e.Child("text").Attr("font"),
            BuildMode.BuildMenuLayout.Colour(e.Attr("color") ?? e.Child("text").Attr("color")));
        rich.Text = $"[color=#{labelColour.ToHtml(false)}]{Escape(label)} [/color][color=#{valueColour.ToHtml(false)}]{Escape(value)}[/color]";
        return rich;
    }

    /// <summary>
    /// A rich text filling <paramref name="block"/> in a layout font, wrapped at its width.
    /// </summary>
    public static RichTextLabel Rich(Control block, string? font, Color? colour)
    {
        var rich = block.GetNodeOrNull<RichTextLabel>("Rich") ?? new RichTextLabel
        {
            Name = "Rich", BbcodeEnabled = true, FitContent = false, ScrollActive = false, MouseFilter = MouseFilterEnum.Ignore,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        if (rich.GetParent() is null)
        {
            rich.SetAnchorsPreset(LayoutPreset.FullRect);
            block.AddChild(rich);
            // the block's font: the layout's (a label styled so lends its theme font to the rich text)
            var probe = UiFonts.StyleLayout(new Label { Visible = false }, font);
            block.AddChild(probe);
            probe.Ready += () =>
            {
                if (probe.GetThemeFont("font") is { } f) rich.AddThemeFontOverride("normal_font", f);
                if (probe.GetThemeFontSize("font_size") is > 0 and var size) rich.AddThemeFontSizeOverride("normal_font_size", size);
                // the label's line pitch (font height plus its line spacing, the font file's pitch) for the rich text's lines
                rich.AddThemeConstantOverride("line_separation", probe.GetThemeConstant("line_spacing"));
                probe.QueueFree();
            };
        }
        if (colour is { } c) rich.SelfModulate = UiBuilder.Clamped(c);
        return rich;
    }

    /// <summary>
    /// A text for a rich text label, its brackets kept as text.
    /// </summary>
    public static string Escape(string s) => s.Replace("[", "[lb]");

    /// <summary>
    /// A text table's text (<c>Localization::GetText</c>).
    /// </summary>
    protected static string Text(string key) => Locale.Fetch(key);
}
