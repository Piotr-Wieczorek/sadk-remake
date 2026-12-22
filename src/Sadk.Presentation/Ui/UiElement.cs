using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The templates of a layout (ingame-ui.md §3.1.3): <c>template="X"</c> applies the element <c>X</c> first, then the element
/// itself. <c>X</c> is the top-level element of <c>templates.xml</c> of that name, else the first ancestor of the element (from
/// its parent up to the document root) with a child named <c>X</c>; a template may carry a template of its own.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class UiTemplates
{
    /// <summary>
    /// How deep a template chain is followed [the remake's own guard: a template naming itself would loop in the original].
    /// </summary>
    public const int MaxDepth = 16;

    readonly XElement? root;

    // the elements made for XML elements (Element), weak by the XML element: the memo keeps no document alive
    readonly ConditionalWeakTable<XElement, UiElement> elements = new();

    /// <param name="templates">the document <c>templates.xml</c>, or null</param>
    public UiTemplates(XDocument? templates) => root = templates?.Root;

    /// <summary>
    /// The document <c>templates.xml</c>, or null.
    /// </summary>
    internal XDocument? Document => root?.Document;

    /// <summary>
    /// The element with its templates applied. The same <see cref="UiElement"/> comes back for the same XML element while the
    /// documents it was read from are unchanged, and it keeps its members (<see cref="UiElement.Child"/>) and created children
    /// (<see cref="UiElement.Created"/>) the same way: a box built again reads its layout without merging it again. What makes
    /// them anew: a change to the element's document or to <c>templates.xml</c> (any <c>XObject.Changed</c>, as code that edits
    /// a loaded layout makes), and other documents (a new mod set merges and patches its own, whose elements are other keys).
    /// The memo holds the XML elements weakly: it keeps no document alive, an unloaded mod's neither. An element outside a
    /// document (one code made) is read anew each time.
    /// </summary>
    public UiElement Element(XElement e)
    {
        if (elements.TryGetValue(e, out var known) && known.Current) return known;
        var made = new UiElement(e.Name.LocalName, Layers(e, 0).ToArray(), this);
        if (made.Kept) elements.AddOrUpdate(e, made);
        return made;
    }

    /// <summary>
    /// The top-level element of <c>templates.xml</c> named <paramref name="name"/> with its templates applied, or null when the
    /// file has none (a popup the code loads by its template's name, <c>Configurable::ApplyTemplate</c> S 004ab530).
    /// </summary>
    public UiElement? Template(string name) => root?.Element(name) is { } e ? Element(e) : null;

    /// <summary>
    /// The element's layers, the deepest template first, the element last.
    /// </summary>
    public IEnumerable<XElement> Layers(XElement e, int depth)
    {
        if ((string?)e.Attribute("template") is { Length: > 0 } name && depth < MaxDepth && Find(e, name) is { } t)
            foreach (var l in Layers(t, depth + 1)) yield return l;
        yield return e;
    }

    XElement? Find(XElement e, string name)
    {
        if (root?.Element(name) is { } global && global != e) return global;
        for (var a = e.Parent; a is not null; a = a.Parent)
            if (a.Element(name) is { } local && local != e) return local;
        return null;
    }

    /// <summary>
    /// The children named <paramref name="name"/> of every layer, each with its own templates, in layer order: what a widget
    /// loads when its class asks for the member by name (ingame-ui.md §3.1.2 step 3).
    /// </summary>
    internal UiElement Merge(string name, IEnumerable<XElement> layers) =>
        new(name, layers.SelectMany(l => l.Elements(name)).SelectMany(c => Layers(c, 0)).ToArray(), this);
}

/// <summary>
/// The count of a layout document's changes, raised by its <c>XObject.Changed</c>: what a kept <see cref="UiElement"/> was read
/// at. Weak by the document: a document that goes takes its count along.
/// </summary>
internal sealed class LayoutStamp
{
    static readonly ConditionalWeakTable<XDocument, LayoutStamp> stamps = new();

    internal int Changes;

    internal static LayoutStamp Of(XDocument document) => stamps.GetValue(document, static d =>
    {
        var stamp = new LayoutStamp();
        d.Changed += (_, _) => stamp.Changes++;
        return stamp;
    });
}

/// <summary>
/// One widget's element of a layout with its templates applied (<see cref="UiTemplates"/>): the layers in loading order, an
/// attribute as the last layer that sets it gives it, the named members (<see cref="Child"/>), the children that create widgets
/// (<see cref="Created"/>), the place (<see cref="Rect"/>) and the text (<see cref="Text"/>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class UiElement
{
    readonly XElement[] layers;
    readonly UiTemplates templates;
    // the documents the layers and the templates were read from, each with its change count then; null when a layer is outside a
    // document: then nothing is kept
    readonly (LayoutStamp Stamp, int Changes)[]? read;
    // the members asked for (Child), the created children (Created) and the elements laid over this one (Then), kept while the
    // documents are unchanged
    Dictionary<string, UiElement>? members;
    Dictionary<UiElement, UiElement>? thens;
    UiElement[]? created;

    internal UiElement(string name, XElement[] layers, UiTemplates templates)
    {
        Name = name;
        this.layers = layers;
        this.templates = templates;
        read = ReadFrom(layers, templates.Document);
    }

    // a layer's document per layer (a document twice is checked twice: a few layers), then templates.xml
    static (LayoutStamp, int)[]? ReadFrom(XElement[] layers, XDocument? templates)
    {
        var read = new (LayoutStamp Stamp, int Changes)[layers.Length + (templates is null ? 0 : 1)];
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i].Document is not { } d) return null;
            var stamp = LayoutStamp.Of(d);
            read[i] = (stamp, stamp.Changes);
        }
        if (templates is not null)
        {
            var stamp = LayoutStamp.Of(templates);
            read[^1] = (stamp, stamp.Changes);
        }
        return read;
    }

    /// <summary>
    /// Whether the documents this element was read from are unchanged since (<see cref="UiTemplates.Element"/>): its members and
    /// created children are then the ones read before.
    /// </summary>
    internal bool Current
    {
        get
        {
            if (read is null) return false;
            foreach (var (stamp, changes) in read)
                if (stamp.Changes != changes) return false;
            return true;
        }
    }

    // whether this element keeps what it reads (every layer in a document)
    internal bool Kept => read is not null;

    /// <summary>
    /// The element's name (the widget's name when the element gives none).
    /// </summary>
    public string Name { get; }

    public IReadOnlyList<XElement> Layers => layers;

    /// <summary>
    /// Some layer exists (a member the layout leaves out has none).
    /// </summary>
    public bool Exists => layers.Length > 0;

    /// <summary>
    /// An attribute: the last layer's that has it, or null.
    /// </summary>
    public string? Attr(string name)
    {
        for (int i = layers.Length - 1; i >= 0; i--)
            if ((string?)layers[i].Attribute(name) is { } v) return v;
        return null;
    }

    public bool Bool(string name, bool fallback) => Attr(name) is { } v ? v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1" : fallback;

    public int Int(string name, int fallback) =>
        int.TryParse(Attr(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    public float Float(string name, float fallback) =>
        float.TryParse(Attr(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    /// <summary>
    /// A pair of numbers (<c>"24 6"</c>), or null.
    /// </summary>
    public Vector2? Pair(string name) => UiLayout.Numbers(Attr(name)) is { Length: 2 } n ? new Vector2(n[0], n[1]) : null;

    /// <summary>
    /// The member named so (a fixed child the widget's class loads by name), merged over every layer; the same one again while
    /// the documents are unchanged (<see cref="UiTemplates.Element"/>).
    /// </summary>
    public UiElement Child(string name)
    {
        if (!Current) return templates.Merge(name, layers);
        lock (this)
        {
            members ??= new Dictionary<string, UiElement>(StringComparer.Ordinal);
            if (!members.TryGetValue(name, out var member)) members[name] = member = templates.Merge(name, layers);
            return member;
        }
    }

    /// <summary>
    /// This element's layers, then <paramref name="over"/>'s, under <paramref name="over"/>'s name: a member that its box loads
    /// from a shared element first (the barracks box's <c>buttons</c> and <c>containers</c>, <c>InfoBoxCasern::BindChildControls</c>
    /// S 0063a8c0) and then from its own; the same one again for the same two while their documents are unchanged
    /// (<see cref="UiTemplates.Element"/>).
    /// </summary>
    public UiElement Then(UiElement over)
    {
        if (!Current || !over.Current) return new(over.Name, [.. layers, .. over.layers], templates);
        lock (this)
        {
            thens ??= new Dictionary<UiElement, UiElement>();
            if (!thens.TryGetValue(over, out var both) || !both.Current)
                thens[over] = both = new(over.Name, [.. layers, .. over.layers], templates);
            return both;
        }
    }

    /// <summary>
    /// The control type, null for a member.
    /// </summary>
    public string? ControlType => Attr("controltype") is { Length: > 0 } t ? t.ToLowerInvariant() : null;

    /// <summary>
    /// The children with a <c>controltype</c> (<c>Factory::CreateChildrenFromXml</c>, ingame-ui.md §3.1.2 step 2): one widget per
    /// name, in the order the names first appear over the layers, each loaded from every layer's child of that name.
    /// </summary>
    public IEnumerable<UiElement> Created()
    {
        if (!Current) return MakeCreated();
        lock (this) return created ??= MakeCreated();
    }

    UiElement[] MakeCreated()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var made = new List<UiElement>();
        foreach (var l in layers)
            foreach (var c in l.Elements())
                if ((string?)c.Attribute("controltype") is { Length: > 0 } && seen.Add(c.Name.LocalName))
                    made.Add(Child(c.Name.LocalName));
        return made.ToArray();
    }

    /// <summary>
    /// The widget's place in its parent (<c>&lt;deployment&gt;</c>, ingame-ui.md §3.1.5): <c>pos</c>, <c>offset</c>, <c>size</c>,
    /// <c>anchor</c>, <c>alignx</c>, <c>aligny</c> over the layers, the element's own <c>pos</c> attribute after its deployment;
    /// then the dock, else the alignment per axis, else the plain position. A value <c>N%</c> is a fraction of the screen.
    /// <paramref name="size"/>, when given, is placed in the deployment's size's stead (<c>Deployment::SetSize</c> S 004bca30
    /// sets the size and aligns the widget again, as <see cref="FitToChildren"/> needs).
    /// </summary>
    public Rect2 Rect(Vector2 parent, Vector2 screen, Vector2? size = null)
    {
        Vector2 pos = Vector2.Zero, offset = Vector2.Zero, own = Vector2.Zero;
        string? anchor = null, ax = null, ay = null;
        foreach (var l in layers)
        {
            if (l.Element("deployment") is { } d)
            {
                pos = Place((string?)d.Attribute("pos"), screen) ?? pos;
                offset = Place((string?)d.Attribute("offset"), screen) ?? offset;
                own = Place((string?)d.Attribute("size"), screen) ?? own;
                anchor = Known((string?)d.Attribute("anchor"), AnchorWords) ?? anchor;
                ax = Known((string?)d.Attribute("alignx"), AlignXWords) ?? ax;
                ay = Known((string?)d.Attribute("aligny"), AlignYWords) ?? ay;
            }
            if (UiLayout.TryNumberPair((string?)l.Attribute("pos"), out var p)) pos = p;
        }
        return Resolve(pos, offset, size ?? own, anchor, ax, ay, parent);
    }

    /// <summary>
    /// <c>Object::FitToChildrenBounds</c> S 004a14f0 [known]: the size of a widget that holds its children, in pixels: per axis
    /// the largest far edge (place + size) of a visible child, starting from the first child's place whether it is visible or
    /// not; the near corner is worked out and not used, so the widget keeps its origin and only grows or shrinks at its far
    /// edges. <paramref name="children"/> are the created children in their order, each with its place in the widget.
    /// The size goes to <c>Deployment::SetSize</c> S 004bca30 with notify, which aligns the widget again
    /// (<see cref="Rect"/> with the size) and tells every child (<c>NotifySizeChanged</c> S 004a0720, each child's slot
    /// <c>+0x60</c>; that the children align again there is [inferred]). A widget without children keeps its size (null).
    /// </summary>
    public static Vector2? FitToChildren(IReadOnlyList<(Rect2 Rect, bool Visible)> children)
    {
        if (children.Count == 0) return null;
        var end = children[0].Rect.Position;
        foreach (var (r, visible) in children)
            if (visible) end = end.Max(r.End);
        return end;
    }

    /// <summary>
    /// A deployment attribute as the last layer that sets it gives it (the element's own <c>pos</c> attribute not included).
    /// </summary>
    public string? DeploymentAttr(string name)
    {
        for (int i = layers.Length - 1; i >= 0; i--)
            if ((string?)layers[i].Element("deployment")?.Attribute(name) is { } v) return v.ToLowerInvariant();
        return null;
    }

    /// <summary>
    /// The words <c>Deployment::LoadFromXml</c> S 004bcb80 knows for <c>anchor</c>, <c>alignx</c> and <c>aligny</c> (compared with
    /// <c>__stricmp</c>, so without regard to case).
    /// </summary>
    public static readonly string[] AnchorWords = { "none", "top", "right", "bottom", "left", "center" },
        AlignXWords = { "none", "left", "center", "right" }, AlignYWords = { "none", "top", "center", "bottom" };

    /// <summary>
    /// A deployment word (<c>anchor</c>, <c>alignx</c>, <c>aligny</c>) as <c>Deployment::LoadFromXml</c> S 004bcb80 leaves it after
    /// every layer: a layer whose value is one of <paramref name="words"/> sets it (lower case), any other value leaves the value
    /// the layers before gave (the original assigns the field only on a known word); null when no layer gives a known word (the
    /// field's default, none).
    /// </summary>
    public string? DeploymentWord(string name, IReadOnlyList<string> words)
    {
        string? value = null;
        foreach (var l in layers)
            if (Known((string?)l.Element("deployment")?.Attribute(name), words) is { } w) value = w;
        return value;
    }

    /// <summary>
    /// A deployment pair in pixels (<c>pos</c>, <c>offset</c>, <c>size</c>), or null.
    /// </summary>
    public Vector2? DeploymentPair(string name) => UiLayout.Numbers(DeploymentAttr(name)) is { Length: 2 } n ? new Vector2(n[0], n[1]) : null;

    /// <summary>
    /// The deployment's rule (ingame-ui.md §3.1.5): a dock (<c>anchor</c> other than <c>none</c>) sets both axes; otherwise each
    /// axis aligns (left/top: the offset; centre: (parent − own) × 0.5 + offset; right/bottom: parent − own + offset) or keeps
    /// the position.
    /// </summary>
    public static Rect2 Resolve(Vector2 pos, Vector2 offset, Vector2 size, string? anchor, string? alignX, string? alignY, Vector2 parent)
    {
        float x = pos.X, y = pos.Y, w = size.X, h = size.Y;
        switch (anchor)
        {
            case "top": return new Rect2(offset.X, offset.Y, parent.X, h);
            case "bottom": return new Rect2(offset.X, parent.Y - h + offset.Y, parent.X, h);
            case "left": return new Rect2(offset.X, offset.Y, w, parent.Y);
            case "right": return new Rect2(parent.X - w + offset.X, offset.Y, w, parent.Y);
            case "center": return new Rect2(offset.X, offset.Y, parent.X, parent.Y);
        }
        x = alignX switch
        {
            "left" => offset.X,
            "center" => (parent.X - w) * 0.5f + offset.X,
            "right" => parent.X - w + offset.X,
            _ => x,
        };
        y = alignY switch
        {
            "top" => offset.Y,
            "center" => (parent.Y - h) * 0.5f + offset.Y,
            "bottom" => parent.Y - h + offset.Y,
            _ => y,
        };
        return new Rect2(x, y, w, h);
    }

    /// <summary>
    /// The widget's text (<c>&lt;text&gt;</c>, ingame-ui.md §3.1.7; <c>Text::LoadFromXml</c> S 004b46d0) over the layers, or null
    /// when no layer has one; <c>wrapSize</c> gives the box its lines wrap in. What the layout leaves out is the widget's
    /// own: a widget's text is centred on its point (<c>Text::ctor</c> S 004b3eee sets the alignment 8, HCenter) in
    /// <c>Body_Arial</c> (<c>Object::InitAndAttachToParent</c> S 004a56d0); a <paramref name="label"/> (<c>controltype="label"</c>,
    /// made by <c>Factory::CreateObject</c> S 004c28a0 through <c>Label::Create</c> S 004b2170 and <c>CreateWithText</c>
    /// S 004b2040) is left-aligned in <c>Subline_Garamond</c>, white.
    /// </summary>
    public UiText? Text(bool label = false)
    {
        var t = Child("text");
        if (!t.Exists) return null;
        return new UiText(t.Attr("content") ?? "", t.Attr("font") ?? (label ? LabelFont : null), UiLayout.Colour(t.Attr("color")),
            t.Attr("align")?.ToLowerInvariant() ?? (label ? "left" : "center"), t.Pair("pos") ?? Vector2.Zero,
            t.Pair("offset") ?? Vector2.Zero, t.Bool("uppercase", false), t.Pair("wrapSize"));
    }

    /// <summary>
    /// The font a label widget's text has when its layout names none (<c>Label::CreateWithText</c> S 004b2040).
    /// </summary>
    public const string LabelFont = "Subline_Garamond";

    /// <summary>
    /// The tooltip (<c>&lt;tip description&gt;</c>), or null.
    /// </summary>
    public string? Tip => Child("tip") is { Exists: true } tip && !tip.Bool("hidden", false) ? tip.Attr("description") : null;

    // a token "N%" is a fraction of the screen axis, "Npx" and a bare number pixels (ingame-ui.md §3.1.5); exactly two tokens.
    // Read without strings: widgets are placed every frame (the chat's tabs)
    static Vector2? Place(string? value, Vector2 screen)
    {
        if (value is null) return null;
        int at = 0;
        if (!UiLayout.NextToken(value, ref at, out var first) || !UiLayout.NextToken(value, ref at, out var second)
            || UiLayout.NextToken(value, ref at, out _)) return null;
        return UiLayout.Measure(first, screen.X) is { } x && UiLayout.Measure(second, screen.Y) is { } y ? new Vector2(x, y) : null;
    }

    // the first of the names equal to the value without regard to case, or null
    static string? Known(string? value, IReadOnlyList<string> names)
    {
        if (value is null) return null;
        for (int i = 0; i < names.Count; i++)
            if (names[i].Equals(value, StringComparison.OrdinalIgnoreCase)) return names[i];
        return null;
    }
}

/// <summary>
/// A widget's text: content (a text key when it starts with <c>!</c>), font (null: <c>Body_Arial</c>), colour, alignment
/// (<c>left</c>, <c>center</c>, <c>right</c>), position and offset in pixels, upper case, and the box of wrapped text
/// (<c>wrapSize</c>: width and height in pixels; null for a single line).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record UiText(string Content, string? Font, Color? Colour, string Align, Vector2 Pos, Vector2 Offset, bool Upper,
    Vector2? Wrap = null);
