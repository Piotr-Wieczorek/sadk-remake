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
    /// The colours of the description's label and value (<see cref="UiRichTip.LabelValueColours"/>).
    /// </summary>
    public static (Color Label, Color Value) DescriptionColours => UiRichTip.LabelValueColours;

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
/// A sacrifice's icon in the sacrifice boxes and the sacrifice bar: the definition's own (<see cref="SacrificeDef.IconTexture"/>
/// and <see cref="SacrificeDef.IconRegion"/>), else the original's by name (<c>iconconfig.xml &lt;Sacrifices&gt;</c>,
/// <c>IconConfig::LoadFromXml</c> S 00611320), else [the remake's own] the large icon of its first cost good that has one, so a
/// mod's sacrifice without an icon still shows a picture (the original's button is drawn without one then).
/// </summary>
public static class SacrificeIcons
{
    /// <summary>
    /// The icon of <paramref name="def"/> (the order of the class's summary); null when none of them has one.
    /// </summary>
    public static UiPicture? Of(SacrificeDef def, GoodIcons icons)
    {
        if (Own(def) is { } own) return own;
        if (icons.OfSacrifice(def.Name) is { } original) return original;
        foreach (var cost in def.Costs)
            if (cost.Good?.Entry?.Definition is GoodDef good && icons.Of(good.Name) is { } picture)
                return picture;
        return null;
    }

    /// <summary>
    /// The definition's own icon: its texture (a name of <c>game/gfx/</c> as the layouts write one, <see cref="UiLayout.TexturePath"/>;
    /// a name with an extension other than <c>.dds</c> the file of <c>game/gfx/</c> itself) at its region; null when either is
    /// empty or the region is not four numbers with a size.
    /// </summary>
    public static UiPicture? Own(SacrificeDef def)
    {
        if (string.IsNullOrWhiteSpace(def.IconTexture) || UiLayout.Numbers(def.IconRegion) is not { Length: 4 } r || r[2] <= 0 || r[3] <= 0)
            return null;
        string texture = def.IconTexture.Trim();
        string path = System.IO.Path.HasExtension(texture) && !texture.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)
            ? $"game/gfx/{texture}" : UiLayout.TexturePath(texture);
        return new UiPicture(path, new Rect2(r[0], r[1], r[2], r[3]));
    }
}

/// <summary>
/// The tooltip of a sacrifice button (<c>nMenu::TooltipSacrifice</c>, kind 1 of <c>Tooltip::CreateByKind</c> S 0062bc70;
/// <c>ShowFor</c> S 00647740), built from <c>templates.xml &lt;tipSacrifice&gt;</c> (260 × 220): the frame
/// (<c>background</c>), the sacrifice's name (<c>lbSacrificeName</c>), the separator, the description (<c>description</c>,
/// <c>!Description:</c> in the label colour and the <c>_desc</c> text in white), up to four costs (<c>good0..3</c>: the good's
/// icon of <c>iconconfig.xml</c> and its amount in <c>goodnum</c>; the slots without a cost hidden,
/// <c>Tooltip::ApplyGoodSlots</c> S 006465e0), the running time and, for a sacrifice that needs research, the research time
/// (<see cref="SacrificeTipRules"/>). The tip host places it at the cursor's top right and fades it (<see cref="UiTipHost"/>).
/// </summary>
public sealed partial class SacrificeTip : UiRichTip
{
    public SacrificeTip() { }

    /// <param name="ui">the builder with <c>templates.xml</c></param>
    /// <param name="def">the sacrifice</param>
    /// <param name="icon">a good's icon</param>
    /// <param name="refusal">why the sacrifice cannot be ordered, a text key a mod's layer names for its own code
    /// (<see cref="SacrificeButtonLook.Refusal"/>), on a line of its own after the description [the remake's own]: the
    /// description, the parts below it and the frame grow by its lines once the tip is shown; null for none</param>
    public SacrificeTip(UiBuilder ui, SacrificeDef def, Func<GoodDef, Texture2D?> icon, string? refusal = null) : base(ui, SacrificeTipRules.Template)
    {
        Name = "SacrificeTip";
        if (Root is null) return;
        SetText("lbSacrificeName", Locale.Fetch(def.Name));
        var description = LabelValue("description", Locale.Fetch(SacrificeTipRules.DescriptionLabel), Locale.Fetch(SacrificeTipRules.DescriptionKey(def.Name)));
        if (refusal is not null && description is not null)
        {
            refusalText = Locale.Fetch(refusal);
            description.Text += $"\n[color=#{SacrificeTipRules.DescriptionColours.Label.ToHtml(false)}]{Escape(refusalText)}[/color]";
        }
        FillGoodSlots(def.Costs, 4, "good", icon);
        SetText("runningtime", SacrificeTipRules.Duration(def.Duration, Locale.Fetch));
        bool research = SacrificeTipRules.ShowsResearch(def);
        if (Find("researchtime") is UiNode researchTime)
        {
            if (researchTime.Label is { } label) label.Text = SacrificeTipRules.Duration(def.ResearchDuration, Locale.Fetch);
            researchTime.Visible = research;
        }
        if (Find("lbResearchTime") is { } researchLabel) researchLabel.Visible = research;
    }

    // the refusal's text, shown after the description; null for none
    readonly string? refusalText;

    // in the tree the description's font is known (its rich text took the layout font when its probe was ready, before this):
    // the refusal's wrapped lines make room for themselves, the parts below the description move down by as much and the
    // tip with its frame grows, before the tip host places it by its size
    public override void _Ready()
    {
        if (refusalText is null || Root is not { } root || Find("description") is not { } block
            || block.GetNodeOrNull<RichTextLabel>("Rich") is not { } rich || rich.GetThemeFont("normal_font") is not { } font)
            return;
        int size = rich.GetThemeFontSize("normal_font_size");
        float lineHeight = font.GetHeight(size), wrapped = font.GetMultilineStringSize(refusalText, HorizontalAlignment.Left, block.Size.X, size).Y;
        int lines = Math.Max(1, (int)MathF.Round(wrapped / lineHeight));
        float extra = MathF.Ceiling(lines * (lineHeight + rich.GetThemeConstant("line_separation")));
        foreach (var child in root.GetChildren())
            if (child is Control c && c != block && c.Name != "background" && c.Position.Y > block.Position.Y)
                c.Position += new Vector2(0, extra);
        block.Size += new Vector2(0, extra);
        if (root.GetNodeOrNull<Control>("background") is { } frame) frame.Size += new Vector2(0, extra);
        root.Size += new Vector2(0, extra);
        CustomMinimumSize = Size = root.Size;
    }
}
