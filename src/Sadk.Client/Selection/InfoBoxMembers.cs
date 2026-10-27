using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// A fixed member of an info box class: its element name in the box's element, the widget kind the class makes of it and the
/// member it is attached to (null: the box), in the constructor's order (which is the drawing order); a good list's
/// <paramref name="Items"/> are the buttons its constructor creates (0: none until the box fills it).
/// </summary>
[ModApi]
public readonly record struct BoxMember(string Name, string Kind, string? Parent, int Items = 0)
{
    /// <summary>
    /// The shared element the box loads the member from before its own (null: none).
    /// </summary>
    public string? Style { get; init; }

    /// <summary>
    /// A good list's counts before the layout's <c>collapse</c> (<c>aggregate</c>, +0x1ad): on from <c>GoodList::ctor</c>
    /// S 006494d0 unless the box's constructor switches it off.
    /// </summary>
    public bool Counts { get; init; }
}

/// <remarks>
/// <para>
/// The boxes' members, built from the box's element with templates.xml (ingame-ui.md §3.1.2 step 3) and written by the shown
/// box's part every frame (InfoBoxPart.Refresh).
/// </para>
/// </remarks>
public sealed partial class InfoBoxView
{
    /// <summary>
    /// The good list widget kind of <see cref="BoxMember.Kind"/>.
    /// </summary>
    public const string GoodListKind = "goodlist";

    /// <summary>
    /// The width of the production box without its input column (<c>InfoBoxProduction::LoadFromXml</c> S 00635312: the box's
    /// width − <c>contWorker</c>'s x + <c>contEntry</c>'s x, their deployment positions).
    /// </summary>
    public static float NoEntryWidth(UiElement box, float width) =>
        width - (box.Child("contWorker").DeploymentPair("pos")?.X ?? 0) + (box.Child("contEntry").DeploymentPair("pos")?.X ?? 0);

    readonly Dictionary<string, Control> members = new(StringComparer.Ordinal);
    readonly Dictionary<string, UiAlphaFan> fans = new(StringComparer.Ordinal);
    readonly Dictionary<string, Written> written = new(StringComparer.Ordinal);
    readonly Dictionary<string, object> kept = new(StringComparer.Ordinal);
    readonly Dictionary<string, GoodSlot?> single = new(StringComparer.Ordinal);
    readonly Dictionary<string, (RegistryEntry Good, string Icon)> products = new(StringComparer.Ordinal);
    UiElement? element;

    // the entries a list was written with last (and the visible count of a list that shows only some), so an unchanged list is
    // not written again
    sealed class Written
    {
        public readonly List<GoodSlot> Entries = new();
        public int Extra;
    }

    /// <summary>
    /// A store's good button was clicked (<c>InfoBoxDepot::OnChildClicked</c> S 00632e40): its good.
    /// </summary>
    public event Action<RegistryEntry>? GoodClicked;

    /// <summary>
    /// Any good button of the box was clicked, asking the camera to focus the unique stored in the button
    /// (<c>GoodButton::OnClicked</c> S 0062fe50, <c>GoodListEntry.unique</c>, <see cref="GoodSlot.Unit"/>); null for an
    /// entry without one.
    /// </summary>
    public event Action<EntityId?>? UnitFocusRequested;

    /// <summary>
    /// A member built for the box shown, or null.
    /// </summary>
    [ModApi]
    public Control? Member(string name) => members.GetValueOrDefault(name);

    /// <summary>
    /// Adds a member the box's part made itself (the fight box's), under a name of its own.
    /// </summary>
    [ModApi]
    public void AddMember(string name, Control member) => members[name] = member;

    /// <summary>
    /// The shown box's own element (from <c>templates.xml</c>), null before it is built.
    /// </summary>
    public UiElement? Element => element;

    /// <summary>
    /// The box's frame, under which its members go; null before it is built.
    /// </summary>
    public Control? Body => body;

    /// <summary>
    /// The boxes' builder (<c>templates.xml</c>), null when the view shows only the frames.
    /// </summary>
    public UiBuilder? Builder => ui;

    /// <summary>
    /// The good icons of <c>iconconfig.xml</c>.
    /// </summary>
    public GoodIcons Goods => goods;

    /// <summary>
    /// The building icons of <c>iconconfig.xml</c>.
    /// </summary>
    public BuildingIcons Icons => icons;

    /// <summary>
    /// State of a box that lasts as long as the view (the original's box objects live as long as the game screen), by a key of the
    /// box's own; made on the first call.
    /// </summary>
    [ModApi]
    public T Keep<T>(string key) where T : class, new()
    {
        if (kept.TryGetValue(key, out var o) && o is T t) return t;
        var made = new T();
        kept[key] = made;
        return made;
    }

    /// <summary>
    /// The store's good button clicked (<see cref="GoodClicked"/>).
    /// </summary>
    public void ClickGood(RegistryEntry good) => GoodClicked?.Invoke(good);

    void ClearMembers()
    {
        members.Clear();
        fans.Clear();
        written.Clear();
        single.Clear();
        products.Clear();
        element = null;
    }

    /// <summary>
    /// Builds a box's members from its element (<see cref="BoxMember"/>: each under its parent, a good list with the buttons its
    /// constructor makes, a product picture with its fan); a member the element does not give is left out.
    /// </summary>
    [ModApi]
    public void BuildMembers(UiElement box, IReadOnlyList<BoxMember> table, Vector2 size)
    {
        element = box;
        foreach (var m in table)
        {
            var e = m.Style is { } style ? box.Child(style).Then(box.Child(m.Name)) : box.Child(m.Name);
            if (!e.Exists) continue;
            Control parent = body!;
            if (m.Parent is { } p)
            {
                // "<tab control>:<page>": a page of the box's tab control member of that name
                int colon = p.IndexOf(':');
                if (colon > 0)
                {
                    if (members.GetValueOrDefault(p[..colon]) is not UiTabs tabs || int.Parse(p[(colon + 1)..]) is var page && page >= tabs.Pages.Count) continue;
                    parent = tabs.Pages[page];
                }
                else if (members.GetValueOrDefault(p) is { } owner) parent = owner;
            }
            var parentSize = parent == body ? size : parent.Size;
            Control c;
            if (m.Kind == GoodListKind)
            {
                // the boxes' constructors switch the counts off before the layout (S 00639210, S 00635710); the store's
                // list shows them by its collapse="true"
                var list = UiGoodList.Build(ui!, e, parent, parentSize, showCounts: m.Counts, count: m.Items);
                list.EmptyIcon = Picture(goods.Of(GoodIcons.EmptyGood));
                list.Clicked += k =>
                {
                    // GoodButton::OnClicked runs before the parent's OnChildClicked (S 004b12d0 is the last call)
                    UnitFocusRequested?.Invoke(k < list.Items.Count ? list.Items[k].Entry?.Unit : null);
                    part?.ListClicked(list, k);
                };
                c = list;
            }
            else c = ui!.Build(e, parent, parentSize, m.Kind);
            if (c is UiGoodButton single)
            {
                single.EmptyIcon = Picture(goods.Of(GoodIcons.EmptyGood));
                single.Pressed += () => UnitFocusRequested?.Invoke(single.Entry?.Unit);
            }
            // the products are AlphaFanPictures made by code (AlphaFanPicture::Create S 004cdbe0: the timed texture
            // timedGoodButton.png, clipping on), their fans inverted by the box's constructor (S 00635710)
            if (m.Name is "product0" or "product1" && UiAlphaFan.Build(ui!, e, c, UiSacrificeButton.DefaultFanTexture) is { } fan)
            {
                fan.Invert = true;
                fans[m.Name] = fan;
            }
            members[m.Name] = c;
        }
    }

    /// <summary>
    /// Whether a list's entries (and <paramref name="extra"/>, e.g. its visible count) equal those it was written with last;
    /// when not, they are kept as the last written.
    /// </summary>
    bool Unchanged(string name, IReadOnlyList<GoodSlot> entries, int extra)
    {
        if (!written.TryGetValue(name, out var last)) written[name] = last = new Written { Extra = int.MinValue };
        bool same = last.Extra == extra && last.Entries.Count == entries.Count;
        for (int i = 0; same && i < entries.Count; i++) same = last.Entries[i] == entries[i];
        if (same) return true;
        last.Entries.Clear();
        for (int i = 0; i < entries.Count; i++) last.Entries.Add(entries[i]);
        last.Extra = extra;
        return false;
    }

    /// <summary>
    /// A list whose buttons stay as its constructor or layout made them, written in full when its entries change
    /// (<c>GoodList::SetEntries</c> S 00649100: entry i on button i while buttons last, the entries beyond them not shown, the
    /// buttons beyond the entries cleared and drawn empty): every box's list shows all its slots, the empty ones included. True
    /// when it was written; <paramref name="extra"/> is a value of the box's own that writes the list again when it changes.
    /// </summary>
    [ModApi]
    public bool SetEntries(string name, IReadOnlyList<GoodSlot> entries, int extra = 0)
    {
        if (members.GetValueOrDefault(name) is not UiGoodList list || Unchanged(name, entries, extra)) return false;
        list.SetEntries(entries, Look);
        return true;
    }

    /// <summary>
    /// The production box's inputs (S 00635c50): the entries on the list's 12 buttons (<c>GoodList::SetEntries</c> S 00649100),
    /// the first <paramref name="visible"/> buttons shown and the others hidden, then the list fitted to them
    /// (<c>Object::FitToChildrenBounds</c>) and placed by its deployment again.
    /// </summary>
    public void SetSlots(string name, IReadOnlyList<GoodSlot> entries, int visible)
    {
        if (members.GetValueOrDefault(name) is not UiGoodList list || Unchanged(name, entries, visible)) return;
        list.SetEntries(entries, Look);
        for (int i = 0; i < list.Items.Count; i++) list.Items[i].Visible = i < visible;
        if (list.GetParent() is Control parent && element?.Child(name) is { Exists: true } e)
        {
            var bounds = list.VisibleBounds();
            var r = UiElement.Resolve(e.DeploymentPair("pos") ?? Vector2.Zero, e.DeploymentPair("offset") ?? Vector2.Zero, bounds.End,
                null, e.DeploymentAttr("alignx"), e.DeploymentAttr("aligny"), parent.Size);
            list.Position = r.Position;
            list.Size = bounds.End;
        }
    }

    /// <summary>
    /// A click on the box's tab button <paramref name="page"/> (<c>TabControl</c>'s own click): false when the box has no tabs or
    /// the button is hidden.
    /// </summary>
    public bool ClickTab(int page)
    {
        if (members.Values.OfType<UiTabs>().FirstOrDefault() is not { } tabs || page < 0 || page >= tabs.Buttons.Count || !tabs.Buttons[page].Visible) return false;
        tabs.Click(page);
        return true;
    }

    /// <summary>
    /// A good button showing one entry (a worker, a builder; <c>GoodButton::SetEntry(…, false)</c>, no count), cleared for none.
    /// </summary>
    [ModApi]
    public void SetWorker(string name, GoodSlot? worker)
    {
        if (members.GetValueOrDefault(name) is not UiGoodButton b || single.TryGetValue(name, out var last) && last == worker) return;
        single[name] = worker;
        if (worker is { } w)
        {
            var (icon, tip) = Look(w);
            b.Set(w, false, icon, tip);
        }
        else b.Clear();
    }

    /// <summary>
    /// A product picture (S 00635c50): the good's icon (<c>IconConfig::ApplyGoodIconToChild198</c>) or the forester tree icon, the
    /// good's name as tooltip, the fan's progress (<c>AlphaFanPicture::SetProgress</c> S 004cca10, clamped to 0..1); none leaves it.
    /// </summary>
    public void SetProduct(string name, ProductSlot? slot)
    {
        if (members.GetValueOrDefault(name) is not UiNode pic) return;
        if (slot is not { } product) return;
        if (!products.TryGetValue(name, out var shown) || shown != (product.Good, product.IconName))
        {
            products[name] = (product.Good, product.IconName);
            SetPicture(pic, Picture(goods.Of(product.IconName)));
            // the good tip (TooltipCache kind 2, S 00635c50) with the good as data, its name as description
            UiTips.SetProvider(pic, RichTipKinds.Good, product.Good);
            pic.TooltipText = (product.Good.Definition as GoodDef)?.Name ?? product.Good.Key ?? "";
            pic.MouseFilter = MouseFilterEnum.Pass;
        }
        if (fans.GetValueOrDefault(name) is { } fan)
        {
            fan.Visible = true;
            fan.Progress = product.Progress;
        }
    }

    /// <summary>
    /// A product's fan (the <c>AlphaFanPicture</c> part of <c>product0</c> / <c>product1</c>), null when the box shows none.
    /// </summary>
    public UiAlphaFan? ProductFan(string name) => fans.GetValueOrDefault(name);

    /// <summary>
    /// A good entry's icon and tooltip (its good's name).
    /// </summary>
    [ModApi]
    public (Texture2D? Icon, string? Tip) Look(GoodSlot slot)
    {
        string? name = (slot.Good?.Definition as GoodDef)?.Name ?? slot.Good?.Key;
        return (name is null ? null : Picture(goods.Of(name)), name);
    }

    /// <summary>
    /// A picture widget's shape replaced, or added when the layout gives it none.
    /// </summary>
    public static void SetPicture(UiNode node, Texture2D? picture)
    {
        if (node.ShapeNode is TextureRect rect)
        {
            rect.Texture = picture;
            return;
        }
        var added = new TextureRect
        {
            Name = "Shape", Texture = picture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        added.SetAnchorsPreset(LayoutPreset.FullRect);
        node.AddChild(added);
        node.MoveChild(added, 0);
    }
}
