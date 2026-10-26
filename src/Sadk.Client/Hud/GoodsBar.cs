using System.Xml.Linq;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// One <c>&lt;Set name tribe&gt;</c> of <c>goodinfosets.xml</c> (<c>nMenu::GoodSet</c>, 0x5c bytes; <c>GoodSet::LoadFromXml</c>
/// S 00629ce0): its name, its tribe's name and the names of its goods in file order.
/// </summary>
public sealed record GoodSet(string Name, string Tribe, IReadOnlyList<string> Goods);

/// <summary>
/// The goods bar's sets (<c>nMenu::GoodSetsReader</c>, read from <c>goodinfosets.xml</c> by its constructor S 0062a4b0;
/// hud-panels.md §3.2.1): every child of the root named <c>set</c> (compared without case, <c>OnXmlLoaded</c> S 0062a820) and in
/// it every child named <c>Good</c> (likewise). A set's tribe is found by its name (<c>PropertiesDb::FindTribeIdByName</c>), a
/// good by its name among the tribe's goods (<c>TribeProperty::FindGoodIdByName</c>).
/// </summary>
public static class GoodSets
{
    /// <summary>
    /// The document the original reads (its layout folder).
    /// </summary>
    public const string File = "game/ui/layout/goodinfosets.xml";

    public static IReadOnlyList<GoodSet> Read(XDocument? doc)
    {
        var sets = new List<GoodSet>();
        if (doc?.Root is not { } root) return sets;
        foreach (var s in root.Elements().Where(e => e.Name.LocalName.Equals("set", StringComparison.OrdinalIgnoreCase)))
            sets.Add(new GoodSet((string?)s.Attribute("name") ?? "", (string?)s.Attribute("tribe") ?? "",
                s.Elements().Where(e => e.Name.LocalName.Equals("Good", StringComparison.OrdinalIgnoreCase))
                    .Select(e => (string?)e.Attribute("name") ?? "").ToList()));
        return sets;
    }

    /// <summary>
    /// <c>GoodSetsReader::CountSetsForTribe</c> S 00628680: the sets of a tribe.
    /// </summary>
    public static int CountForTribe(IReadOnlyList<GoodSet> sets, string tribe) => sets.Count(s => s.Tribe == tribe);

    /// <summary>
    /// <c>GoodSetsReader::GetNthSetForTribe</c> S 00628590: the tribe's <paramref name="index"/>-th set, else the first set of
    /// the file; null without sets.
    /// </summary>
    public static GoodSet? NthForTribe(IReadOnlyList<GoodSet> sets, int index, string tribe)
    {
        int n = 0;
        foreach (var s in sets)
            if (s.Tribe == tribe && n++ == index) return s;
        return sets.Count > 0 ? sets[0] : null;
    }

    /// <summary>
    /// A set's good by its name among the tribe's goods (<c>TribeProperty::FindGoodIdByName</c>), null when the tribe has none
    /// of that name (the original's −1: an entry that is not refreshed).
    /// </summary>
    public static RegistryEntry? Resolve(TribeDef? tribe, string name) =>
        tribe?.Goods.Select(r => r.Entry).FirstOrDefault(e => e?.Definition is GoodDef g && g.Name == name);
}

/// <summary>
/// The small goods icons of <c>iconconfig.xml &lt;SmallGoods&gt;</c> (32 × 32 in <c>ui_ingame3</c>; <c>IconConfig +0x28</c>, filled by
/// <c>IconConfig::LoadFromXml</c> S 00611320 for every good by its name with spaces made <c>_</c>), the pictures of the goods
/// bar (<c>GoodInfo::Refresh</c> S 006460d0 reads that map; a good without one hides its picture). Looked up by the exact,
/// case-sensitive name ([known] S 00611320 with <c>XmlDoc::FindChild</c> S 006e7980: a byte compare (S 00408080) of equal
/// lengths; unlike the building section, the goods' names are not lowercased), the first element of that name.
/// </summary>
public sealed class SmallGoodIcons
{
    readonly Dictionary<string, UiPicture> icons = new(StringComparer.Ordinal);

    public int Count => icons.Count;

    public static SmallGoodIcons Read(XDocument? doc)
    {
        var g = new SmallGoodIcons();
        foreach (var e in doc?.Root?.Element("SmallGoods")?.Elements() ?? Enumerable.Empty<XElement>())
        {
            var texture = (string?)e.Attribute("texture");
            var pos = BuildMenuLayout.Pair(e, "pos");
            var size = BuildMenuLayout.Pair(e, "size");
            if (texture is null || pos is null || size is null) continue;
            g.icons.TryAdd(e.Name.LocalName, new UiPicture($"game/gfx/{texture}.dds", new Rect2(pos.Value, size.Value)));
        }
        return g;
    }

    /// <summary>
    /// A good's small icon by its name, null when the section has none.
    /// </summary>
    public UiPicture? Of(string goodName) => icons.GetValueOrDefault(goodName.Replace(' ', '_'));
}

/// <summary>
/// <c>GameQuery_GetPlayerGoodStockAndPending(player, good)</c> S 00533c40 (hud-panels.md §3.2.2), the goods bar's and both
/// statistics lists' numbers, read from core.game's simulation:
/// <list type="bullet">
/// <item><description><c>amount</c>: the good in the player's stock and in its mobile stock (<c>Player +0xa0</c>, <c>+0x34</c>);</description></item>
/// <item><description><c>delta</c>, starting at 0: for the tribe's tool good (<c>TribeProperty +0xbc</c>) −1 per open settler order of the
/// player whose settler good costs that good (<c>OrderSystem</c> list, <c>GoodAmountList_HasPositiveAmount</c>); −1 per need of
/// the player for the good whose target is no building or a building that is not a depot (the transport's need list, the
/// target property's <c>+0x54</c>, the depot flag; [known] S 00533c40, disassembly 00533d7b-00533da2: the building reference
/// invalid (a ship need), or <c>BuildingProperty +0x54</c> == 0, written only by <c>bp_setDepot</c> S 0054d320); +1 per building of the player whose product
/// slot 0 is the good and whose first worker is in a work cycle (<c>Worker::IsInWorkCycle</c> S 0065c7d0, the worker's
/// virtual slot +0x28, ai-player.md).</description></item>
/// </list>
/// It reads the simulation's systems directly (a presentation read; no engine view carries it yet).
/// </summary>
public static class GoodStockQuery
{
    public static (int Amount, int Delta) Of(World world, int player, RegistryEntry good)
    {
        if (!world.TryGetSystem<PlayerTable>(out var players) || !PlayerTable.IsSlot(player)) return (0, 0);
        var p = players[player];
        int id = good.Id;
        int amount = p.Stock.CountOf(id) + p.MobileStock.CountOf(id);
        int delta = 0;
        if (p.TribeDef?.WorkerToolGood?.Entry == good && world.TryGetSystem<VillageSystem>(out var orders))
            foreach (var o in orders.Orders)
                if (OwnerOf(world, o) == player && o.Good.Definition is GoodDef settler
                    && settler.Costs.Any(c => c.Good?.Entry == good && c.Amount > 0))
                    delta--;
        if (world.TryGetSystem<TransportSystem>(out var transport))
            foreach (var n in transport.Needs)
            {
                int owner = n.Building?.Owner ?? (world.TryGet<IEntityView>(n.Ship, out var ship) ? ship.Owner : -1);
                if (owner == player && n.Good == good && (n.Building is null || !n.Building.Definition.Depot)) delta--;
            }
        if (world.TryGetSystem<VillageSystem>(out var village) && world.TryGetSystem<SettlerSystem>(out var settlers))
            foreach (var b in village.Buildings)
                if (b.Owner == player && b.Definition.Production.Product.Good?.Entry == good && b.WorkerCount > 0
                    && b.WorkerSlots.Count > 0 && settlers.ById(b.WorkerSlots[0]) is { IsInWorkCycle: true })
                    delta++;
        return (amount, delta);
    }

    // an order's player: its building's, else its flag's, street's or ship's owner (Need::GetOwner, the order's vtbl +4)
    static int OwnerOf(World world, SettlerOrder o)
    {
        if (o.Building is { } b) return b.Owner;
        foreach (var target in new[] { o.Flag, o.Street, o.Ship })
            if (target.IsValid && world.TryGet<IEntityView>(target, out var v)) return v.Owner;
        return -1;
    }
}

/// <summary>
/// The goods bar top right (<c>nMenu::GoodInfoPanel</c>, <c>menuingame.xml &lt;goodInfoPanel&gt;</c>; hud-panels.md §2.3, §3.2.1,
/// ingame-ui.md §3.8.3): the panel's picture (<c>ui_ingame 600 0 420 32</c>), the <c>selector</c> (no picture but on hover,
/// <c>mapping_cursorover="568 0 29 24"</c>, tip <c>!game_ui_v</c>) and four entries built from the shared <c>&lt;goodInfo&gt;</c> at the
/// places of <c>goodInfo0..3</c>: the good's icon (<c>picGood</c>, from <c>iconconfig.xml &lt;SmallGoods&gt;</c>, the map at <c>IconConfig +0x28</c> that
/// <c>IconConfig::LoadFromXml</c> S 00611320 fills from that section; hidden when it has none) and the
/// text <c>"&lt;amount&gt; / &lt;delta&gt;"</c> with <c>+</c> before a positive delta in <c>small_no_alias_white</c>, coloured
/// <c>textColRed</c> when <c>amount &lt; −delta</c>, else <c>textColGreen</c> (<c>textColOrange</c> is read by the original but never
/// used); the good's name as tooltip (<c>GoodInfo::Refresh</c> S 006460d0, <c>SetupGoodTooltip</c> S 00645e90), refreshed every
/// frame (S 00646310).
/// <para>
/// On entering a match the set <c>currentSetIndex</c> (0) of the local tribe is applied (<c>RefreshGoodSet</c> S 00628780,
/// <c>ApplyGoodSet</c> S 00628720: the set's first four goods); a click on <c>selector</c> advances to the tribe's next set,
/// wrapping (<c>OnChildClicked</c> S 006287b0). The layout's <c>good</c> attributes are replaced so before the first frame.
/// </para>
/// </summary>
public sealed partial class GoodsBar : Control
{
    readonly ISimHost host = null!;
    readonly int local;
    readonly IReadOnlyList<GoodSet> sets = Array.Empty<GoodSet>();
    readonly SmallGoodIcons icons = null!;
    readonly UiBuilder ui = null!;
    readonly Entry[] entries = Array.Empty<Entry>();
    readonly Color red, green;
    TribeDef? tribe;

    sealed class Entry
    {
        public required Control Root;
        public TextureRect? Icon;
        public Label? Label;
        public RegistryEntry? Good;
    }

    public GoodsBar() { }

    /// <param name="ui">builds the members</param>
    /// <param name="panel">the built <c>goodInfoPanel</c> (its picture and place come from the frame)</param>
    /// <param name="e">its element</param>
    /// <param name="sets">the sets of <c>goodinfosets.xml</c></param>
    /// <param name="icons">the goods' small icons of <c>iconconfig.xml &lt;SmallGoods&gt;</c></param>
    /// <param name="host">the world the numbers are read from</param>
    /// <param name="local">the local player</param>
    public GoodsBar(UiBuilder ui, Control panel, UiElement e, IReadOnlyList<GoodSet> sets, SmallGoodIcons icons, ISimHost host, int local)
    {
        Name = "goodsBar";
        this.ui = ui;
        this.sets = sets;
        this.icons = icons;
        this.host = host;
        this.local = local;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        panel.AddChild(this);
        var shared = e.Child("goodInfo");
        red = BuildMenuLayout.Colour(shared.Attr("textColRed")) ?? Colors.White;
        green = BuildMenuLayout.Colour(shared.Attr("textColGreen")) ?? Colors.White;
        if (ui.Build(e.Child("selector"), this, panel.Size, "button") is BaseButton selector) selector.Pressed += NextSet;
        var list = new List<Entry>();
        for (int k = 0; k < 4; k++)
        {
            var root = ui.Build(shared, this, panel.Size);
            root.Name = $"goodInfo{k}";
            if (e.Child($"goodInfo{k}").DeploymentPair("pos") is { } pos) root.Position = pos;
            var entry = new Entry { Root = root };
            var pic = ui.Build(shared.Child("picGood"), root, root.Size);
            entry.Icon = new TextureRect
            {
                Name = "Icon", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            entry.Icon.SetAnchorsPreset(LayoutPreset.FullRect);
            pic.AddChild(entry.Icon);
            pic.MouseFilter = MouseFilterEnum.Pass;
            var label = ui.Build(shared.Child("label"), root, root.Size);
            entry.Label = label.GetNodeOrNull<Label>("Text");
            if (entry.Label is not null) entry.Label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            list.Add(entry);
        }
        entries = list.ToArray();
    }

    /// <summary>
    /// <c>currentSetIndex</c> (+0x20f4): the set shown, an index among the local tribe's sets.
    /// </summary>
    public int SetIndex { get; private set; }

    /// <summary>
    /// The goods shown, null for an entry without a good.
    /// </summary>
    public IEnumerable<RegistryEntry?> Goods => entries.Select(e => e.Good);

    /// <summary>
    /// The text an entry shows now.
    /// </summary>
    public string? TextOf(int entry) => entry >= 0 && entry < entries.Length ? entries[entry].Label?.Text : null;

    /// <summary>
    /// <c>RefreshGoodSet</c> S 00628780: the set <see cref="SetIndex"/> of the local tribe (once the world is there).
    /// </summary>
    public void ApplySet()
    {
        if (host.World is not World world || !world.TryGetSystem<PlayerTable>(out var players) || !PlayerTable.IsSlot(local)) return;
        tribe = players[local].TribeDef;
        if (GoodSets.NthForTribe(sets, SetIndex, tribe?.Name ?? "") is not { } set) return;
        // ApplyGoodSet S 00628720: the first four goods; the original indexes the set without a bound
        for (int k = 0; k < entries.Length && k < set.Goods.Count; k++)
        {
            var e = entries[k];
            e.Good = GoodSets.Resolve(tribe, set.Goods[k]);
            if (e.Good is not { Definition: GoodDef g } || e.Icon?.GetParent() is not Control pic) continue;
            // the good's icon (the original applies it every frame; it does not change), the picture hidden when
            // iconconfig.xml has none; the good tip (GoodInfo::SetupGoodTooltip S 00645e90: TooltipCache kind 2, the good as data,
            // its name as description)
            e.Icon.Texture = ui.Picture(icons.Of(g.Name));
            pic.Visible = e.Icon.Texture is not null;
            UiTips.SetProvider(pic, RichTipKinds.Good, g);
            pic.TooltipText = g.Name;
        }
    }

    /// <summary>
    /// The <c>selector</c>'s click (<c>OnChildClicked</c> S 006287b0): the tribe's next set, after the last the first.
    /// </summary>
    public void NextSet()
    {
        SetIndex++;
        if (SetIndex >= GoodSets.CountForTribe(sets, tribe?.Name ?? "")) SetIndex = 0;
        ApplySet();
    }

    public override void _Process(double delta)
    {
        if (host.World is not World world) return;
        if (tribe is null) ApplySet();
        foreach (var e in entries)
        {
            if (e.Good is not { } good) continue;
            var (amount, change) = GoodStockQuery.Of(world, local, good);
            if (e.Label is null) continue;
            e.Label.Text = $"{amount} / {(change > 0 ? "+" : "")}{change}";
            e.Label.SelfModulate = amount < -change ? red : green;
        }
    }
}
