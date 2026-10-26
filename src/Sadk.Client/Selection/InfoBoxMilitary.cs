using Core.Game.Military;
using Core.Game.Military.Barracks;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// A button of the barracks box that shows a cost (<c>costStd</c>, <c>costBow</c>, <c>costBoth0/1</c>, <c>upgrade</c>;
/// <c>InfoBoxCasern::Update</c> S 0063b590): the good's icon, the text <c>"%u/%u"</c> (what the stocks hold / the amount × the
/// type's <c>stockLimit</c>) and the good's name as the tooltip.
/// </summary>
public readonly record struct CostButton(RegistryEntry Good, string Text);

/// <summary>
/// What the military box (<c>InfoBoxTerritoryBuilding</c>, kind 3) and the barracks box (<c>InfoBoxCasern</c>, kind 2) show
/// (ingame-ui.md §3.6).
/// </summary>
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
    /// tribe (<c>SoldierLevelRange</c> ascending), with the count in the building's store and, after a <c>+</c>, the settlers of
    /// that good the building references; null for a button the tribe has no level for (hidden).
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
    /// The box's content for the selected building.
    /// </summary>
    public static InfoBoxContent Content(IWorldView world, IBuildingView b, InfoBoxContent content) => content.Kind switch
    {
        SelectionKind.TerritoryBuilding => content with { Military = Territory(world, b) },
        SelectionKind.Casern => content with { Military = Casern(world, b, content.Building) },
        _ => content,
    };

    /// <summary>
    /// <c>InfoBoxTerritoryBuilding::Update</c> S 0063a4b0.
    /// </summary>
    static MilitaryBoxContent Territory(IWorldView world, IBuildingView b)
    {
        if (!world.TryGet<IMilitaryBuildingView>(b.Id, out var m)) return new MilitaryBoxContent { Health = b.HitpointRatio };
        var soldiers = new List<GoodSlot>();
        foreach (var id in m.Garrison)
            if (world.TryGet<ISoldierView>(id, out var s))
                soldiers.Add(new GoodSlot(s.Type, Amount: 1, Max: 1, Moving: s.NotArrived, Unit: id)
                {
                    Fighting = s.Fighting, Upgrading = s.PairedSoldier.IsValid, Progress = s.LifeRatio, TipKind = RichTipKinds.Soldier,
                });
        foreach (var good in m.OpenOrders) soldiers.Add(new GoodSlot(good, Amount: 0, Max: 1, NotAvailable: true));
        return new MilitaryBoxContent
        {
            Capacity = Math.Min(SoldierButtons, m.Capacity), Soldiers = soldiers, Zone = m.Zone, Health = b.HitpointRatio,
        };
    }

    /// <summary>
    /// <c>InfoBoxCasern::Update</c> S 0063b590 (the original takes the local player's tribe; the box shows only the local
    /// player's own barracks, so it is the owner's). The lock state of a soldier good (<c>Player::IsLocked(3, good)</c>) is asked
    /// and its answer dropped [known: no store follows the call], so it is left out.
    /// </summary>
    static MilitaryBoxContent Casern(IWorldView world, IBuildingView b, BuildingDef? def)
    {
        var company = new GoodSlot?[2 * CompanyLevels];
        var arrows = new bool[2 * CompanyLevels];
        var config = world.View<MilitarySystem>()?.Config;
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
                    int referenced = b.DepotSettlers.Count(id => world.TryGet<IEntityView>(id, out var s) && s.Type == good);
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

// the military and barracks boxes' members
public sealed partial class InfoBoxView
{
    static readonly string[] CompanyNames = { "compStd0", "compStd1", "compStd2", "compBow0", "compBow1", "compBow2" };
    readonly HashSet<Control> wired = new();

    /// <summary>
    /// The members of the military box (<c>InfoBoxTerritoryBuilding::ctor</c> S 0063a050, read from the disassembly: each
    /// member's parent is the argument of its <c>Create</c>; <c>settlerList</c> is made with 12 buttons under
    /// <c>contSoldiers</c>) and of the barracks box (<c>InfoBoxCasern::ctor</c> S 0063aec0; every button loads the shared
    /// element <c>buttons</c> first and every container <c>containers</c>, <c>BindChildControls</c> S 0063a8c0). The barracks
    /// box's parents [known] (disassembly of S 0063aec0): the six company GoodButtons are created through vtbl+8
    /// (<c>GoodButton::Create</c> S 00630370) under <c>contCompany</c> (0063b1bf..0063b258); <c>costStd</c>, <c>costBow</c>,
    /// <c>costBoth0</c>, <c>costBoth1</c> through the PictureButton's vtbl+0x90 under <c>contCosts</c> (0063b344, 0063b3a3,
    /// 0063b402, 0063b461); <c>upgrade</c> through vtbl+0x90 under <c>contUpgrade</c> (0063b555).
    /// <para>[TODO] S 0063aec0: those five cost and upgrade buttons are plain PictureButtons (kind 0xc), not GoodButtons as built
    /// here; a sixth PictureButton (+0xc7f0, 0063b074) is constructed but never created or bound.</para>
    /// </summary>
    static IReadOnlyList<BoxMember>? MilitaryMembers(int kind) => kind switch
    {
        SelectionKind.TerritoryBuilding => new BoxMember[]
        {
            new("health", "progressbar", null), new("textHealth", "label", null), new("contSoldiers", "picture", null),
            new("textSoldiers", "label", "contSoldiers"), new("settlerList", GoodListKind, "contSoldiers"),
            new("contBorderDist", "picture", null), new("textBorderDist", "label", "contBorderDist"),
            new("borderDist", "picture", "contBorderDist"), new("textNumSoldiers", "label", null),
        },
        SelectionKind.Casern => new BoxMember[]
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
        },
        _ => null,
    };

    void RefreshMilitary(InfoBoxContent content)
    {
        if (content.Military is not { } m) return;
        if (content.Kind == SelectionKind.TerritoryBuilding) RefreshTerritory(m);
        else if (content.Kind == SelectionKind.Casern) RefreshCasern(m);
    }

    // InfoBoxTerritoryBuilding::Update S 0063a4b0
    void RefreshTerritory(MilitaryBoxContent m)
    {
        if (members.GetValueOrDefault("settlerList") is UiGoodList list)
        {
            if (list.Items.Count != InfoBoxMilitary.SoldierButtons) list.SetCount(InfoBoxMilitary.SoldierButtons);
            var key = "soldiers|" + m.Capacity + "|" + string.Join(",", m.Soldiers.Select(e =>
                $"{e.Good?.Key}:{e.Amount}:{e.Moving}:{e.Fighting}:{e.Upgrading}:{e.NotAvailable}:{e.Progress:0.###}"));
            if (key != listKey)
            {
                listKey = key;
                // the first capacity buttons shown, the entries written (the rest cleared), the buttons capacity..11 hidden
                list.SetEntries(m.Soldiers, Look);
                for (int i = 0; i < list.Items.Count; i++) list.Items[i].Visible = i < m.Capacity;
            }
        }
        // borderDistIcon0..2 by the zone, the empty good icon while it is −1
        if (members.GetValueOrDefault("borderDist") is UiNode dist)
        {
            var icon = m.Zone is >= 0 and <= 2 ? goods.Icon("BorderDist", $"dist{m.Zone}") : goods.Of("EmptyGood");
            SetPicture(dist, Picture(icon));
        }
        if (members.GetValueOrDefault("health") is UiProgress bar) bar.Value = m.Health;
        if (members.GetValueOrDefault("textHealth") is UiNode { Label: { } health }) health.Text = InfoBoxMilitary.HealthPercent(m.Health);
        // the box formats its soldierCountFormat (+0x271c), which only the constructor writes (empty), into the label each
        // frame [known: no other writer], so the layout's "!IS BEING ATTACKED BY %u SOLDIERS" never shows
        if (members.GetValueOrDefault("textNumSoldiers") is UiNode { Label: { } attacked }) attacked.Text = "";
    }

    // InfoBoxCasern::Update S 0063b590 and its button polling S 0063abc0
    void RefreshCasern(MilitaryBoxContent m)
    {
        for (int i = 0; i < CompanyNames.Length; i++)
        {
            if (members.GetValueOrDefault(CompanyNames[i]) is not UiGoodButton b) continue;
            if (wired.Add(b)) b.Pressed += () => OnCompanyPressed(b);
            var entry = i < m.Company.Count ? m.Company[i] : null;
            b.Visible = entry is not null;
            if (entry is not { } slot) continue;
            var (icon, tip) = Look(slot);
            b.Set(slot, true, icon, tip);
            b.SetArrow(i < m.CompanyArrows.Count && m.CompanyArrows[i]);
        }
        SetCost("costStd", m.CostStd);
        SetCost("costBow", m.CostBow);
        for (int i = 0; i < m.CostBoth.Count; i++)
        {
            SetCost($"costBoth{i}", m.CostBoth[i]);
            if (members.GetValueOrDefault($"costBoth{i}") is { } both) both.Visible = true;
        }
        if (m.CostBoth.Count != 2 && members.GetValueOrDefault("costBoth1") is { } second) second.Visible = false;
        SetCost("upgrade", m.Upgrade);
    }

    // a company button's click (S 0063abc0): 0x2001E for its soldier good
    void OnCompanyPressed(UiGoodButton b)
    {
        if (b.Entry?.Good is { } good) Selection?.ToggleGoodFlag(good);
    }

    // a cost button: the good's icon, "%u/%u" and the good's name (IconConfig::ApplyGoodIconToChild468, Tip::SetDescription)
    void SetCost(string name, CostButton? cost)
    {
        if (cost is not { } c || members.GetValueOrDefault(name) is not UiGoodButton b) return;
        var (icon, tip) = Look(new GoodSlot(c.Good));
        if (b.Icon is not null) b.Icon.Texture = icon ?? b.DefaultIcon;
        if (b.Label is not null) b.Label.Text = c.Text;
        b.TooltipText = tip ?? "";
    }
}

// the military and barracks actions (13, 14, 15..20)
public sealed partial class MenuSelection
{
    /// <summary>
    /// <c>ActionButton::RefreshAvailability</c> S 00623da0 for 13 / 14: <c>CanToggleSoldierKind</c> with the code of
    /// <c>GetToggleSoldierKindBlockReason</c> S 0055fe50. The barracks toggles (15..20) are never disabled: they swap
    /// (<see cref="ShownMilitaryAction"/>).
    /// </summary>
    (bool Available, int Code)? MilitaryAvailability(int action)
    {
        switch (action)
        {
            case GameActions.MilitarySetToSwordsMen:
            case GameActions.MilitarySetToBowMen:
                if (commands is null || !commands.TryGetByOriginal(0x20012, out _)) return (false, -1);
                int code = world().View<IMilitaryQueries>()?.ToggleSoldierKindBlockReason(Target.Id) ?? -1;
                return (code == 0, code);
            case >= GameActions.CasernEnableTrainingSword and <= GameActions.CasernDisableUpgrading:
                return commands is not null && commands.TryGetByOriginal(action >= GameActions.CasernEnableUpgrading ? 0x20019u : 0x20018u, out _)
                    ? (true, 0) : (false, -1);
            default:
                return AttackAvailability(action);
        }
    }

    /// <summary>
    /// The barracks' swaps of <c>RefreshAvailability</c> S 00623da0: 15 / 16 by the sword slot's switch
    /// (<c>SoldierTrainingSlot+4</c> of <c>+0x124 → +4</c>: off 15, on 16), 17 / 18 by the bow slot's, 19 / 20 by the
    /// promotion's (<c>+0x124 → +0x14</c>). 13 / 14 do not swap: <c>SetSelectionKind</c> chose one by the kind at selection.
    /// </summary>
    int ShownMilitaryAction(int action)
    {
        if (action is < GameActions.CasernEnableTrainingSword or > GameActions.CasernDisableUpgrading) return action;
        if (Target.Kind != GameSelection.Building || !world().TryGet<ISoldierTrainingView>(Target.Id, out var t)) return action;
        return action switch
        {
            GameActions.CasernEnableTrainingSword or GameActions.CasernDisableTrainingSword =>
                t.TrainingEnabled(0) ? GameActions.CasernDisableTrainingSword : GameActions.CasernEnableTrainingSword,
            GameActions.CasernEnableTrainingBow or GameActions.CasernDisableTrainingBow =>
                t.TrainingEnabled(1) ? GameActions.CasernDisableTrainingBow : GameActions.CasernEnableTrainingBow,
            _ => t.UpgradeEnabled ? GameActions.CasernDisableUpgrading : GameActions.CasernEnableUpgrading,
        };
    }

    /// <summary>
    /// <c>ExecuteAction</c> S 00623730: 13 / 14 send <c>0x20012</c> for the selected building, 15 / 16 <c>0x20018</c> with
    /// slot 0, 17 / 18 with slot 1, 19 / 20 <c>0x20019</c>; none tests anything first.
    /// </summary>
    bool ExecuteMilitary(int action)
    {
        switch (action)
        {
            case GameActions.MilitarySetToSwordsMen:
            case GameActions.MilitarySetToBowMen:
                SendOriginal(0x20012, Target.Id);
                return true;
            case GameActions.CasernEnableTrainingSword:
            case GameActions.CasernDisableTrainingSword:
                Send(new ToggleCasernTraining(Target.Id.Value, 0));
                return true;
            case GameActions.CasernEnableTrainingBow:
            case GameActions.CasernDisableTrainingBow:
                Send(new ToggleCasernTraining(Target.Id.Value, 1));
                return true;
            case GameActions.CasernEnableUpgrading:
            case GameActions.CasernDisableUpgrading:
                SendOriginal(0x20019, Target.Id);
                return true;
            default:
                return ExecuteAttack(action);
        }
    }
}
