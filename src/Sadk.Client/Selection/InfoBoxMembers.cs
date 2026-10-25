using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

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

    /// <summary>
    /// A good list's counts before the layout's <c>collapse</c> (<c>aggregate</c>, +0x1ad): on from <c>GoodList::ctor</c>
    /// S 006494d0 unless the box's constructor switches it off.
    /// </summary>
    public bool Counts { get; init; }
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
    /// S 00633460, <c>InfoBoxBuildingDefault::ctor</c> S 00631ed0). The production box's parents are read from the disassembly of
    /// its constructor (the argument of each <c>Create</c> and virtual create): <c>entryGoods</c> with 12 buttons, counts off and
    /// sorting on under <c>contEntry</c>, <c>worker</c> under <c>contWorker</c>, <c>product0/1</c> (<c>AlphaFanPicture</c>s, their
    /// fans inverted) under <c>contProduct</c>, <c>productivity</c> under <c>percent</c>, <c>miniIcon</c> under it. The store's
    /// (S 00633460): <c>goods</c> on tab page 0, <c>soldiers0/1</c> with 3 buttons each and their counts on page 1 (each loads
    /// the shared <c>soldiers</c> first, <c>LoadFromXml</c> S 00632d50), <c>textSoldiers0/1</c> under their lists, <c>goods</c> with
    /// 22 buttons. The construction box's (disassembly of S 00639210): <c>iconHammers</c> under <c>progress</c>,
    /// <c>textInProgress</c> under <c>picBuilding</c>, <c>textWorkers</c> and <c>picWorker</c> under <c>contWorkers</c>,
    /// <c>listMaterial</c> with 12 buttons and its counts off and <c>textMaterial</c> under <c>contMaterial</c>, the rest on the
    /// box. The default box's (disassembly of S 00631ed0) [known]: <c>contWorker</c> on the box (00631ff9), <c>textWorker</c>
    /// under <c>contWorker</c> (00632023), <c>worker</c> under <c>contWorker</c> through the GoodButton's vtbl+8
    /// (<c>GoodButton::Create</c> S 00630370, 0063202d).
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
            new("listMaterial", GoodListKind, "contMaterial", Items: ConstructionMaterialButtons), new("textMaterial", "label", "contMaterial"),
        },
        SelectionKind.Production or SelectionKind.ProductionPlain or SelectionKind.Mine => new BoxMember[]
        {
            new("contEntry", "picture", null), new("textEntry", "label", "contEntry"),
            new("entryGoods", GoodListKind, "contEntry", Items: ProductionInputButtons),
            new("contWorker", "picture", null), new("textWorker", "label", "contWorker"), new("worker", "goodbutton", "contWorker"),
            new("contProduct", "picture", null), new("textProduct", "label", "contProduct"), new("product0", "picture", "contProduct"),
            new("product1", "picture", "contProduct"), new("percent", "label", null), new("productivity", "progressbar", "percent"),
            new("miniIcon", "picture", "productivity"),
        },
        SelectionKind.Depot => new BoxMember[]
        {
            new("tab", "tabcontrol", null), new("goods", GoodListKind, "tab:0", Items: DepotGoodButtons),
            new("soldiers0", GoodListKind, "tab:1", Items: CastleSoldierButtons) { Style = "soldiers", Counts = true },
            new("soldiers1", GoodListKind, "tab:1", Items: CastleSoldierButtons) { Style = "soldiers", Counts = true },
            new("textSoldiers0", "label", "soldiers0"), new("textSoldiers1", "label", "soldiers1"),
        },
        SelectionKind.BuildingDefault or SelectionKind.BuildingDefaultScholar => new BoxMember[]
        {
            new("contWorker", "picture", null), new("worker", "goodbutton", "contWorker"), new("textWorker", "label", "contWorker"),
        },
        _ => MilitaryMembers(kind) ?? CatapultMembers(kind) ?? SacrificeMembers(kind) ?? ShipMembers(kind),
    };

    /// <summary>
    /// The construction box's material buttons (<c>InitWithItemCount(12, contMaterial)</c>, S 00639210 at 0063974b): 6 × 2 with
    /// the layout's <c>itemsPerLine="6"</c>, all of them shown, the empty ones cleared (<c>GoodList::SetEntries</c> S 00649100).
    /// </summary>
    public const int ConstructionMaterialButtons = 12;

    /// <summary>
    /// The store's ware buttons (<c>InitWithItemCount(0x16, page 0)</c>, S 00633460): 11 × 2 with the layout's
    /// <c>itemsPerLine="11"</c>; the update clears them (<c>GoodList::ClearItems</c> S 00648f90) and writes the wares from the first
    /// free one (<c>append="true"</c>), so the buttons beyond the tribe's wares show empty.
    /// </summary>
    public const int DepotGoodButtons = 0x16;

    /// <summary>
    /// The production box's input buttons (<c>InitWithItemCount(12, contEntry)</c>, S 00635710).
    /// </summary>
    public const int ProductionInputButtons = 12;

    /// <summary>
    /// The buttons of each castle soldier list (<c>InitWithItemCount(3, page 1)</c>, S 00633460).
    /// </summary>
    public const int CastleSoldierButtons = 3;

    /// <summary>
    /// The width of the production box without its input column (<c>InfoBoxProduction::LoadFromXml</c> S 00635312: the box's
    /// width − <c>contWorker</c>'s x + <c>contEntry</c>'s x, their deployment positions).
    /// </summary>
    public static float NoEntryWidth(UiElement box, float width) =>
        width - (box.Child("contWorker").DeploymentPair("pos")?.X ?? 0) + (box.Child("contEntry").DeploymentPair("pos")?.X ?? 0);

    readonly Dictionary<string, Control> members = new(StringComparer.Ordinal);
    readonly Dictionary<string, UiAlphaFan> fans = new(StringComparer.Ordinal);
    UiElement? element;
    int membersKind = SelectionKind.None;
    string listKey = "";

    /// <summary>
    /// A store's good button was clicked (<c>InfoBoxDepot::OnChildClicked</c> S 00632e40): its good.
    /// </summary>
    public event Action<RegistryEntry>? GoodClicked;

    /// <summary>
    /// Any good button of the box was clicked (<c>GoodButton::OnClicked</c> S 0062fe50): the unique stored in the button
    /// (<c>GoodListEntry.unique</c>, <see cref="GoodSlot.Unit"/>), <see cref="EntityId.None"/> for an entry without one.
    /// </summary>
    public event Action<EntityId>? GoodButtonClicked;

    /// <summary>
    /// A member built for the box shown, or null.
    /// </summary>
    public Control? Member(string name) => members.GetValueOrDefault(name);

    void ClearMembers()
    {
        members.Clear();
        fans.Clear();
        soldierKeys[0] = soldierKeys[1] = "";
        previewTarget = EntityId.None;
        targetPicture = null;
        // InfoBoxShipRoute::ClearField1b08 S 0063c570 (UpdateDescription, when the box opens): the ship picture is drawn again
        previewShip = EntityId.None;
        shipListKeys.Clear();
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
                    GoodButtonClicked?.Invoke(k < list.Items.Count ? list.Items[k].Entry?.Unit ?? EntityId.None : EntityId.None);
                    OnListClicked(list, k);
                };
                c = list;
            }
            else c = ui!.Build(e, parent, parentSize, m.Kind);
            if (c is UiGoodButton single)
            {
                single.EmptyIcon = Picture(goods.Of(GoodIcons.EmptyGood));
                single.Pressed += () => GoodButtonClicked?.Invoke(single.Entry?.Unit ?? EntityId.None);
            }
            // the products are AlphaFanPictures made by code (AlphaFanPicture::Create S 004cdbe0: the timed texture
            // timedGoodButton.png, clipping on), their fans inverted by the box's constructor (S 00635710)
            if (m.Name is "product0" or "product1" && UiAlphaFan.Build(ui!, e, c, UiSacrificeButton.DefaultFanTexture) is { } fan)
            {
                fan.Invert = true;
                fans[m.Name] = fan;
            }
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
                SetFixedEntries("listGoods", content.List);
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
                SetFixedEntries("listMaterial", content.List);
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
                SetSlots("entryGoods", content.List, content.ListSlots);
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
                SetFixedEntries("goods", content.List);
                if (members.GetValueOrDefault("goods") is UiGoodList goods)
                    foreach (var b in goods.Items)
                        if (b.Entry?.Good is { } g) b.SetArrow(content.Flags.TryGetValue(g, out var on) && on);
                RefreshCastleSoldiers(content);
                break;
            case SelectionKind.Catapult:
                RefreshCatapult(content);
                break;
            case SelectionKind.BuildingDefault or SelectionKind.BuildingDefaultScholar:
                SetWorker("worker", content.Worker);
                break;
            case SelectionKind.Fight:
                RefreshFight(content);
                break;
            case SelectionKind.Ship or SelectionKind.ShipRoute:
                RefreshShips(content);
                break;
            default:
                RefreshMilitary(content);
                RefreshSacrifice(content);
                break;
        }
    }

    // a list whose buttons stay as its constructor or layout made them, written in full when the entries change
    // (GoodList::SetEntries S 00649100: entry i on button i while buttons last, the entries beyond them not shown, the buttons
    // beyond the entries cleared and drawn empty): every box's list shows all its slots, the empty ones included
    void SetFixedEntries(string name, IReadOnlyList<GoodSlot> entries)
    {
        if (members.GetValueOrDefault(name) is not UiGoodList list) return;
        var key = name + "|" + string.Join(",", entries.Select(e => $"{e.Good?.Key}:{e.Amount}:{e.Extra}:{e.Arrow}:{e.NotAvailable}:{e.Unit?.Value}"));
        if (key == listKey) return;
        listKey = key;
        list.SetEntries(entries, Look);
    }

    // the production box's inputs (S 00635c50): the entries on the list's 12 buttons (GoodList::SetEntries S 00649100), the first
    // stockLimit × inputs buttons shown and the others hidden, then the list fitted to them (Object::FitToChildrenBounds) and
    // placed by its deployment again
    void SetSlots(string name, IReadOnlyList<GoodSlot> entries, int visible)
    {
        if (members.GetValueOrDefault(name) is not UiGoodList list) return;
        var key = name + "|" + visible + "|" + string.Join(",", entries.Select(e => $"{e.Good?.Key}:{e.Amount}:{e.Extra}:{e.Arrow}:{e.NotAvailable}:{e.Unit?.Value}"));
        if (key == listKey) return;
        listKey = key;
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

    readonly string[] soldierKeys = { "", "" };

    // InfoBoxDepot::Update S 00633b60, the castle's part: tab button 1 shown for a castle and its two soldier lists written
    // (GoodList::SetEntries, then GoodButton::UpdateArrowFromGoodFlags S 0062fd30 on every button); for any other store the
    // button hidden and page 0 chosen when another page is active
    void RefreshCastleSoldiers(InfoBoxContent content)
    {
        if (members.GetValueOrDefault("tab") is not UiTabs tabs || tabs.Buttons.Count < 2) return;
        if (!content.SoldiersTab)
        {
            tabs.Buttons[1].Visible = false;
            if (tabs.Active > 0) tabs.Select(0, notify: false);
            return;
        }
        tabs.Buttons[1].Visible = true;
        for (int kind = 0; kind < 2 && kind < content.DepotSoldiers.Count; kind++)
        {
            if (members.GetValueOrDefault($"soldiers{kind}") is not UiGoodList list) continue;
            var entries = content.DepotSoldiers[kind];
            var key = string.Join(",", entries.Select(e => $"{e.Good?.Key}:{e.Amount}:{e.Extra}"));
            if (key != soldierKeys[kind])
            {
                soldierKeys[kind] = key;
                list.SetEntries(entries, Look);
            }
            foreach (var b in list.Items)
                b.SetArrow(b.Entry?.Good is { } g && content.Flags.TryGetValue(g, out var on) && on);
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

    // a product picture (S 00635c50): the good's icon (IconConfig::ApplyGoodIconToChild198) or the forester tree icon, the good's
    // name as tooltip, the fan's progress (AlphaFanPicture::SetProgress S 004cca10, clamped to 0..1)
    void SetProduct(string name, ProductSlot? product)
    {
        if (members.GetValueOrDefault(name) is not UiNode pic) return;
        if (product is null) return;
        SetPicture(pic, Picture(goods.Of(product.IconName)));
        // the good tip (TooltipCache kind 2, S 00635c50) with the good as data, its name as description
        UiTips.SetProvider(pic, RichTipKinds.Good, product.Good);
        pic.TooltipText = (product.Good.Definition as GoodDef)?.Name ?? product.Good.Key ?? "";
        pic.MouseFilter = MouseFilterEnum.Pass;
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
