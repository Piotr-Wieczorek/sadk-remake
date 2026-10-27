using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Selection;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// The icons of <c>iconconfig.xml</c> (<c>nMenu::IconConfig</c>, ingame-ui.md §3.1.6), read once per match and shared by every
/// panel that shows them. [known] <c>IconConfig::LoadFromXml</c> S 0061236d never walks a section's children: it looks every
/// building (per tribe, its name lower-cased, spaces made <c>_</c>), good and sacrifice (spaces made <c>_</c>) up with
/// <c>XmlDoc::FindChild</c> S 006e7980, so the first child of a name counts and a later one of the same name does nothing. An
/// entry is <c>texture</c>, <c>pos</c> and <c>size</c> (<c>UiIcon_ReadDescFromXml</c>); one without them is left out.
/// </summary>
public sealed class IconConfig
{
    IconConfig(XDocument? doc)
    {
        Document = doc;
        Buildings = new BuildingIcons(Section("Buildings"));
        Goods = new GoodIcons(doc?.Root, Section("Goods"), Section("Sacrifices"));
        SmallGoods = new SmallGoodIcons(Section("SmallGoods"));
        SmallRedGoods = Section("SmallRedGoods");
    }

    /// <summary>
    /// Reads the file (<see cref="UiLayout.IconConfigFile"/>); a null document gives no icons.
    /// </summary>
    public static IconConfig Read(XDocument? doc) => new(doc);

    /// <summary>
    /// The file, for its other sections (<c>PlayerColors</c>, <c>GoodColors</c>, the player colours of the panels).
    /// </summary>
    public XDocument? Document { get; }

    /// <summary>
    /// <c>&lt;Buildings&gt;</c>.
    /// </summary>
    public BuildingIcons Buildings { get; }

    /// <summary>
    /// <c>&lt;Goods&gt;</c> and <c>&lt;Sacrifices&gt;</c> (the map at <c>IconConfig +0x4</c>) and the single icons.
    /// </summary>
    public GoodIcons Goods { get; }

    /// <summary>
    /// <c>&lt;SmallGoods&gt;</c> (<c>IconConfig +0x28</c>).
    /// </summary>
    public SmallGoodIcons SmallGoods { get; }

    /// <summary>
    /// <c>&lt;SmallRedGoods&gt;</c> (<c>IconConfig +0x34</c>), by the element's name.
    /// </summary>
    public IReadOnlyDictionary<string, UiPicture> SmallRedGoods { get; }

    /// <summary>
    /// An entry's picture: its <c>texture</c> of <c>game/gfx/</c> (<see cref="UiLayout.TexturePath"/>) at <c>pos</c> with
    /// <c>size</c>; null without one of them.
    /// </summary>
    public static UiPicture? Entry(XElement? e) =>
        (string?)e?.Attribute("texture") is { } texture && UiLayout.Pair(e, "pos") is { } pos && UiLayout.Pair(e, "size") is { } size
            ? new UiPicture(UiLayout.TexturePath(texture), new Rect2(pos, size)) : null;

    // a section's entries by element name: the first child of a name decides (FindChild), one without its values gives none
    Dictionary<string, UiPicture> Section(string name)
    {
        var icons = new Dictionary<string, UiPicture>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in Document?.Root?.Element(name)?.Elements() ?? Enumerable.Empty<XElement>())
            if (seen.Add(e.Name.LocalName) && Entry(e) is { } picture) icons[e.Name.LocalName] = picture;
        return icons;
    }
}
