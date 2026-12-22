using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Core.Game.ReadModel.Queries;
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
/// The small goods icons of <c>iconconfig.xml &lt;SmallGoods&gt;</c> (<see cref="Panels.IconConfig"/>; 32 × 32 in <c>ui_ingame3</c>; <c>IconConfig +0x28</c>, filled by
/// <c>IconConfig::LoadFromXml</c> S 00611320 for every good by its name with spaces made <c>_</c>), the pictures of the goods
/// bar (<c>GoodInfo::Refresh</c> S 006460d0 reads that map; a good without one hides its picture). Looked up by the exact,
/// case-sensitive name ([known] S 00611320 with <c>XmlDoc::FindChild</c> S 006e7980: a byte compare (S 00408080) of equal
/// lengths; unlike the building section, the goods' names are not lowercased), the first element of that name.
/// </summary>
public sealed class SmallGoodIcons
{
    readonly IReadOnlyDictionary<string, UiPicture> icons;

    internal SmallGoodIcons(IReadOnlyDictionary<string, UiPicture> icons) => this.icons = icons;

    public int Count => icons.Count;

    /// <summary>
    /// A good's small icon by its name, null when the section has none.
    /// </summary>
    public UiPicture? Of(string goodName) => icons.GetValueOrDefault(goodName.Replace(' ', '_'));
}

/// <summary>
/// The goods bar top right (<c>nMenu::GoodInfoPanel</c>, <c>menuingame.xml &lt;goodInfoPanel&gt;</c>; hud-panels.md §2.3, §3.2.1,
/// ingame-ui.md §3.8.3): the panel's picture (<c>ui_ingame 600 0 420 32</c>), the <c>selector</c> (no picture but on hover,
/// <c>mapping_cursorover="568 0 29 24"</c>, tip <c>!game_ui_v</c>) and four entries built from the shared <c>&lt;goodInfo&gt;</c> at the
/// places of <c>goodInfo0..3</c>: the good's icon (<c>picGood</c>, from <c>iconconfig.xml &lt;SmallGoods&gt;</c>, the map at <c>IconConfig +0x28</c> that
/// <c>IconConfig::LoadFromXml</c> S 00611320 fills from that section; hidden when it has none) and the
/// text <c>"&lt;amount&gt; / &lt;delta&gt;"</c> (<c>GameQuery_GetPlayerGoodStockAndPending</c> S 00533c40,
/// <see cref="IPlayerStockView"/>) with <c>+</c> before a positive delta in <c>small_no_alias_white</c>, coloured
/// <c>textColRed</c> when <c>amount &lt; −delta</c>, else <c>textColGreen</c> (<c>textColOrange</c> is read by the original but never
/// used); the good's name as tooltip (<c>GoodInfo::Refresh</c> S 006460d0, <c>SetupGoodTooltip</c> S 00645e90), refreshed every
/// frame (S 00646310). The remake watches each entry's figures as a standing question (<see cref="PlayerGoodBalance"/>,
/// docs/remake/sim-boundary.md §4.4): the thread that holds the world answers it with each publication, and a frame reads the
/// answer of the frame shown.
/// <para>
/// On entering a match the set <c>currentSetIndex</c> (0) of the local tribe is applied (<c>RefreshGoodSet</c> S 00628780,
/// <c>ApplyGoodSet</c> S 00628720: the set's first four goods); a click on <c>selector</c> advances to the tribe's next set,
/// wrapping (<c>OnChildClicked</c> S 006287b0). The layout's <c>good</c> attributes are replaced so before the first frame.
/// </para>
/// </summary>
public sealed partial class GoodsBar : Control
{
    readonly IMatchHost host = null!;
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
        // the good's figures as a standing question (sim-boundary.md §4.4): answered with each publication, read per frame
        public PlayerGoodBalance? Question;
        public readonly WatchedAnswer<PlayerGoodBalance, GoodBalance> Balance = new();
        // what the label shows, so a frame whose figures stand still writes nothing
        public (int Amount, int Change)? Shown;
    }

    public GoodsBar() { }

    readonly PlayerRoster players = null!;

    /// <param name="ui">builds the members</param>
    /// <param name="panel">the built <c>goodInfoPanel</c> (its picture and place come from the frame)</param>
    /// <param name="e">its element</param>
    /// <param name="sets">the sets of <c>goodinfosets.xml</c></param>
    /// <param name="icons">the goods' small icons of <c>iconconfig.xml &lt;SmallGoods&gt;</c></param>
    /// <param name="host">the tick driver whose world's views give the numbers (<see cref="IPlayerStockView"/>)</param>
    /// <param name="local">the local player</param>
    /// <param name="players">the match's player roster (the local player's tribe)</param>
    public GoodsBar(UiBuilder ui, Control panel, UiElement e, IReadOnlyList<GoodSet> sets, SmallGoodIcons icons, IMatchHost host, int local,
                    PlayerRoster players)
    {
        this.players = players;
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
        red = UiLayout.Colour(shared.Attr("textColRed")) ?? Colors.White;
        green = UiLayout.Colour(shared.Attr("textColGreen")) ?? Colors.White;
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
        if (!PlayerTable.IsSlot(local) || players.Slots == 0) return;
        tribe = players.TribeOf(local);
        if (GoodSets.NthForTribe(sets, SetIndex, tribe?.Name ?? "") is not { } set) return;
        // ApplyGoodSet S 00628720: the first four goods; the original indexes the set without a bound
        for (int k = 0; k < entries.Length && k < set.Goods.Count; k++)
        {
            var e = entries[k];
            e.Good = GoodSets.Resolve(tribe, set.Goods[k]);
            e.Question = e.Good is { } entry ? new PlayerGoodBalance(local, entry) : null;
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

    /// <summary>
    /// The entries' questions are watched no longer.
    /// </summary>
    public override void _ExitTree()
    {
        foreach (var e in entries) e.Balance.Dispose();
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (tribe is null) ApplySet();
        var world = host.World;
        foreach (var e in entries)
        {
            if (e.Question is not { } question) continue;
            var (amount, change) = e.Balance.Answer(host, world, question);
            if (e.Label is null || e.Shown == (amount, change)) continue;
            e.Shown = (amount, change);
            e.Label.Text = $"{amount} / {(change > 0 ? "+" : "")}{change}";
            e.Label.SelfModulate = amount < -change ? red : green;
        }
    }
}
