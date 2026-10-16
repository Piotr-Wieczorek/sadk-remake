using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The texts of the sacrifice tooltip (<c>nMenu::TooltipSacrifice::ShowFor</c> S 00647740, read in the binary).
/// </summary>
public static class SacrificeTipRules
{
    /// <summary>
    /// The popup's template (<c>nMenu::Tooltip::Open</c> S 006464c0, kind 1).
    /// </summary>
    public const string Template = "tipSacrifice";

    /// <summary>
    /// The label before the description (<c>FormatLabelValue("!Description:", …)</c>).
    /// </summary>
    public const string DescriptionLabel = "!Description:";

    /// <summary>
    /// The text of a duration under 100 (<c>nMenu_Tooltip_SetDurationText</c> S 00647590).
    /// </summary>
    public const string Immediate = "!immediate";

    /// <summary>
    /// The colours of the description's label and value (<c>nMenu_Tooltip_FormatLabelValue</c> S 00646e90: the floats at
    /// S 008809a0 and S 008809b0).
    /// </summary>
    public static (Color Label, Color Value) DescriptionColours => (new Color(0.8f, 0.8f, 0.7f, 1f), new Color(1f, 1f, 1f, 1f));

    /// <summary>
    /// The description's text key: the sacrifice's name with <c>_desc</c> (<c>SacrificeProperty::GetDescTextKey</c> S 00636750).
    /// </summary>
    public static string DescriptionKey(string name) => name + "_desc";

    /// <summary>
    /// A running or research time (<c>nMenu_Tooltip_SetDurationText</c> S 00647590), in the property's tenths of a second:
    /// <c>!immediate</c> below 100, <c>-</c> from 100000, else minutes and seconds as <c>%02d:%02d</c> of the whole seconds.
    /// </summary>
    public static string Duration(int tenths, Func<string, string> text)
    {
        if (tenths >= 100000) return "-";
        if (tenths < 100) return text(Immediate);
        int seconds = tenths / 10;
        return $"{seconds / 60:00}:{seconds % 60:00}";
    }

    /// <summary>
    /// The research time and its label show only for a sacrifice with a research time above 0 (S 00647740).
    /// </summary>
    public static bool ShowsResearch(SacrificeDef def) => def.ResearchDuration > 0;
}

/// <summary>
/// The tooltip of a sacrifice button (<c>nMenu::TooltipSacrifice</c>, kind 1 of <c>Tooltip::CreateByKind</c> S 0062bc70;
/// <c>ShowFor</c> S 00647740), built from <c>templates.xml &lt;tipSacrifice&gt;</c> (260 × 220): the frame
/// (<c>background</c>), the sacrifice's name (<c>lbSacrificeName</c>), the separator, the description (<c>description</c>,
/// <c>!Description:</c> in the label colour and the <c>_desc</c> text in white), up to four costs (<c>good0..3</c>: the good's
/// icon of <c>iconconfig.xml</c> and its amount in <c>goodnum</c>; the slots without a cost hidden,
/// <c>Tooltip::ApplyGoodSlots</c> S 006465e0), the running time and, for a sacrifice that needs research, the research time
/// (<see cref="SacrificeTipRules"/>). It fades in over 0.2 s, linearly (<c>Tooltip::Open</c> S 006464c0), and stands at the
/// cursor's top right as every tip does (<see cref="UiTipWindow"/>).
/// </summary>
public sealed partial class SacrificeTip : Control
{
    readonly UiTipAlign align = UiTipAlign.TopRight;
    Font? bodyFont;
    int bodySize;

    public SacrificeTip() { }

    /// <param name="ui">the builder with <c>templates.xml</c></param>
    /// <param name="def">the sacrifice</param>
    /// <param name="icon">a good's icon</param>
    public SacrificeTip(UiBuilder ui, SacrificeDef def, Func<GoodDef, Texture2D?> icon)
    {
        Name = "SacrificeTip";
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = UiTheme.Current;
        if (ui.Templates.Template(SacrificeTipRules.Template) is not { } template)
        {
            GD.PrintErr($"core.game.select: templates.xml has no <{SacrificeTipRules.Template}>; the sacrifice tooltip is empty");
            return;
        }
        var root = ui.Build(template, this, ui.Screen, "picture");
        root.Position = Vector2.Zero;
        CustomMinimumSize = root.Size;
        Size = root.Size;
        if (Find(root, "lbSacrificeName") is UiNode { Label: { } name }) name.Text = Locale.Fetch(def.Name);
        if (Find(root, "description") is { } description) Description(description, def, template.Child("description"));
        for (int i = 0; i < 4; i++)
        {
            if (Find(root, $"good{i}") is not UiNode slot) continue;
            if (i >= def.Costs.Count || def.Costs[i].Good?.Entry?.Definition is not GoodDef good)
            {
                slot.Visible = false;
                continue;
            }
            // ApplyGoodSlots S 006465e0: the good's icon of IconConfig; without one the slot keeps the template's picture
            if (slot.ShapeNode is TextureRect picture && icon(good) is { } texture) picture.Texture = texture;
            if (Find(slot, "goodnum") is UiNode { Label: { } amount }) amount.Text = def.Costs[i].Amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (Find(root, "runningtime") is UiNode { Label: { } running }) running.Text = SacrificeTipRules.Duration(def.Duration, Locale.Fetch);
        bool research = SacrificeTipRules.ShowsResearch(def);
        if (Find(root, "researchtime") is UiNode researchTime)
        {
            if (researchTime.Label is { } label) label.Text = SacrificeTipRules.Duration(def.ResearchDuration, Locale.Fetch);
            researchTime.Visible = research;
        }
        if (Find(root, "lbResearchTime") is { } researchLabel) researchLabel.Visible = research;
    }

    static Control? Find(Control root, string name) => root.FindChild(name, true, false) as Control;

    // the text block: "<label colour>!Description: <value colour><name>_desc" (FormatLabelValue S 00646e90), wrapped in the
    // block's 240 × 100, in its font (Body_Arial) and colour
    void Description(Control block, SacrificeDef def, UiElement e)
    {
        var (labelColour, valueColour) = SacrificeTipRules.DescriptionColours;
        var rich = new RichTextLabel
        {
            Name = "Text", BbcodeEnabled = true, FitContent = false, ScrollActive = false, MouseFilter = MouseFilterEnum.Ignore,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        rich.SetAnchorsPreset(LayoutPreset.FullRect);
        if (BuildMode.BuildMenuLayout.Colour(e.Attr("color")) is { } colour) rich.SelfModulate = UiBuilder.Clamped(colour);
        string label = Locale.Fetch(SacrificeTipRules.DescriptionLabel), value = Locale.Fetch(SacrificeTipRules.DescriptionKey(def.Name));
        rich.Text = $"[color=#{labelColour.ToHtml(false)}]{Escape(label)} [/color][color=#{valueColour.ToHtml(false)}]{Escape(value)}[/color]";
        block.AddChild(rich);
        // the block's font: the layout's (a label styled so lends its theme font to the rich text)
        var probe = UiFonts.StyleLayout(new Label { Visible = false }, e.Attr("font"));
        block.AddChild(probe);
        probe.Ready += () =>
        {
            bodyFont = probe.GetThemeFont("font");
            bodySize = probe.GetThemeFontSize("font_size");
            if (bodyFont is not null) rich.AddThemeFontOverride("normal_font", bodyFont);
            if (bodySize > 0) rich.AddThemeFontSizeOverride("normal_font_size", bodySize);
            // the label's line pitch (font height plus its line spacing, the font file's pitch) for the rich text's lines
            rich.AddThemeConstantOverride("line_separation", probe.GetThemeConstant("line_spacing"));
            probe.QueueFree();
        };
    }

    static string Escape(string s) => s.Replace("[", "[lb]");

    public override void _Ready()
    {
        UiTipWindow.Attach(this);
        Modulate = new Color(1, 1, 1, 0);
        var t = CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        t.TweenProperty(this, "modulate:a", 1f, UiTips.FadeSeconds);
        UiTipWindow.Follow(this, align);
    }

    public override void _Process(double delta) => UiTipWindow.Follow(this, align);
}
