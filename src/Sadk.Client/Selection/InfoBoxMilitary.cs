using Core.Game.Military;
using Core.Game.Military.Barracks;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// A button of the barracks box that shows a cost (<c>costStd</c>, <c>costBow</c>, <c>costBoth0/1</c>, <c>upgrade</c>;
/// <c>InfoBoxCasern::Update</c> S 0063b590): the good's icon, the text <c>"%u/%u"</c> (what the stocks hold / the amount × the
/// type's <c>stockLimit</c>) and the good's name as the tooltip.
/// </summary>
public readonly record struct CostButton(RegistryEntry Good, string Text);

/// <summary>
/// What the military box (<c>InfoBoxTerritoryBuilding</c>, kind 3) and the barracks box (<c>InfoBoxCasern</c>, kind 2) show
/// (ingame-ui.md §3.6). A mod's extension of the box replaces it (<see cref="MilitaryBoxPart.Content"/>), e.g. with
/// <c>with { Soldiers = …, Capacity = … }</c>.
/// </summary>
[ModApi]
public sealed record MilitaryBoxContent
{
    // ── the military box (InfoBoxTerritoryBuilding::Update S 0063a4b0) ──

    /// <summary>
    /// The soldier slots shown: <c>GetHpScaledSoldierCapacity</c> S 0055c1a0, at most the list's 12 buttons.
    /// </summary>
    public int Capacity { get; init; }

    /// <summary>
    /// <c>GoodList::SetFromSoldiers</c> S 00649c00: one entry per garrison soldier (<c>GoodListEntry::InitFromSettler</c>
    /// S 0062fed0: amount and maximum 1, moving while it has not arrived, fighting, upgrading while paired, its life as the
    /// health bar), then one per open order of the building (its good, amount 0, maximum 1, "not available").
    /// </summary>
    public IReadOnlyList<GoodSlot> Soldiers { get; init; } = Array.Empty<GoodSlot>();

    /// <summary>
    /// <c>NVillage::Military::GetProximityZoneA</c> S 0055fbb0: 0, 1, 2 the border distance icon <c>&lt;BorderDist&gt;&lt;dist0..2&gt;</c>,
    /// −1 (the territory not active yet) the empty good icon.
    /// </summary>
    public int Zone { get; init; } = -1;

    /// <summary>
    /// <c>Hitpoints::GetRatio</c>: the <c>health</c> bar and the <c>textHealth</c> text <c>"%.0f%%"</c>.
    /// </summary>
    public float Health { get; init; } = 1f;

    // ── the barracks box (InfoBoxCasern::Update S 0063b590) ──

    /// <summary>
    /// The six company buttons <c>compStd0..2</c>, <c>compBow0..2</c>: per kind the soldier goods of the levels 0..max of the
    /// tribe (<c>SoldierLevelRange</c> ascending), with the count in the building's store and, after a <c>+</c>, the soldiers of
    /// that good on their way to it (its home settlers, <see cref="IBuildingView.HomeSettlers"/>; <c>CountByPropertyId</c>
    /// S 0053d840 over <c>Building+0x108</c>); null for a button the tribe has no level for (hidden).
    /// </summary>
    public IReadOnlyList<GoodSlot?> Company { get; init; } = Array.Empty<GoodSlot?>();

    /// <summary>
    /// The arrow of each company button: the building's good flag of its soldier good (<c>NVillage::GoodFlags::IsEnabled</c>).
    /// </summary>
    public IReadOnlyList<bool> CompanyArrows { get; init; } = Array.Empty<bool>();

    /// <summary>
    /// <c>costStd</c> / <c>costBow</c>: a cost good of the sword (bow) training slot that the other slot does not need (the
    /// last one in good order: the box writes each into the same button), null for none.
    /// </summary>
    public CostButton? CostStd { get; init; }

    /// <summary>
    /// <c>costBow</c>: as <see cref="CostStd"/> for the bow slot.
    /// </summary>
    public CostButton? CostBow { get; init; }

    /// <summary>
    /// <c>costBoth0</c>, <c>costBoth1</c>: the cost goods both slots need, their amounts summed; <c>costBoth1</c> is hidden unless
    /// there are two.
    /// </summary>
    public IReadOnlyList<CostButton> CostBoth { get; init; } = Array.Empty<CostButton>();

    /// <summary>
    /// <c>upgrade</c>: the first cost of the promotion (the tribe's upgrade good), its count in the input stock.
    /// </summary>
    public CostButton? Upgrade { get; init; }
}

/// <summary>
/// The content of the military and barracks boxes from the world's views.
/// </summary>
public static class InfoBoxMilitary
{
    /// <summary>
    /// The settler list's buttons (<c>InfoBoxTerritoryBuilding::ctor</c> S 0063a050 creates <c>settlerList</c> with 12).
    /// </summary>
    public const int SoldierButtons = 12;

    /// <summary>
    /// The company buttons per kind (<c>compStd0..2</c>, <c>compBow0..2</c>, S 0063aec0).
    /// </summary>
    public const int CompanyLevels = 3;

    /// <summary>
    /// <c>InfoBoxTerritoryBuilding::Update</c> S 0063a4b0.
    /// </summary>
    [ReadsWorld]
    public static MilitaryBoxContent Territory(IWorldView world, IBuildingView b)
    {
        if (!world.TryGet<IMilitaryBuildingView>(b.Id, out var m)) return new MilitaryBoxContent { Health = b.HitpointRatio };
        var soldiers = new List<GoodSlot>();
        foreach (var id in m.Garrison)
            if (world.TryGet<ISoldierView>(id, out var s))
                soldiers.Add(SoldierEntry(id, s));
        foreach (var good in m.OpenOrders) soldiers.Add(OrderEntry(good));
        return new MilitaryBoxContent
        {
            Capacity = Math.Min(SoldierButtons, m.Capacity), Soldiers = soldiers, Zone = m.Zone, Health = b.HitpointRatio,
        };
    }

    /// <summary>
    /// A garrison soldier's entry (<c>GoodListEntry::InitFromSettler</c> S 0062fed0): its good, amount and maximum 1, moving
    /// while it has not arrived, fighting, upgrading while paired, its life as the health bar, the soldier tip with the soldier.
    /// </summary>
    [ModApi]
    [ReadsWorld]
    public static GoodSlot SoldierEntry(EntityId id, ISoldierView s) =>
        new(s.Type, Amount: 1, Max: 1, Moving: s.NotArrived, Unit: id)
        {
            Fighting = s.Fighting, Upgrading = s.PairedSoldier.IsValid, Progress = s.LifeRatio, TipKind = RichTipKinds.Soldier,
        };

    /// <summary>
    /// An open soldier order's entry (<c>GoodList::SetFromSoldiers</c> S 00649c00): its good, amount 0, maximum 1, "not
    /// available".
    /// </summary>
    [ModApi]
    public static GoodSlot OrderEntry(RegistryEntry good) => new(good, Amount: 0, Max: 1, NotAvailable: true);

    /// <summary>
    /// <c>InfoBoxCasern::Update</c> S 0063b590 (the original takes the local player's tribe; the box shows only the local
    /// player's own barracks, so it is the owner's). The lock state of a soldier good (<c>Player::IsLocked(3, good)</c>) is asked
    /// and its answer dropped [known: no store follows the call], so it is left out.
    /// </summary>
    [ReadsWorld]
    public static MilitaryBoxContent Casern(IWorldView world, IBuildingView b, BuildingDef? def)
    {
        var company = new GoodSlot?[2 * CompanyLevels];
        var arrows = new bool[2 * CompanyLevels];
        var config = world.Config<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey);
        var tribe = world.View<IPlayersView>()?.PlayerOf(b.Owner).Tribe;
        var store = b.OutputStock.ToDictionary(kv => kv.Key, kv => kv.Value);
        var input = b.InputStock.ToDictionary(kv => kv.Key, kv => kv.Value);
        var flags = b.GoodFlags.ToDictionary(kv => kv.Key, kv => kv.Value);
        if (config is not null && tribe is not null)
            for (int kind = 0; kind < 2; kind++)
            {
                int i = 0;
                foreach (int level in SoldierTable.LevelRange(config, tribe, kind, true))
                {
                    // the original's buttons follow each other in memory; a fourth level would write the next row's
                    if (i >= CompanyLevels || SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry is not { } good) break;
                    // ReferencesSettler::CountByPropertyId S 0053d840 over the home settlers (Building+0x108): the soldiers on
                    // their way here
                    int referenced = b.HomeSettlers.Count(id => world.TryGet<IEntityView>(id, out var s) && s.Type == good);
                    company[kind * CompanyLevels + i] = new GoodSlot(good, Amount: store.GetValueOrDefault(good), Extra: referenced);
                    arrows[kind * CompanyLevels + i] = flags.TryGetValue(good, out bool on) && on;
                    i++;
                }
            }
        var content = new MilitaryBoxContent { Company = company, CompanyArrows = arrows };
        if (!world.TryGet<ISoldierTrainingView>(b.Id, out var training) || def is null) return content;
        int stockLimit = def.Production.StockLimit;
        // the cost lists of the two training slots, by good id (std::map)
        var costs = new SortedDictionary<RegistryEntry, int>[2];
        for (int slot = 0; slot < 2; slot++)
        {
            costs[slot] = new SortedDictionary<RegistryEntry, int>(Core.Game.Logic.GoodOrder.Instance);
            if (training.TrainingGood(slot)?.Definition is GoodDef soldier)
                foreach (var c in soldier.Costs)
                    if (c.Good?.Entry is { } e && c.Amount != 0) costs[slot][e] = c.Amount;
        }
        int Held(RegistryEntry g) => input.GetValueOrDefault(g) + store.GetValueOrDefault(g);
        CostButton? std = null, bow = null;
        var both = new List<CostButton>();
        var placed = new HashSet<RegistryEntry>();
        for (int slot = 0; slot < 2; slot++)
            foreach (var (good, amount) in costs[slot])
            {
                if (!costs[1 - slot].TryGetValue(good, out int other))
                {
                    var button = new CostButton(good, Ratio(Held(good), amount * stockLimit));
                    if (slot == 0) std = button;
                    else bow = button;
                }
                else if (placed.Add(good) && both.Count < 2)
                    both.Add(new CostButton(good, Ratio(Held(good), stockLimit * (other + amount))));
            }
        CostButton? upgrade = null;
        if (training.UpgradeCost.Count > 0)
        {
            var (good, amount) = training.UpgradeCost[0];
            upgrade = new CostButton(good, Ratio(input.GetValueOrDefault(good), stockLimit * amount));
        }
        return content with { CostStd = std, CostBow = bow, CostBoth = both, Upgrade = upgrade };
    }

    /// <summary>
    /// <c>"%u/%u"</c>.
    /// </summary>
    public static string Ratio(int have, int need) => $"{(uint)have}/{(uint)need}";

    /// <summary>
    /// The health text of the military box: <c>"%.0f%%"</c> of the ratio × 100 (S 0063a4b0, the double 100 at S 007d8ff0).
    /// </summary>
    public static string HealthPercent(float ratio) => InfoBoxContent.Percent(ratio);
}

/// <summary>
/// The content of the territory building's and the barracks' box (<see cref="MilitaryBoxPart"/>): the box's values
/// (<see cref="MilitaryBoxContent"/>), which a mod's content reader may replace (<see cref="InfoBoxes.Extensions"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MilitaryShown : BoxContent
{
    /// <summary>
    /// The barracks' box (<c>InfoBoxCasern</c>), else the territory building's.
    /// </summary>
    public bool Casern { get; init; }

    public override bool HeadlineFromBuilding => true;

    /// <summary>
    /// The content shown; null without a selected building. A content reader may replace it after the box's own read (the
    /// garrison slots mod's groups).
    /// </summary>
    public MilitaryBoxContent? Content { get; set; }

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        Content = null;
        if (target.Kind != GameSelection.Building || !world.TryGet<IBuildingView>(target.Id, out var b)) return;
        Content = Casern ? InfoBoxMilitary.Casern(world, b, Building) : InfoBoxMilitary.Territory(world, b);
    }
}

/// <summary>
/// The military box (<c>InfoBoxTerritoryBuilding</c>, kind 3; <c>InfoBoxTerritoryBuilding::Update</c> S 0063a4b0) and the
/// barracks box (<c>InfoBoxCasern</c>, kind 2; <c>InfoBoxCasern::Update</c> S 0063b590): <see cref="Content"/>. A mod changes
/// what they show with an extension (<see cref="InfoBoxes.Extensions"/>) that replaces <see cref="Content"/> in its update and draws
/// over the members in its refresh; a click on the soldier list reaches it first (<see cref="InfoBoxExtension.ListClicked"/>).
/// </summary>
public sealed class MilitaryBoxPart : InfoBoxPart<MilitaryShown>
{
    static readonly string[] CompanyNames = { "compStd0", "compStd1", "compStd2", "compBow0", "compBow1", "compBow2" };
    readonly bool casern;
    readonly HashSet<Control> wired = new();
    int shownZone = int.MinValue;

    /// <param name="casern">the barracks box, else the military box</param>
    public MilitaryBoxPart(bool casern) => this.casern = casern;

    /// <summary>
    /// The members of the military box (<c>InfoBoxTerritoryBuilding::ctor</c> S 0063a050, read from the disassembly: each
    /// member's parent is the argument of its <c>Create</c>; <c>settlerList</c> is made with 12 buttons under
    /// <c>contSoldiers</c>).
    /// </summary>
    public static readonly BoxMember[] TerritoryMembers =
    {
        new("health", "progressbar", null), new("textHealth", "label", null), new("contSoldiers", "picture", null),
        new("textSoldiers", "label", "contSoldiers"), new("settlerList", InfoBoxView.GoodListKind, "contSoldiers"),
        new("contBorderDist", "picture", null), new("textBorderDist", "label", "contBorderDist"),
        new("borderDist", "picture", "contBorderDist"), new("textNumSoldiers", "label", null),
    };

    /// <summary>
    /// The members of the barracks box (<c>InfoBoxCasern::ctor</c> S 0063aec0; every button loads the shared element
    /// <c>buttons</c> first and every container <c>containers</c>, <c>BindChildControls</c> S 0063a8c0). The parents [known]
    /// (disassembly of S 0063aec0): the six company GoodButtons are created through vtbl+8 (<c>GoodButton::Create</c> S 00630370)
    /// under <c>contCompany</c> (0063b1bf..0063b258); <c>costStd</c>, <c>costBow</c>, <c>costBoth0</c>, <c>costBoth1</c> through
    /// the PictureButton's vtbl+0x90 under <c>contCosts</c> (0063b344, 0063b3a3, 0063b402, 0063b461); <c>upgrade</c> through
    /// vtbl+0x90 under <c>contUpgrade</c> (0063b555).
    /// <para>[TODO] S 0063aec0: those five cost and upgrade buttons are plain PictureButtons (kind 0xc), not GoodButtons as built
    /// here; a sixth PictureButton (+0xc7f0, 0063b074) is constructed but never created or bound.</para>
    /// </summary>
    public static readonly BoxMember[] CasernMembers =
    {
        new("contCompany", "picture", null) { Style = "containers" }, new("textCompany", "label", "contCompany"),
        new("compStd0", "goodbutton", "contCompany") { Style = "buttons" }, new("compStd1", "goodbutton", "contCompany") { Style = "buttons" },
        new("compStd2", "goodbutton", "contCompany") { Style = "buttons" }, new("compBow0", "goodbutton", "contCompany") { Style = "buttons" },
        new("compBow1", "goodbutton", "contCompany") { Style = "buttons" }, new("compBow2", "goodbutton", "contCompany") { Style = "buttons" },
        new("contCosts", "picture", null) { Style = "containers" }, new("textCosts", "label", "contCosts"),
        new("costStd", "goodbutton", "contCosts") { Style = "buttons" }, new("costBow", "goodbutton", "contCosts") { Style = "buttons" },
        new("costBoth0", "goodbutton", "contCosts") { Style = "buttons" }, new("costBoth1", "goodbutton", "contCosts") { Style = "buttons" },
        new("contUpgrade", "picture", null) { Style = "containers" }, new("textUpgrade", "label", "contUpgrade"),
        new("upgrade", "goodbutton", "contUpgrade") { Style = "buttons" },
    };

    public override BoxContent NewContent() => new MilitaryShown { Casern = casern };

    /// <summary>
    /// The content shown (<see cref="MilitaryShown.Content"/>); null without a selected building.
    /// </summary>
    [ModApi]
    public MilitaryBoxContent? Content => Shown.Content;

    public override void Refresh()
    {
        base.Refresh();
        if (View is not { } view || Content is not { } m) return;
        if (casern) RefreshCasern(view, m);
        else RefreshTerritory(view, m);
    }

    // the refresh writes nothing without a building; the barracks' cost buttons only for the costs there are
    internal override bool ShowsAgain =>
        Content is { } m && (!casern || m.CostStd is not null && m.CostBow is not null && m.Upgrade is not null && m.CostBoth.Count > 0);

    // the zone's picture is written again (the company buttons stay wired: they are the same controls)
    internal override void Reopened() => shownZone = int.MinValue;

    // InfoBoxTerritoryBuilding::Update S 0063a4b0
    void RefreshTerritory(InfoBoxView view, MilitaryBoxContent m)
    {
        if (view.Member("settlerList") is UiGoodList list)
        {
            if (list.Items.Count != InfoBoxMilitary.SoldierButtons) list.SetCount(InfoBoxMilitary.SoldierButtons);
            // the first capacity buttons shown, the entries written (the rest cleared), the buttons capacity..11 hidden
            if (view.SetEntries("settlerList", m.Soldiers, m.Capacity))
                for (int i = 0; i < list.Items.Count; i++) list.Items[i].Visible = i < m.Capacity;
        }
        // borderDistIcon0..2 by the zone, the empty good icon while it is −1
        if (view.Member("borderDist") is UiNode dist && m.Zone != shownZone)
        {
            shownZone = m.Zone;
            var icon = m.Zone is >= 0 and <= 2 ? view.Goods.Icon("BorderDist", $"dist{m.Zone}") : view.Goods.Of("EmptyGood");
            InfoBoxView.SetPicture(dist, view.Picture(icon));
        }
        if (view.Member("health") is UiProgress bar) bar.Value = m.Health;
        if (view.Member("textHealth") is UiNode { Label: { } health }) health.Text = InfoBoxMilitary.HealthPercent(m.Health);
        // the box formats its soldierCountFormat (+0x271c), which only the constructor writes (empty), into the label each
        // frame [known: no other writer], so the layout's "!IS BEING ATTACKED BY %u SOLDIERS" never shows
        if (view.Member("textNumSoldiers") is UiNode { Label: { } attacked }) attacked.Text = "";
    }

    // InfoBoxCasern::Update S 0063b590 and its button polling S 0063abc0
    void RefreshCasern(InfoBoxView view, MilitaryBoxContent m)
    {
        for (int i = 0; i < CompanyNames.Length; i++)
        {
            if (view.Member(CompanyNames[i]) is not UiGoodButton b) continue;
            if (wired.Add(b)) b.Pressed += () => OnCompanyPressed(b);
            var entry = i < m.Company.Count ? m.Company[i] : null;
            b.Visible = entry is not null;
            if (entry is not { } slot) continue;
            if (b.Entry != slot)
            {
                var (icon, tip) = view.Look(slot);
                b.Set(slot, true, icon, tip);
            }
            b.SetArrow(i < m.CompanyArrows.Count && m.CompanyArrows[i]);
        }
        SetCost(view, "costStd", m.CostStd);
        SetCost(view, "costBow", m.CostBow);
        for (int i = 0; i < m.CostBoth.Count; i++)
        {
            SetCost(view, $"costBoth{i}", m.CostBoth[i]);
            if (view.Member($"costBoth{i}") is { } both) both.Visible = true;
        }
        if (m.CostBoth.Count != 2 && view.Member("costBoth1") is { } second) second.Visible = false;
        SetCost(view, "upgrade", m.Upgrade);
    }

    // a company button's click (S 0063abc0): 0x2001E for its soldier good
    void OnCompanyPressed(UiGoodButton b)
    {
        if (b.Entry?.Good is { } good) View?.Selection?.ToggleGoodFlag(good);
    }

    // a cost button: the good's icon, "%u/%u" and the good's name (IconConfig::ApplyGoodIconToChild468, Tip::SetDescription)
    static void SetCost(InfoBoxView view, string name, CostButton? cost)
    {
        if (cost is not { } c || view.Member(name) is not UiGoodButton b) return;
        var (icon, tip) = view.Look(new GoodSlot(c.Good));
        if (b.Icon is not null) b.Icon.Texture = icon ?? b.DefaultIcon;
        if (b.Label is not null) b.Label.Text = c.Text;
        b.TooltipText = tip ?? "";
    }
}
