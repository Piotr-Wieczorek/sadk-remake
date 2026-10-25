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
    public SacrificeTip(UiBuilder ui, SacrificeDef def, Func<GoodDef, Texture2D?> icon) : base(ui, SacrificeTipRules.Template)
    {
        Name = "SacrificeTip";
        if (Root is null) return;
        SetText("lbSacrificeName", Locale.Fetch(def.Name));
        LabelValue("description", Locale.Fetch(SacrificeTipRules.DescriptionLabel), Locale.Fetch(SacrificeTipRules.DescriptionKey(def.Name)));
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
}
