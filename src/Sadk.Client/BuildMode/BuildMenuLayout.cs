using System.Globalization;
using System.Xml.Linq;
using Godot;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// A picture of the layout: a texture of <c>game/gfx/</c> and a region of it in pixels (ingame-ui.md §3.1.6), with the
/// nine-patch border a <c>&lt;shape border&gt;</c> gives.
/// </summary>
public sealed record UiPicture(string Texture, Rect2 Region, int Border = 0);

/// <summary>
/// What the build menu takes from the original's layouts (ingame-ui.md §3.1, §3.8.10): the info box frame every info box
/// shares (<c>menuingame.xml &lt;selection&gt;&lt;infoboxes&gt;</c>: deployment, frame picture, headline, close and help buttons
/// from the templates <c>t_infoboxclosebutton</c> / <c>t_infoboxhelpbutton</c>), the box's own element
/// <c>&lt;infoboxCreateBuilding&gt;</c> (grid attributes, headline text, <c>buildingButton</c> pictures, the tab captions and
/// sizes) and the <c>tabControl</c>, <c>tabButton</c> and <c>tabBox</c> templates of <c>templates.xml</c>. What the files do not
/// give is reported in <see cref="Problems"/> and left out; a missing grid attribute keeps the box constructor's default
/// (ingame-ui.md §3.8.10: 0 0, 80 80, 85 85), a missing <c>numItemsPerLine</c> is 0, no wrap (its default is not read yet).
/// </summary>
public sealed class BuildMenuLayout
{
    /// <summary>
    /// The layouts read.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menuingame.xml";

    public const string TemplatesFile = "game/ui/layout/templates.xml";

    public List<string> Problems { get; } = new();

    /// <summary>
    /// The box's size and its offset from the bottom centre of the screen (<c>aligny="bottom" alignx="center"</c>).
    /// </summary>
    public Vector2 Size { get; private set; }
    public Vector2 Offset { get; private set; }

    public UiPicture? Frame { get; private set; }

    /// <summary>
    /// The headline: its text (a text key), place, font and colour; shown upper case (<c>uppercase="true"</c>).
    /// </summary>
    public string Headline { get; private set; } = "";
    public Vector2 HeadlinePos { get; private set; }
    public GaramondRole HeadlineFont { get; private set; } = GaramondRole.Chapter;
    public Color HeadlineColour { get; private set; } = Colors.White;
    public bool HeadlineUpper { get; private set; }

    /// <summary>
    /// The headline's alignment and offset (<c>align</c>, <c>offset</c>; a widget's text is centred without an offset when the
    /// layout names none, <c>Text::ctor</c> S 004b3ed0).
    /// </summary>
    public string HeadlineAlign { get; private set; } = "center";
    public Vector2 HeadlineOffset { get; private set; }

    /// <summary>
    /// The close and help buttons: picture, hover picture, size, offset from the top right corner.
    /// </summary>
    public (UiPicture? Normal, UiPicture? Hover, Vector2 Size, Vector2 Offset) Close { get; private set; }
    public (UiPicture? Normal, UiPicture? Hover, Vector2 Size, Vector2 Offset) Help { get; private set; }

    /// <summary>
    /// The grid (<c>itemsOffset</c>, <c>itemsSize</c>, <c>itemsSpread</c>, <c>numItemsPerLine</c>; shipped 6 6, 56 56, 71 64,
    /// 7; the box constructor's defaults 0 0, 80 80, 85 85).
    /// </summary>
    public Vector2 ItemsOffset { get; private set; }
    public Vector2 ItemsSize { get; private set; } = new(80, 80);
    public Vector2 ItemsSpread { get; private set; } = new(85, 85);
    public int ItemsPerLine { get; private set; }

    /// <summary>
    /// A building button's pictures under the icon: with the cursor over it and when marked.
    /// </summary>
    public UiPicture? ButtonHover { get; private set; }
    public UiPicture? ButtonMarked { get; private set; }

    /// <summary>
    /// The tab control's place in the box, its buttons (caption key, place, size) and pictures, and the tab page's place,
    /// size and frame.
    /// </summary>
    public Vector2 TabsPos { get; private set; }
    public List<(string Caption, Vector2 Pos)> TabButtons { get; } = new();
    public Vector2 TabButtonSize { get; private set; }
    public GaramondRole TabFont { get; private set; } = GaramondRole.Subline;

    /// <summary>
    /// The tab buttons' caption: the button's style (<c>type</c>, 12 when it names none, <c>Button::LoadFromXml</c> S 004b01a1)
    /// and the text's offset (<c>&lt;tabButton&gt;&lt;text offset&gt;</c>), which place it (<c>Button::LayoutCaption</c>
    /// S 004afa10, <see cref="Sadk.Presentation.Ui.TextPlacement.CaptionPoint"/>).
    /// </summary>
    public int TabStyle { get; private set; } = 12;
    public Vector2 TabCaptionOffset { get; private set; }
    public string TabCaptionAlign { get; private set; } = "center";
    public UiPicture? TabActive { get; private set; }
    public UiPicture? TabInactive { get; private set; }
    public Vector2 PagePos { get; private set; }
    public Vector2 PageSize { get; private set; }
    public UiPicture? PageFrame { get; private set; }

    /// <summary>
    /// Reads the layout; null documents leave everything out (reported).
    /// </summary>
    public static BuildMenuLayout Read(XDocument? layout, XDocument? templates)
    {
        var l = new BuildMenuLayout();
        var root = layout?.Root;
        var selection = root?.Element("selection");
        var frame = selection?.Element("infoboxes");
        var box = selection?.Element("infoboxCreateBuilding");
        if (frame is null || box is null)
        {
            l.Problems.Add($"{LayoutFile}: no <selection><infoboxes> or <infoboxCreateBuilding>; the build menu has no layout");
            return l;
        }
        var dep = frame.Element("deployment");
        l.Size = Pair(dep, "size") ?? Vector2.Zero;
        l.Offset = Pair(dep, "offset") ?? Vector2.Zero;
        l.Frame = Picture(frame.Element("shape"));
        if (l.Frame is null) l.Problems.Add($"{LayoutFile}: <infoboxes><shape> missing; the box has no frame picture");

        // the frame's headline gives place and font; the box's own headline its text
        var head = frame.Element("headline")?.Element("text");
        l.HeadlinePos = Pair(head, "pos") ?? Vector2.Zero;
        l.HeadlineFont = Font((string?)head?.Attribute("font")) ?? GaramondRole.Chapter;
        l.HeadlineColour = Colour((string?)head?.Attribute("color")) ?? Colors.White;
        l.HeadlineUpper = (string?)head?.Attribute("uppercase") == "true";
        l.HeadlineAlign = ((string?)head?.Attribute("align"))?.ToLowerInvariant() ?? "center";
        l.HeadlineOffset = Pair(head, "offset") ?? Vector2.Zero;
        l.Headline = (string?)box.Element("headline")?.Element("text")?.Attribute("content") ?? "";

        l.Close = Corner(selection!, frame.Element("closeButton"));
        l.Help = Corner(selection!, frame.Element("helpButton"));

        l.ItemsOffset = Pair(box, "itemsOffset") ?? l.ItemsOffset;
        l.ItemsSize = Pair(box, "itemsSize") ?? l.ItemsSize;
        l.ItemsSpread = Pair(box, "itemsSpread") ?? l.ItemsSpread;
        l.ItemsPerLine = int.TryParse((string?)box.Attribute("numItemsPerLine"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

        var button = box.Element("buildingButton");
        var buttonTexture = (string?)button?.Element("shape")?.Attribute("texture");
        l.ButtonHover = Region(buttonTexture, (string?)button?.Attribute("mapping_cursorover"));
        l.ButtonMarked = Region(buttonTexture, (string?)button?.Attribute("mapping_marked"));

        // the tab control: the box's element over its template
        var tabs = box.Element("tabControl");
        var tabTemplate = Template(templates, (string?)tabs?.Attribute("template"));
        l.TabsPos = Pair(tabs?.Element("deployment"), "pos") ?? Vector2.Zero;
        var buttonTemplate = templates?.Root?.Element("tabButton");
        var tabTexture = (string?)buttonTemplate?.Element("shape")?.Attribute("texture");
        l.TabButtonSize = Pair(buttonTemplate?.Element("deployment"), "size") ?? Vector2.Zero;
        l.TabFont = Font((string?)buttonTemplate?.Attribute("font")) ?? GaramondRole.Subline;
        l.TabStyle = int.TryParse((string?)buttonTemplate?.Attribute("type"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tabStyle) ? tabStyle : 12;
        l.TabCaptionOffset = Pair(buttonTemplate?.Element("text"), "offset") ?? Vector2.Zero;
        l.TabCaptionAlign = ((string?)buttonTemplate?.Element("text")?.Attribute("align"))?.ToLowerInvariant() ?? "center";
        l.TabActive = Region(tabTexture, (string?)tabTemplate?.Attribute("mappingTabActive"));
        l.TabInactive = Region(tabTexture, (string?)tabTemplate?.Attribute("mappingTabInactive"));
        for (int i = 0; i < BuildMenuModel.Tabs; i++)
        {
            var caption = (string?)tabs?.Element($"tabButton{i}")?.Element("text")?.Attribute("content") ?? "";
            var pos = Pair(tabTemplate?.Element($"tabButton{i}")?.Element("deployment"), "pos") ?? Vector2.Zero;
            l.TabButtons.Add((caption, pos));
        }
        var pageTemplate = templates?.Root?.Element("tabBox");
        l.PagePos = Pair(pageTemplate?.Element("deployment"), "pos") ?? Vector2.Zero;
        l.PageSize = Pair(tabs?.Element("tab0")?.Element("deployment"), "size") ?? Pair(pageTemplate?.Element("deployment"), "size") ?? Vector2.Zero;
        l.PageFrame = Picture(pageTemplate?.Element("shape"));
        if (tabTemplate is null || buttonTemplate is null || pageTemplate is null)
            l.Problems.Add($"{TemplatesFile}: <tabControl>, <tabButton> or <tabBox> missing; the tabs are drawn without their pictures");
        return l;
    }

    // a corner button of the frame: the element's template (a sibling of the frame) gives pictures and deployment
    internal static (UiPicture?, UiPicture?, Vector2, Vector2) Corner(XElement selection, XElement? button)
    {
        var t = selection.Element((string?)button?.Attribute("template") ?? "");
        if (t is null) return (null, null, Vector2.Zero, Vector2.Zero);
        var texture = (string?)t.Element("shape")?.Attribute("texture");
        var dep = t.Element("deployment");
        return (Region(texture, (string?)t.Attribute("mapping")), Region(texture, (string?)t.Attribute("mapping_cursorover")),
                Pair(dep, "size") ?? Vector2.Zero, Pair(dep, "offset") ?? Vector2.Zero);
    }

    static XElement? Template(XDocument? templates, string? name) => name is null ? null : templates?.Root?.Element(name);

    internal static UiPicture? Picture(XElement? shape) =>
        shape is null ? null : Region((string?)shape.Attribute("texture"), (string?)shape.Attribute("mapping"),
                                      int.TryParse((string?)shape.Attribute("border"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : 0);

    // a layout's texture is looked up in [data]\gfx\ (ingame-ui.md §3.1.6); a region with no extent draws nothing
    internal static UiPicture? Region(string? texture, string? mapping, int border = 0)
    {
        var m = Numbers(mapping);
        if (texture is null || m.Length != 4 || m[2] <= 0 || m[3] <= 0) return null;
        return new UiPicture(TexturePath(texture), new Rect2(m[0], m[1], m[2], m[3]), border);
    }

    /// <summary>
    /// A layout texture's logical path: <c>game/gfx/&lt;name&gt;.dds</c>. A name that already ends in <c>.dds</c> (only the
    /// statistics' tech tree pictures, <c>menuStatistics.xml</c> <c>techtree_bavaria.dds</c>) is taken as it is [inferred: the
    /// original's code also loads interface textures by names with the extension, <c>ui_ingame4.dds</c> S 007e5b20, so both
    /// forms resolve there].
    /// </summary>
    internal static string TexturePath(string texture) =>
        texture.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? $"game/gfx/{texture}" : $"game/gfx/{texture}.dds";

    internal static Vector2? Pair(XElement? e, string attribute)
    {
        var v = Numbers((string?)e?.Attribute(attribute));
        return v.Length == 2 ? new Vector2(v[0], v[1]) : null;
    }

    internal static GaramondRole? Font(string? font) =>
        font is not null && Enum.TryParse<GaramondRole>(font.Split('_')[0], ignoreCase: true, out var role) ? role : null;

    internal static Color? Colour(string? text)
    {
        var c = Numbers(text);
        return c.Length == 4 ? new Color(c[0], c[1], c[2], c[3]) : null;
    }

    static float[] Numbers(string? text) =>
        (text ?? "").Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN)
            .Where(v => !float.IsNaN(v)).ToArray();
}

/// <summary>
/// The building icons of <c>iconconfig.xml &lt;Buildings&gt;</c> (<c>nMenu::IconConfig::LoadFromXml</c> S 0061236d): a child per
/// building, named after the building's lower-case name (<see cref="BuildMenuModel.IconKey"/>), with <c>texture</c>,
/// <c>pos</c> and <c>size</c>. A building without one gets the default icon in the original (with "no building config for
/// '%s' found" printed); the remake reports it and shows the button without an icon.
/// </summary>
public sealed class BuildingIcons
{
    public const string File = "game/ui/layout/iconconfig.xml";

    readonly Dictionary<string, UiPicture> icons = new(StringComparer.Ordinal);

    public int Count => icons.Count;

    public static BuildingIcons Read(XDocument? doc)
    {
        var b = new BuildingIcons();
        foreach (var e in doc?.Root?.Element("Buildings")?.Elements() ?? Enumerable.Empty<XElement>())
        {
            var texture = (string?)e.Attribute("texture");
            var pos = Split((string?)e.Attribute("pos"));
            var size = Split((string?)e.Attribute("size"));
            if (texture is null || pos.Length != 2 || size.Length != 2) continue;
            b.icons[e.Name.LocalName] = new UiPicture($"game/gfx/{texture}.dds", new Rect2(pos[0], pos[1], size[0], size[1]));
        }
        return b;
    }

    /// <summary>
    /// A building's icon, or null when the file has none for it.
    /// </summary>
    public UiPicture? Of(Sadk.Engine.Content.BuildingDef building) => icons.GetValueOrDefault(BuildMenuModel.IconKey(building));

    static float[] Split(string? text) =>
        (text ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN)
            .Where(v => !float.IsNaN(v)).ToArray();
}
