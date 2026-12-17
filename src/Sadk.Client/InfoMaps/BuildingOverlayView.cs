using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// The template <c>overlayBuilding</c> of <c>templates.xml</c> as the original's <c>nMenu::OverlayBuilding</c> loads it
/// (<c>LoadFromXml</c> S 0063ef50): the members it binds by name, the label colours and the three good-icon layouts.
/// </summary>
public sealed class BuildingOverlayLayout
{
    /// <summary>
    /// The template's element (<c>&lt;overlayBuilding&gt;</c> with its templates merged).
    /// </summary>
    public UiElement Element { get; }

    public Color Green { get; }
    public Color Orange { get; }
    public Color Red { get; }

    /// <summary>
    /// The lift fractions (<c>offsetSmall</c>, <c>offsetMedium</c>, <c>offsetLarge</c>; the constructor's defaults when missing).
    /// </summary>
    public (float Small, float Medium, float Large) Lift { get; }

    /// <summary>
    /// The good icons' layouts: start position, step and the x alignment (1 left, 3 right).
    /// </summary>
    public IReadOnlyDictionary<OverlayGoodsLayout, (Vector2 Start, Vector2 Step, int AlignX)> Goods { get; }

    /// <summary>
    /// The member <c>progressBar</c> in its two looks: <c>OverlayBuilding::LoadFromXml</c> S 0063f550 keeps the bar and tip
    /// pictures of the templates <c>progressbarGreen</c> (the construction's progress) and <c>progressbarRed</c> (the hit points)
    /// and swaps them in; the remake builds the member twice, once over each template.
    /// </summary>
    public (UiElement Green, UiElement Red) Bars { get; }

    public BuildingOverlayLayout(UiTemplates templates, System.Xml.Linq.XDocument? templatesDoc)
    {
        var root = templatesDoc?.Root;
        Element = templates.Element(root?.Element("overlayBuilding") ?? new System.Xml.Linq.XElement("overlayBuilding"));
        Green = UiLayout.Colour(Element.Attr("textColGreen")) ?? Colors.White;
        Orange = UiLayout.Colour(Element.Attr("textColOrange")) ?? Colors.White;
        Red = UiLayout.Colour(Element.Attr("textColRed")) ?? Colors.White;
        var d = InfoMapRules.DefaultLift;
        Lift = (Element.Float("offsetSmall", d.Small), Element.Float("offsetMedium", d.Medium), Element.Float("offsetLarge", d.Large));
        (Vector2, Vector2, int) Layout(string prefix) =>
            (Element.Pair(prefix + "GoodIconsStartPos") ?? Vector2.Zero, Element.Pair(prefix + "GoodIconsOffset") ?? Vector2.Zero,
             Element.Int(prefix + "GoodIconsAlignX", 0));
        Goods = new Dictionary<OverlayGoodsLayout, (Vector2, Vector2, int)>
        {
            [OverlayGoodsLayout.Construction] = Layout("construction"),
            [OverlayGoodsLayout.Production] = Layout("production"),
            [OverlayGoodsLayout.Casern] = Layout("casern"),
        };
        UiElement Bar(string template)
        {
            var member = new System.Xml.Linq.XElement(root?.Element("overlayBuilding")?.Element("progressBar") ?? new System.Xml.Linq.XElement("progressBar"));
            member.SetAttributeValue("template", template);
            return templates.Element(member);
        }
        Bars = (Bar("progressbarGreen"), Bar("progressbarRed"));
    }
}

/// <summary>
/// One building's overlay (<c>nMenu::OverlayBuilding</c>, ingame-ui.md §3.8.6, hud-panels.md §3.6.1), built from the template's
/// members (<see cref="BuildingOverlayLayout"/>) and filled from a <see cref="BuildingOverlayState"/> as
/// <c>UpdateFromBuilding</c> S 006403c0 fills it: <c>labelBG</c> (never changed), <c>hammers</c>, the name <c>label</c>,
/// <c>progressBar</c> with <c>textProductivity</c> on it (green for the construction, red for the hit points), the icons <c>ship</c> (always hidden), <c>notShooting</c>,
/// <c>noWorker</c>, <c>productionStopped</c>, <c>noCoins</c>, the soldier counts (<c>swordsMen</c>, <c>bowMen</c> with their
/// texts) and up to ten pulsing missing-good icons (<c>goodIcon</c>, S 0063fd10, S 0063f550). The members hang where
/// <c>InitAndAttachToParent</c> S 0063f550 hangs them: the bar, the name, the hammers, the five icons and the good icons on
/// <c>labelBG</c>, the soldier counts on the overlay, so each deployment resolves in that parent. The members the code never
/// shows or fills are left out: <c>exclamation0..2</c> (their atlas cells in <c>ui_buildings2008.dds</c> are empty),
/// <c>swords</c> (no code loads it and it has no <c>controltype</c>) and the <c>clocksymbol</c>: the factory creates a child
/// only from a <c>controltype</c> on the child's own element (<c>Factory::CreateChildrenFromXml</c> S 004c21d0 reads the
/// attribute from the node, before any template is applied), and this one has it only through its template <c>clock</c>,
/// so the original never creates it [known: S 004c21d0; <c>OverlayBuilding::LoadFromXml</c> S 0063ef50 binds no clock, nor do
/// its ctor S 0063e7f0 and <c>InitAndAttachToParent</c> S 0063f550]; the clock belongs to the fight overlay, whose
/// <c>clocksymbol</c> names the type itself (<c>OverlayFight::LoadFromXml</c> S 0063e450 finds it by name).
/// </summary>
public sealed partial class BuildingOverlayView : Control
{
    /// <summary>
    /// The missing-good icons an overlay has (S 0063f550: ten).
    /// </summary>
    public const int GoodIconCount = 10;

    readonly BuildingOverlayLayout layout = null!;
    readonly Dictionary<string, Control> members = new(StringComparer.Ordinal);
    readonly List<(TextureRect Icon, float Frequency)> goods = new();
    UiProgress? green, red;
    Label? label, greenText, redText, swordsText, bowsText;
    Vector2 swordsBase, bowsBase;
    Control goodParent = null!;
    // what the last Apply showed, and the sizes it placed by: an Apply that would show the same again does nothing
    bool applied;
    BuildingOverlayState shownState;
    readonly List<Texture2D?> shownMissing = new();
    readonly List<float> shownIconWidths = new();
    float shownParentWidth, shownBarHeight;
    double pulse;

    public BuildingOverlayView() { }

    public BuildingOverlayView(UiBuilder ui, BuildingOverlayLayout layout)
    {
        this.layout = layout;
        Name = "OverlayBuilding";
        MouseFilter = MouseFilterEnum.Ignore;
        var e = layout.Element;
        Size = e.Rect(Vector2.Zero, ui.Screen).Size;
        Control Member(string name, Control parent, string kind)
        {
            var c = ui.Build(e.Child(name), parent, parent.Size, kind);
            members[name] = c;
            return c;
        }
        // the parents as InitAndAttachToParent S 0063f550 makes them: labelBG under the overlay; under labelBG hammers, label,
        // progressBar (textProductivity under it), ship, notShooting, noWorker, productionStopped, noCoins and the ten good
        // icons; swordsMen and bowMen (each with its text) under the overlay. Every member's deployment is resolved in its own
        // parent: the bar (alignx center) is centred under labelBG's 134 pixels, the icons (alignx right, aligny center) stand
        // at its right end
        var bg = Member("labelBG", this, "picture");
        Member("hammers", bg, "picture");
        label = Member("label", bg, "label").GetNodeOrNull<Label>("Text");
        // the bar in its two looks, textProductivity on each
        green = ui.Build(layout.Bars.Green, bg, bg.Size, "progressbar") as UiProgress;
        red = ui.Build(layout.Bars.Red, bg, bg.Size, "progressbar") as UiProgress;
        if (green is not null) greenText = ui.Build(e.Child("textProductivity"), green, green.Size, "label").GetNodeOrNull<Label>("Text");
        if (red is not null) redText = ui.Build(e.Child("textProductivity"), red, red.Size, "label").GetNodeOrNull<Label>("Text");
        foreach (var n in new[] { "ship", "notShooting", "noWorker", "productionStopped", "noCoins" }) Member(n, bg, "picture");
        var swords = Member("swordsMen", this, "picture");
        swordsBase = swords.Position;
        swordsText = Member("textSwordsMen", swords, "label").GetNodeOrNull<Label>("Text");
        var bows = Member("bowMen", this, "picture");
        bowsBase = bows.Position;
        bowsText = Member("textBowMen", bows, "label").GetNodeOrNull<Label>("Text");
        // [TODO] S 0063f550: exclamation0..2 (made under the overlay, loaded, never shown or hidden by code) are not built:
        // their ov_exclamation* cells of ui_buildings2008.dds are empty, so they draw nothing
        goodParent = bg;
        var icon = e.Child("goodIcon");
        var iconSize = icon.Rect(bg.Size, ui.Screen).Size;
        for (int i = 0; i < GoodIconCount; i++)
        {
            var t = new TextureRect
            {
                Name = $"goodIcon{i}", Size = iconSize, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            };
            bg.AddChild(t);
            // AnimationAlphaPulse 0.8 .. 1.0 at 1 + ((rand() & 63) − 32) · 0.03125 · 0.1 Hz (S 0063f550)
            goods.Add((t, 1f + ((int)(GD.Randi() & 63) - 32) * 0.03125f * 0.1f));
        }
    }

    /// <summary>
    /// The member built for an element name, or null.
    /// </summary>
    public Control? Member(string name) => members.GetValueOrDefault(name);

    /// <summary>
    /// The label's text and colour now.
    /// </summary>
    public (string Text, Color Colour) LabelShown => (label?.Text ?? "", label?.SelfModulate ?? Colors.White);

    /// <summary>
    /// Fills the overlay; <paramref name="missing"/> are the missing goods' icons, at most ten. Called in every frame the overlay
    /// shows: when the state, the icons and the sizes it places by are those of the last call, it changes nothing.
    /// </summary>
    public void Apply(in BuildingOverlayState s, IReadOnlyList<Texture2D?> missing)
    {
        float barHeight = (green ?? red)?.Size.Y ?? 0, parentWidth = goodParent.Size.X;
        if (applied && s == shownState && barHeight == shownBarHeight && parentWidth == shownParentWidth && SameIcons(missing)) return;
        applied = true;
        shownState = s;
        shownBarHeight = barHeight;
        shownParentWidth = parentWidth;
        shownMissing.Clear();
        for (int i = 0; i < missing.Count; i++) shownMissing.Add(missing[i]);
        shownIconWidths.Clear();
        if (label is not null)
        {
            label.Text = s.Name;
            var c = s.Label switch { LabelTint.Green => layout.Green, LabelTint.Orange => layout.Orange, LabelTint.Red => layout.Red, _ => (Color?)null };
            if (c is { } colour) label.SelfModulate = s.LabelRgbOnly ? new Color(colour.R, colour.G, colour.B, label.SelfModulate.A) : colour;
        }
        Show("hammers", s.Hammers);
        Show("ship", false);
        Show("notShooting", s.NotShooting);
        Show("noWorker", s.NoWorker);
        Show("productionStopped", s.ProductionStopped);
        Show("noCoins", s.NoCoins);
        Bar(green, greenText, OverlayBar.Green, s);
        Bar(red, redText, OverlayBar.Red, s);
        Show("swordsMen", s.Soldiers);
        Show("bowMen", s.Soldiers);
        if (swordsText is not null) swordsText.Text = s.Swordsmen.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (bowsText is not null) bowsText.Text = s.Bowmen.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // without the bar the counts move up by its height [known: UpdateFromBuilding S 006403c0 at 00640bca..00640f35 hides
        // the bar for a casern (props +0xf1) and moves swordsMen and bowMen up by the bar deployment's height when it is not
        // visible; every progress-bar template is 129 × 15]
        float up = s.Bar == OverlayBar.None ? barHeight : 0;
        if (members.GetValueOrDefault("swordsMen") is { } sw) sw.Position = swordsBase - new Vector2(0, up);
        if (members.GetValueOrDefault("bowMen") is { } bw) bw.Position = bowsBase - new Vector2(0, up);
        // the missing goods [known] (UpdateMissingGoodIcons S 0063fd10): position StartPos, offset StartPos + i · Offset, the
        // layout's AlignX, in labelBG (InitAndAttachToParent S 0063f550); x by the alignment (0 none: the position; 1 left: the
        // offset; 2 centre; 3 right: the values Deployment::LoadFromXml S 004bcb80 stores for the alignx names none, left,
        // center, right; Deployment::ApplyAlignment S 004bc0b0), y the position (goodIcon has no aligny)
        var (start, step, alignX) = layout.Goods[s.GoodsLayout];
        for (int i = 0; i < goods.Count; i++)
        {
            var (icon, _) = goods[i];
            bool on = s.MissingGoods && i < missing.Count && missing[i] is not null;
            icon.Visible = on;
            if (!on) continue;
            icon.Texture = missing[i];
            var offset = start + step * i;
            float x = alignX switch
            {
                0 => start.X,
                2 => (parentWidth - icon.Size.X) * 0.5f + offset.X,
                3 => parentWidth - icon.Size.X + offset.X,
                _ => offset.X,
            };
            icon.Position = new Vector2(x, start.Y);
        }
        // the widths the icons were placed by: an icon whose size settles after its picture changed is placed again
        foreach (var (icon, _) in goods) shownIconWidths.Add(icon.Size.X);
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (!Visible) return;
        pulse += delta;
        foreach (var (icon, f) in goods)
            if (icon.Visible) icon.Modulate = new Color(1, 1, 1, 0.8f + 0.2f * (0.5f + 0.5f * MathF.Sin(2 * MathF.PI * (float)pulse * f)));
    }

    static void Bar(UiProgress? bar, Label? text, OverlayBar look, in BuildingOverlayState s)
    {
        if (bar is null) return;
        bar.Visible = s.Bar == look;
        if (!bar.Visible) return;
        bar.Value = s.BarValue;
        if (text is not null) text.Text = s.Text ?? "";
    }

    bool SameIcons(IReadOnlyList<Texture2D?> missing)
    {
        if (missing.Count != shownMissing.Count) return false;
        for (int i = 0; i < missing.Count; i++)
            if (!ReferenceEquals(missing[i], shownMissing[i])) return false;
        for (int i = 0; i < goods.Count && i < shownIconWidths.Count; i++)
            if (goods[i].Icon.Size.X != shownIconWidths[i]) return false;
        return true;
    }

    void Show(string name, bool on)
    {
        if (members.GetValueOrDefault(name) is { } c) c.Visible = on;
    }
}
