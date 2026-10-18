using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// A fixed member of an info box class: its element name in the box's element, the widget kind the class makes of it and the
/// member it is attached to (null: the box), in the constructor's order (which is the drawing order); a good list's
/// <paramref name="Items"/> are the buttons its constructor creates (0: none until the box fills it).
/// </summary>
public readonly record struct BoxMember(string Name, string Kind, string? Parent, int Items = 0)
{
    /// <summary>
    /// The shared element the box loads the member from before its own (null: none).
    /// </summary>
    public string? Style { get; init; }
}

// The boxes' members, built from the box's element with templates.xml (ingame-ui.md §3.1.2 step 3) and refreshed from the
// content every frame.
public sealed partial class InfoBoxView
{
    /// <summary>
    /// The good list widget kind of <see cref="BoxMember.Kind"/>.
    /// </summary>
    public const string GoodListKind = "goodlist";

    /// <summary>
    /// The members of the box classes this view builds, with the parents their constructors give them
    /// (<c>InfoBoxFlag::ctor</c> S 00638850: <c>contGoods</c> on the box, <c>textGoods</c> and <c>listGoods</c> on
    /// <c>contGoods</c>, the list made with 12 buttons by <c>GoodList::InitWithItemCount</c> S 0064ab20 and its counts switched
    /// off; <c>InfoBoxConstruction::ctor</c> S 00639210, <c>InfoBoxProduction::ctor</c> S 00635710, <c>InfoBoxDepot::ctor</c>
    /// S 00633460, <c>InfoBoxBuildingDefault::ctor</c> S 00631ed0). The parents of the members created through a virtual call
    /// (the progress bars, the good lists, the worker buttons, the products, the store's goods list) are not in the decompiled
    /// calls [inferred from their deployments: <c>productivity</c> aligned right at <c>pos 0 -7</c> lies left of the percent
    /// text only under <c>percent</c>; <c>entryGoods</c>, <c>worker</c>, <c>product0/1</c> and <c>picWorker</c> centre in their
    /// containers; the store's goods lie on its first tab page].
    /// </summary>
    public static IReadOnlyList<BoxMember>? Members(int kind) => kind switch
    {
        SelectionKind.Flag => new BoxMember[]
        {
            new("contGoods", "picture", null), new("textGoods", "label", "contGoods"), new("listGoods", GoodListKind, "contGoods", Items: 12),
        },
        SelectionKind.Construction => new BoxMember[]
        {
            new("progress", "progressbar", null), new("iconHammers", "picture", "progress"), new("textProgress", "label", null),
            new("picBuilding", "picture", null), new("separator", "picture", null), new("textInProgress", "label", "picBuilding"),
            new("verticalBar", "picture", null), new("contWorkers", "picture", null), new("textWorkers", "label", "contWorkers"),
            new("picWorker", "goodbutton", "contWorkers"), new("contMaterial", "picture", null),
            new("listMaterial", GoodListKind, "contMaterial"), new("textMaterial", "label", "contMaterial"),
        },
        SelectionKind.Production or SelectionKind.ProductionPlain or SelectionKind.Mine => new BoxMember[]
        {
            new("contEntry", "picture", null), new("textEntry", "label", "contEntry"), new("entryGoods", GoodListKind, "contEntry"),
            new("contWorker", "picture", null), new("textWorker", "label", "contWorker"), new("worker", "goodbutton", "contWorker"),
            new("contProduct", "picture", null), new("textProduct", "label", "contProduct"), new("product0", "picture", "contProduct"),
            new("product1", "picture", "contProduct"), new("percent", "label", null), new("productivity", "progressbar", "percent"),
            new("miniIcon", "picture", "productivity"),
        },
        SelectionKind.Depot => new BoxMember[] { new("tab", "tabcontrol", null), new("goods", GoodListKind, "tab:0") },
        SelectionKind.BuildingDefault or SelectionKind.BuildingDefaultScholar => new BoxMember[]
        {
            new("contWorker", "picture", null), new("worker", "goodbutton", "contWorker"), new("textWorker", "label", "contWorker"),
        },
        _ => MilitaryMembers(kind) ?? SacrificeMembers(kind),
    };

    /// <summary>
    /// The width of the production box without its input column (<c>InfoBoxProduction::LoadFromXml</c> S 00635312: the box's
    /// width − <c>contWorker</c>'s x + <c>contEntry</c>'s x, their deployment positions).
    /// </summary>
    public static float NoEntryWidth(UiElement box, float width) =>
        width - (box.Child("contWorker").DeploymentPair("pos")?.X ?? 0) + (box.Child("contEntry").DeploymentPair("pos")?.X ?? 0);

    readonly Dictionary<string, Control> members = new(StringComparer.Ordinal);
    UiElement? element;
    int membersKind = SelectionKind.None;
    string listKey = "";

    /// <summary>
    /// A store's good button was clicked (<c>InfoBoxDepot::OnChildClicked</c> S 00632e40): its good.
    /// </summary>
    public event Action<RegistryEntry>? GoodClicked;

    /// <summary>
    /// A member built for the box shown, or null.
    /// </summary>
    public Control? Member(string name) => members.GetValueOrDefault(name);

    void ClearMembers()
    {
        members.Clear();
        element = null;
        membersKind = SelectionKind.None;
        listKey = "";
    }

    void BuildMembers(UiElement box, IReadOnlyList<BoxMember> table, InfoBoxContent content, Vector2 size)
    {
        element = box;
        membersKind = content.Kind;
        foreach (var m in table)
        {
            var e = m.Style is { } style ? box.Child(style).Then(box.Child(m.Name)) : box.Child(m.Name);
            if (!e.Exists) continue;
            Control parent = body!;
            if (m.Parent is { } p)
            {
                if (p.StartsWith("tab:", StringComparison.Ordinal))
                {
                    if (members.GetValueOrDefault("tab") is not UiTabs tabs || int.Parse(p[4..]) is var page && page >= tabs.Pages.Count) continue;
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
                var list = UiGoodList.Build(ui!, e, parent, parentSize, showCounts: false, count: m.Items);
                list.EmptyIcon = Picture(goods.Of(GoodIcons.EmptyGood));
                list.Clicked += k => OnListClicked(list, k);
                c = list;
            }
            else c = ui!.Build(e, parent, parentSize, m.Kind);
            if (c is UiGoodButton single) single.EmptyIcon = Picture(goods.Of(GoodIcons.EmptyGood));
            if (m.Name == "percent" && content.NoEntry && element.Attr("noEntryPercentPos") is not null)
            {
                // the production box without inputs moves its percent text (noEntryPercentPos, noEntryPercentOffset)
                var r = UiElement.Resolve(element.Pair("noEntryPercentPos") ?? Vector2.Zero, element.Pair("noEntryPercentOffset") ?? Vector2.Zero,
                    e.DeploymentPair("size") ?? Vector2.Zero, null, e.DeploymentAttr("alignx"), e.DeploymentAttr("aligny"), size);
                c.Position = r.Position;
            }
            members[m.Name] = c;
        }
        if (content.NoEntry && members.GetValueOrDefault("contEntry") is { } entry) entry.Visible = false;
        if (members.GetValueOrDefault("percent") is UiNode { Label: { } label }) label.Text = "";
        if (members.GetValueOrDefault("textProgress") is UiNode { Label: { } progressLabel }) progressLabel.Text = "";
    }

    void OnListClicked(UiGoodList list, int index)
    {
        if (membersKind != SelectionKind.Depot || index >= list.Items.Count || list.Items[index].Entry?.Good is not { } good) return;
        GoodClicked?.Invoke(good);
    }

    void RefreshMembers(InfoBoxContent content)
    {
        if (element is null || membersKind != content.Kind) return;
        switch (content.Kind)
        {
            case SelectionKind.Flag:
                // InfoBoxFlag::Update S 00638b10: a package per button while the 12 buttons last, no counts
                SetFixedList("listGoods", content.List);
                break;
            case SelectionKind.Construction:
            {
                // S 006397e0: the building's icon and tooltip, the bar and "%.0f%%", the material list, the builder
                if (members.GetValueOrDefault("picBuilding") is UiNode pic && content.Building is { } def)
                {
                    SetPicture(pic, Picture(icons.Of(def)));
                    // the building tip (TooltipCache kind 0) with the type as data, its name as description
                    UiTips.SetProvider(pic, RichTipKinds.Building, def);
                    pic.TooltipText = def.Name;
                    pic.MouseFilter = MouseFilterEnum.Pass;
                }
                if (content.Progress is { } progress)
                {
                    if (members.GetValueOrDefault("progress") is UiProgress bar) bar.Value = progress;
                    if (members.GetValueOrDefault("textProgress") is UiNode { Label: { } text }) text.Text = InfoBoxContent.Percent(progress);
                }
                SetList("listMaterial", content.List, -1);
                SetWorker("picWorker", content.Worker);
                break;
            }
            case SelectionKind.Production or SelectionKind.ProductionPlain or SelectionKind.Mine:
            {
                // S 00635c50: the percent text and bar, the inputs (the first stockLimit × inputs slots shown), the products, the worker
                if (content.Productivity is { } p)
                {
                    if (members.GetValueOrDefault("percent") is UiNode { Label: { } text }) text.Text = InfoBoxContent.ProductivityPercent(p);
                    if (members.GetValueOrDefault("productivity") is UiProgress bar) bar.Value = p * 100f * 0.01f;
                }
                SetList("entryGoods", content.List, content.ListSlots);
                SetProduct("product0", content.Product0);
                SetProduct("product1", content.Product1);
                // a lone product sits in the middle (its offset reset to 0); with a second one it keeps its layout offset
                if (members.GetValueOrDefault("product0") is { } p0 && element.Child("product0") is { Exists: true } p0e
                    && members.GetValueOrDefault("contProduct") is { } cont)
                {
                    var r = p0e.Rect(cont.Size, ui!.Screen);
                    p0.Position = content.Product1 is null ? r.Position - (p0e.DeploymentPair("offset") ?? Vector2.Zero) : r.Position;
                }
                if (members.GetValueOrDefault("product1") is { } p1) p1.Visible = content.Product1 is not null;
                SetWorker("worker", content.Worker);
                break;
            }
            case SelectionKind.Depot:
                SetList("goods", content.List, -1);
                if (members.GetValueOrDefault("goods") is UiGoodList goods)
                    foreach (var b in goods.Items)
                        if (b.Entry?.Good is { } g) b.SetArrow(content.Flags.TryGetValue(g, out var on) && on);
                // the soldiers' tab is not built: its button stays hidden (S 00633b60 hides it for stores that are not castles)
                if (members.GetValueOrDefault("tab") is UiTabs tabs && tabs.Buttons.Count > 1) tabs.Buttons[1].Visible = false;
                break;
            case SelectionKind.BuildingDefault or SelectionKind.BuildingDefaultScholar:
                SetWorker("worker", content.Worker);
                break;
            default:
                RefreshMilitary(content);
                RefreshSacrifice(content);
                break;
        }
    }

    void SetList(string name, IReadOnlyList<GoodSlot> entries, int visible)
    {
        if (members.GetValueOrDefault(name) is not UiGoodList list) return;
        var key = name + "|" + visible + "|" + string.Join(",", entries.Select(e => $"{e.Good?.Key}:{e.Amount}:{e.Extra}:{e.Arrow}:{e.NotAvailable}"));
        if (key == listKey) return;
        listKey = key;
        int count = Math.Max(entries.Count, visible);
        if (list.Items.Count != count) list.SetCount(count);
        list.SetEntries(entries, Look);
        // the production box shows the first stockLimit × inputs slots and hides the rest (S 00635c50), then fits the list to
        // them and centres it again in its container
        for (int i = 0; i < list.Items.Count; i++) list.Items[i].Visible = visible < 0 || i < visible;
        if (visible >= 0 && list.GetParent() is Control parent && element?.Child(name) is { Exists: true } e)
        {
            var bounds = list.VisibleBounds();
            var r = UiElement.Resolve(e.DeploymentPair("pos") ?? Vector2.Zero, e.DeploymentPair("offset") ?? Vector2.Zero, bounds.End,
                null, e.DeploymentAttr("alignx"), e.DeploymentAttr("aligny"), parent.Size);
            list.Position = r.Position;
            list.Size = bounds.End;
        }
    }

    // a list whose buttons stay as its constructor made them (GoodList::SetEntries S 00649100: the entries beyond them are
    // not shown, the buttons beyond the entries are cleared)
    void SetFixedList(string name, IReadOnlyList<GoodSlot> entries)
    {
        if (members.GetValueOrDefault(name) is not UiGoodList list) return;
        var key = name + "|" + string.Join(",", entries.Select(e => $"{e.Good?.Key}:{e.Unit.Value}"));
        if (key == listKey) return;
        listKey = key;
        list.SetEntries(entries, Look);
    }

    void SetWorker(string name, GoodSlot? worker)
    {
        if (members.GetValueOrDefault(name) is not UiGoodButton b) return;
        if (worker is { } w)
        {
            var (icon, tip) = Look(w);
            b.Set(w, false, icon, tip);
        }
        else b.Clear();
    }

    void SetProduct(string name, ProductSlot? product)
    {
        if (members.GetValueOrDefault(name) is not UiNode pic) return;
        if (product is null) return;
        SetPicture(pic, Picture(goods.Of(product.IconName)));
        // the good tip (TooltipCache kind 2, S 00635c50) with the good as data, its name as description
        UiTips.SetProvider(pic, RichTipKinds.Good, product.Good);
        pic.TooltipText = (product.Good.Definition as GoodDef)?.Name ?? product.Good.Key ?? "";
        pic.MouseFilter = MouseFilterEnum.Pass;
    }

    (Texture2D? Icon, string? Tip) Look(GoodSlot slot)
    {
        string? name = (slot.Good?.Definition as GoodDef)?.Name ?? slot.Good?.Key;
        return (name is null ? null : Picture(goods.Of(name)), name);
    }

    // a picture widget's shape replaced, or added when the layout gives it none
    static void SetPicture(UiNode node, Texture2D? picture)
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
