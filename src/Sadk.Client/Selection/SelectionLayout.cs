using System.Globalization;
using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.BuildMode;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// One info box as the layout gives it (<c>menuingame.xml &lt;selection&gt;</c>, ingame-ui.md §3.6): the shared frame
/// (<c>&lt;infoboxes&gt;</c>: deployment, picture, headline place and font, close and help buttons) with the box's own element
/// over it (its size, headline text, <c>focusedActionButton</c>).
/// </summary>
public sealed record InfoBoxLayout(string Element, Vector2 Size, Vector2 Offset, UiPicture? Frame, string Headline, Vector2 HeadlinePos,
    GaramondRole HeadlineFont, Color HeadlineColour, bool HeadlineUpper,
    (UiPicture? Normal, UiPicture? Hover, Vector2 Size, Vector2 Offset) Close,
    (UiPicture? Normal, UiPicture? Hover, Vector2 Size, Vector2 Offset) Help, int FocusedActionButton, XElement? Own)
{
    /// <summary>
    /// A child's deployment position in the box's own element (<c>&lt;contGoods&gt;&lt;deployment pos&gt;</c>), or null.
    /// </summary>
    public Vector2? Pos(string child) => UiLayout.Pair(Own?.Element(child)?.Element("deployment"), "pos");

    /// <summary>
    /// A child's deployment size, or null.
    /// </summary>
    public Vector2? ChildSize(string child) => UiLayout.Pair(Own?.Element(child)?.Element("deployment"), "size");

    /// <summary>
    /// A child's text content key (<c>&lt;textGoods&gt;&lt;text content&gt;</c>), or null.
    /// </summary>
    public string? Text(string child) => (string?)Own?.Element(child)?.Element("text")?.Attribute("content");

    /// <summary>
    /// A child's picture (<c>&lt;shape&gt;</c> directly or under <c>&lt;bar&gt;</c>), or null.
    /// </summary>
    public UiPicture? Shape(string child, string? sub = null)
    {
        var e = Own?.Element(child);
        if (sub is not null) e = e?.Element(sub);
        return UiLayout.Picture(e?.Element("shape"));
    }

    /// <summary>
    /// The headline's font as the layout names it (<c>&lt;infoboxes&gt;&lt;headline&gt;&lt;text font&gt;</c>: <c>Chapter_Garamond</c>).
    /// </summary>
    public string? HeadlineFontName { get; init; }

    /// <summary>
    /// The headline's alignment and offset as the layout gives them (<c>&lt;infoboxes&gt;&lt;headline&gt;&lt;text align offset&gt;</c>;
    /// <c>Text::LoadFromXml</c> S 004b46d0: a widget's text is centred and has no offset when its layout names none).
    /// </summary>
    public string HeadlineAlign { get; init; } = "center";

    public Vector2 HeadlineOffset { get; init; }
}

/// <summary>
/// The action button panel as the layout gives it (<c>&lt;actionbuttonpanel&gt;</c>, <c>&lt;actionbuttons&gt;</c>, the
/// <c>bt_action1..4</c> and <c>roundingamebutton</c> templates, the failure texts; ingame-ui.md §3.7). <c>ButtonPos</c> holds the
/// places of <c>btAction1..n</c>, as many as the layout has (the shipped one four).
/// </summary>
public sealed record ActionPanelLayout(Vector2 Size, UiPicture? Picture, Vector2[] ButtonPos, Vector2 ButtonSize, string IconTexture,
    Vector2 IconStart, Vector2 IconSize, Vector2 IconSpacing, UiPicture? HighlightGreen, UiPicture? HighlightRed, Vector2 HighlightSize,
    IReadOnlyDictionary<string, string> FailureTexts)
{
    /// <summary>
    /// The confirmation's message box element (<c>&lt;actionbuttonpanel&gt;&lt;messagebox template="messagebox"&gt;</c>, loaded by the
    /// panel and created under the panel's parent, <c>ActionButtonPanel::Create</c> S 005f06ca); null when the layout has none.
    /// </summary>
    public XElement? MessageBox { get; init; }

    /// <summary>
    /// The picture of a marked button (<c>roundingamebutton</c>'s <c>mapping_marked</c> on its shape's texture), which an
    /// unavailable action button shows (<c>ActionButton::SetAvailability</c> S 00623470: <c>Button::SetMarked</c>); null when the
    /// template has none.
    /// </summary>
    public UiPicture? Marked { get; init; }

    /// <summary>
    /// <c>roundingamebutton</c>'s <c>mapping</c>: the button shape's picture when neither marked, pressed nor hovered
    /// (<c>Button::UpdateMapping</c> S 004af080, style 0xc); null when the mapping is empty (the shipped one is 0 × 0).
    /// </summary>
    public UiPicture? Normal { get; init; }

    /// <summary>
    /// <c>roundingamebutton</c>'s <c>mapping_cursorover</c>: the shape's picture while hovered (S 004af080); null when empty.
    /// </summary>
    public UiPicture? CursorOver { get; init; }

    /// <summary>
    /// <c>roundingamebutton</c>'s <c>mapping_cursoroverandpressed</c>: the shape's picture while the left button is down on it
    /// (S 004af080: <c>event.buttonPressed[0]</c>); null when empty.
    /// </summary>
    public UiPicture? CursorOverAndPressed { get; init; }

    /// <summary>
    /// The attack slider's element (<c>&lt;actionbuttonpanel&gt;&lt;attackslider&gt;</c>, loaded by <c>AttackSlider::LoadFromXml</c>
    /// S 00624ac0); null when the layout has none.
    /// </summary>
    public XElement? AttackSlider { get; init; }
}

/// <summary>
/// Reads the info boxes and the action panel from the original's layouts; what the files lack is reported in
/// <see cref="Problems"/> and left out.
/// </summary>
public sealed class SelectionLayout
{
    public List<string> Problems { get; } = new();

    readonly Dictionary<string, InfoBoxLayout> boxes = new(StringComparer.Ordinal);

    public ActionPanelLayout? Panel { get; private set; }

    /// <summary>
    /// The layout of a box element (<see cref="IInfoBox.Element"/>), or null when the layout has none.
    /// </summary>
    public InfoBoxLayout? Box(string? element) => element is not null ? boxes.GetValueOrDefault(element) : null;

    public static SelectionLayout Read(XDocument? layout, XDocument? templates)
    {
        var l = new SelectionLayout();
        var selection = layout?.Root?.Element("selection");
        var frame = selection?.Element("infoboxes");
        if (selection is null || frame is null)
        {
            l.Problems.Add($"{UiLayout.IngameFile}: no <selection><infoboxes>; no info boxes");
            return l;
        }
        var dep = frame.Element("deployment");
        var size = UiLayout.Pair(dep, "size") ?? Vector2.Zero;
        var offset = UiLayout.Pair(dep, "offset") ?? Vector2.Zero;
        var picture = UiLayout.Picture(frame.Element("shape"));
        var head = frame.Element("headline")?.Element("text");
        var close = BuildMenuLayout.Corner(selection, frame.Element("closeButton"));
        var help = BuildMenuLayout.Corner(selection, frame.Element("helpButton"));
        int frameFocus = Int((string?)frame.Attribute("focusedActionButton")) ?? -1;
        foreach (var box in selection.Elements().Where(e => e.Name.LocalName.StartsWith("infobox", StringComparison.Ordinal) && e != frame))
        {
            var own = box.Element("deployment");
            l.boxes[box.Name.LocalName] = new InfoBoxLayout(box.Name.LocalName, UiLayout.Pair(own, "size") ?? size, offset, picture,
                (string?)box.Element("headline")?.Element("text")?.Attribute("content") ?? (string?)head?.Attribute("content") ?? "",
                UiLayout.Pair(head, "pos") ?? Vector2.Zero, UiLayout.Font((string?)head?.Attribute("font")) ?? GaramondRole.Chapter,
                UiLayout.Colour((string?)head?.Attribute("color")) ?? Colors.White, (string?)head?.Attribute("uppercase") == "true",
                close, help, Int((string?)box.Attribute("focusedActionButton")) ?? frameFocus, box)
            {
                HeadlineFontName = (string?)head?.Attribute("font"),
                HeadlineAlign = ((string?)head?.Attribute("align"))?.ToLowerInvariant() ?? "center",
                HeadlineOffset = UiLayout.Pair(head, "offset") ?? Vector2.Zero,
            };
        }
        l.Panel = ReadPanel(selection, templates, l.Problems);
        return l;
    }

    static ActionPanelLayout? ReadPanel(XElement selection, XDocument? templates, List<string> problems)
    {
        var panel = selection.Element("actionbuttonpanel");
        var icons = selection.Element("actionbuttons");
        if (panel is null || icons is null)
        {
            problems.Add($"{UiLayout.IngameFile}: no <actionbuttonpanel> or <actionbuttons>; no action buttons");
            return null;
        }
        // btAction1..n while they exist (the original loads its four by name, LoadFromXml S 005f0f00; a layout patch may give more)
        var pos = new List<Vector2>();
        string? template = null;
        for (int i = 1; panel.Element($"btAction{i}") is { } b; i++)
        {
            pos.Add(UiLayout.Pair(b.Element("deployment"), "pos") ?? Vector2.Zero);
            template ??= (string?)b.Attribute("template");
        }
        if (pos.Count < 3) problems.Add($"{UiLayout.IngameFile}: <actionbuttonpanel> has {pos.Count} btAction buttons; without three no half circle for more actions");
        // bt_action1 → roundingamebutton: the button's size, its background texture (the icons' atlas) and its highlights
        var root = templates?.Root;
        var bt = template is null ? null : root?.Element(template);
        var round = root?.Element((string?)bt?.Attribute("template") ?? "");
        var buttonSize = UiLayout.Pair(round?.Element("deployment"), "size") ?? Vector2.Zero;
        var iconTexture = (string?)round?.Element("background")?.Attribute("texture") ?? (string?)round?.Element("shape")?.Attribute("texture");
        var highlight = root?.Element((string?)round?.Element("highlightGreen")?.Attribute("template") ?? "");
        var green = UiLayout.Picture(highlight?.Element("shape"));
        // highlightRed overrides the template's picture with its own shape
        var red = UiLayout.Picture(round?.Element("highlightRed")?.Element("shape"));
        var highlightSize = UiLayout.Pair(highlight?.Element("deployment"), "size") ?? Vector2.Zero;
        if (round is null || iconTexture is null) problems.Add($"{UiLayout.TemplatesFile}: no <roundingamebutton> with a background texture; the action buttons have no icons");
        var failures = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in panel.Descendants("actionfailurecodes").Elements())
            if ((string?)e.Attribute("tag") is { } tag) failures[e.Name.LocalName] = tag;
        return new ActionPanelLayout(UiLayout.Pair(panel.Element("deployment"), "size") ?? Vector2.Zero,
            UiLayout.Picture(panel.Element("shape")), pos.ToArray(), buttonSize, iconTexture is null ? "" : UiLayout.TexturePath(iconTexture),
            UiLayout.Pair(icons, "start") ?? Vector2.Zero, UiLayout.Pair(icons, "size") ?? Vector2.Zero,
            UiLayout.Pair(icons, "spacing") ?? Vector2.Zero, green, red, highlightSize, failures)
        {
            MessageBox = panel.Element("messagebox"),
            AttackSlider = panel.Element("attackslider"),
            Marked = UiLayout.Region((string?)round?.Element("shape")?.Attribute("texture"), (string?)round?.Attribute("mapping_marked")),
            Normal = UiLayout.Region((string?)round?.Element("shape")?.Attribute("texture"), (string?)round?.Attribute("mapping")),
            CursorOver = UiLayout.Region((string?)round?.Element("shape")?.Attribute("texture"), (string?)round?.Attribute("mapping_cursorover")),
            CursorOverAndPressed = UiLayout.Region((string?)round?.Element("shape")?.Attribute("texture"),
                (string?)round?.Attribute("mapping_cursoroverandpressed")),
        };
    }

    static int? Int(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
}
