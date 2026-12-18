using Sadk.Engine;
using Core.Game.Logic;
using Core.Game.Military;
using Core.Game.Rendering.Panels;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// A product picture of the production box (<c>product0</c>, <c>product1</c>, <c>AlphaFanPicture</c>): the good its tooltip
/// names, the icon's name in <c>iconconfig.xml &lt;Goods&gt;</c> and the fan's progress (1 full).
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct ProductSlot(RegistryEntry Good, string IconName, float Progress);

/// <summary>
/// The reads the base game's info boxes share (ingame-ui.md §3.6, "What each box shows"): the good lists, the worker button, the
/// progress and percent texts.
/// </summary>
public static class InfoBoxContent
{
    /// <summary>
    /// The flag box's good list (<c>GoodList::SetFromFlagGoods</c> S 0064a9b0): the flag's six stacks in order, each stack's
    /// packages in order, one entry per package that lies on the flag (<c>placedOnFlag</c>, package +0x70; a package a
    /// carrier has already taken in hand stays in its stack until it is detached, and is left out): the good, amount 1, the
    /// package as the unit the button focuses. The flag box shows no counts (<c>InfoBoxFlag::ctor</c> S 00638850 clears
    /// <c>aggregate</c>), so three planks are three plank icons. The list is not sorted: <c>SetEntries</c> S 00649100 sorts only
    /// with <c>GoodList+0x1ac</c> set, which the constructor clears (00649543) and the flag box's <c>listGoods</c> (template
    /// <c>goodList</c>) does not set, so the order is stacks 0..5, then push order [known] S 0064a9b0.
    /// </summary>
    [ReadsWorld]
    public static List<GoodSlot> FlagGoods(IWorldView world, EntityId flag)
    {
        var list = new List<GoodSlot>();
        FlagGoods(world, flag, new List<FlagStackView>(), list);
        return list;
    }

    /// <summary>
    /// <see cref="FlagGoods(IWorldView, EntityId)"/> into <paramref name="list"/> (cleared first), with <paramref name="stacks"/>
    /// as the stacks' buffer.
    /// </summary>
    [ReadsWorld]
    public static void FlagGoods(IWorldView world, EntityId flag, List<FlagStackView> stacks, List<GoodSlot> list)
    {
        list.Clear();
        stacks.Clear();
        if (world.View<IStreetNetView>() is not { } net || !net.StacksOf(flag, stacks)) return;
        foreach (var s in stacks)
            for (int i = 0; i < s.Packages.Count; i++)
                if (world.TryGet<IPackageView>(s.Packages[i], out var p) && p.PlacedOnFlag) list.Add(new GoodSlot(p.Good, Amount: 1, Unit: s.Packages[i]));
    }

    /// <summary>
    /// The product fans' progress (S 00635c50): 1, or while the type makes goods and is no catapult
    /// (<c>Production::ProducesGoods</c> S 00565550) and its first worker is in a work cycle (<c>Production::IsWorkerInWorkCycle</c>
    /// S 00565740: <c>Worker::IsInWorkCycle</c> S 0065c7d0) that worker's <see cref="ISettlerView.WorkProgress"/>
    /// (<c>Production::GetWorkProgress</c> S 00565770).
    /// </summary>
    [ReadsWorld]
    public static float ProductProgress(IWorldView world, IBuildingView b, BuildingDef def)
    {
        if (def.Production.Product.Good?.Entry is null || def.Military.Catapult) return 1f;
        if (b.WorkerCount <= 0 || b.Workers.Count == 0 || !world.TryGet<ISettlerView>(b.Workers[0], out var worker) || !worker.IsInWorkCycle) return 1f;
        return worker.WorkProgress;
    }

    /// <summary>
    /// The icon a planter's product shows (<c>IconConfig</c>'s forester tree icon, <c>iconconfig.xml &lt;Goods&gt;&lt;ForesterTree&gt;</c>).
    /// </summary>
    public const string ForesterTreeIcon = "ForesterTree";

    /// <summary>
    /// The product's inputs as the production box builds them (S 00635c50): a copy of the product's cost list (the type's
    /// recipe, <see cref="ProductionSection.Inputs"/>)
    /// (<c>GoodAmountList_Assign</c> S 0052a530), then for each index in turn an entry whose good is of type 3 (<c>EitherGroup</c>)
    /// is taken out (<c>GoodAmountList_RemoveAmount</c> S 005525b0: its amount subtracted from the first entry of that good, an
    /// entry at 0 replaced by the last one) and the group's own cost list added as often as its amount
    /// (<c>GoodAmountList_AddList</c> S 00552bb0 → <c>AddAmount</c> S 00552aa0: an entry of the same good grows, else one is
    /// appended). The index goes on after a removal, so the entry moved into its place is not looked at. Bavarian gold:
    /// <c>Food Bav Gold</c> × 2 of {pretzel 1, ham 1} gives {pretzel 2, ham 2}, two entries.
    /// </summary>
    public static List<(RegistryEntry? Good, int Amount)> ProductInputs(IReadOnlyList<GoodAmount> costs)
    {
        var list = costs.Select(c => (Good: c.Good?.Entry, c.Amount)).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            var (good, amount) = list[i];
            if (good?.Definition is not GoodDef { Type: GoodType.EitherGroup } group) continue;
            RemoveAmount(list, good, amount);
            for (int k = 0; k < amount; k++)
                foreach (var inner in group.Costs) AddAmount(list, inner.Good?.Entry, inner.Amount);
        }
        return list;
    }

    // GoodAmountList_RemoveAmount S 005525b0: the first entry of the good loses the count; at exactly 0 the last entry takes its place
    static void RemoveAmount(List<(RegistryEntry? Good, int Amount)> list, RegistryEntry good, int count)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Good != good) continue;
            int left = list[i].Amount - count;
            list[i] = (good, left);
            if (left == 0)
            {
                list[i] = list[^1];
                list.RemoveAt(list.Count - 1);
            }
            return;
        }
    }

    // GoodAmountList_AddAmount S 00552aa0: an entry of the same good (not −1) grows, else the pair is appended
    static void AddAmount(List<(RegistryEntry? Good, int Amount)> list, RegistryEntry? good, int count)
    {
        for (int i = 0; i < list.Count; i++)
            if (good is not null && list[i].Good == good)
            {
                list[i] = (good, list[i].Amount + count);
                return;
            }
        list.Add((good, count));
    }

    /// <summary>
    /// <c>GoodAmountList_LacksGood</c> S 00649050, the filter of <c>SetFromCountMapAndPendingGoods</c>: true when the list holds no
    /// positive amount of the good (<c>GoodAmountList_HasPositiveAmount</c> S 005523e0); when the list's first entry is a group
    /// (type 2 or 3), the group's own cost list is searched instead; an empty list lacks every good.
    /// </summary>
    public static bool LacksGood(RegistryEntry good, IReadOnlyList<(RegistryEntry? Good, int Amount)> list)
    {
        if (list.Count == 0) return true;
        if (list[0].Good?.Definition is GoodDef { Type: GoodType.WareGroup or GoodType.EitherGroup } group)
        {
            for (int i = 0; i < group.Costs.Count; i++)
                if (group.Costs[i].Good?.Entry == good && group.Costs[i].Amount > 0) return false;
            return true;
        }
        for (int i = 0; i < list.Count; i++)
            if (list[i].Good == good && list[i].Amount > 0) return false;
        return true;
    }

    /// <summary>
    /// <c>nMenu_GoodList_CompareEntries</c> S 00648d10, the order <c>GoodList::SetEntries</c> S 00649100 sorts by: the good's id
    /// (signed, <see cref="GoodOrder"/>), then the amount (a "not available" entry, amount 0, before the units), then the arrow
    /// (a unit in stock before one on its way).
    /// </summary>
    public static int CompareEntries(GoodSlot a, GoodSlot b)
    {
        int c = GoodOrder.Instance.Compare(a.Good, b.Good);
        if (c != 0) return c;
        if (a.Amount != b.Amount) return a.Amount < b.Amount ? -1 : 1;
        return a.Arrow == b.Arrow ? 0 : a.Arrow ? 1 : -1;
    }

    /// <summary>
    /// The entries as <c>GoodList::SetEntries</c> S 00649100 sorts them: the CRT's <c>_qsort</c> S 006f7130 (element size 0x38)
    /// with <see cref="CompareEntries"/>, ported as <see cref="CrtQsort"/>, so entries that compare equal (they differ only in
    /// the unit their button focuses) end in the original's order, not in their input order [known].
    /// </summary>
    public static List<GoodSlot> SortEntries(IEnumerable<GoodSlot> entries)
    {
        var list = entries.ToList();
        CrtQsort.Sort(list, Compare);
        return list;
    }

    /// <summary>
    /// <see cref="CompareEntries"/> as a comparison (the boxes sort their buffers in place with it).
    /// </summary>
    public static readonly Comparison<GoodSlot> Compare = CompareEntries;

    // the building's open requests (the depot's NeedGoods +0x44), in filing order, kept to the filter's goods
    [ReadsWorld]
    internal static void AddRequests(IBuildingView b, List<GoodSlot> list, HashSet<RegistryEntry>? filter)
    {
        var requests = b.Requests;
        for (int i = 0; i < requests.Count; i++)
        {
            var r = requests[i];
            if (filter is not null && !filter.Contains(r.Good)) continue;
            list.Add(r.OnTheWay ? new GoodSlot(r.Good, Amount: 1, Arrow: true, Unit: r.Package) : new GoodSlot(r.Good, NotAvailable: true));
        }
    }

    /// <summary>
    /// <c>GoodButton::SetFromBuildingWorker</c> S 006308b0: the type's worker (<c>BuildingProperty+0x90</c>), maximum 1; with a
    /// worker amount 1, the first worker as the unit, "moving" from its slot 9 (<see cref="ISettlerView.HasNotArrived"/>) and "working"
    /// from its slot 10 (<see cref="ISettlerView.IsInWorkCycle"/>); without one amount 0 and marked "not available". The button shows
    /// no count (<c>SetEntry(…, false)</c>).
    /// </summary>
    [ReadsWorld]
    internal static GoodSlot? WorkerOf(IWorldView world, IBuildingView b)
    {
        if ((b.Type?.Definition as BuildingDef)?.Production.Worker?.Entry is not { } worker) return null;
        if (b.WorkerCount < 1 || b.Workers.Count == 0) return new GoodSlot(worker, Amount: 0, Max: 1, NotAvailable: true);
        return SettlerSlot(world, worker, b.Workers[0]);
    }

    // a present settler on a worker button: amount 1 of 1, its unit, moving (slot 9) and working (slot 10) as the original's
    // virtual calls give them (the settler's view)
    [ReadsWorld]
    internal static GoodSlot SettlerSlot(IWorldView world, Sadk.Engine.Registry.RegistryEntry good, EntityId id)
    {
        world.TryGet<ISettlerView>(id, out var s);
        return new GoodSlot(good, Amount: 1, Max: 1, Moving: s?.HasNotArrived ?? false, Working: s?.IsInWorkCycle ?? false, Unit: id);
    }

    [ReadsWorld]
    internal static TribeDef? TribeOf(IWorldView world, IBuildingView b) => world.View<IPlayersView>()?.PlayerOf(b.Owner).Tribe?.Definition as TribeDef;

    /// <summary>
    /// The construction box's progress (<c>InfoBoxConstruction::Update</c> S 006397e0) of the effective construction
    /// (<c>Building::GetConstruction</c> S 0055bf90: the upgrade's while one runs): of a ship-building site whose construction
    /// references a ship (<c>shipRef</c>, <c>Construction +0x50</c>) the ship's two remaining values (<c>(1 − ship+0x4c) +
    /// (1 − ship+0x48)</c>), else the construction's own (<c>(1 − remainingB) + (1 − remainingA)</c>), halved. The ship is a
    /// site's view (<see cref="IBuildingView.SiteShip"/>).
    /// <para>[TODO] S 006397e0: the box's second branch, a selected ship under construction (game selection kind 5: the progress
    /// of the ship at <c>selection+0x88</c>, the tribe's builder, and the material list of the site the ship's builder works for,
    /// hidden without one) is not built. A click never reaches it: a ship on its slipway selects its site
    /// (<c>MenuSelection_MakeUniqueFromState</c> S 00615a10, <see cref="SelectionRules.Resolve"/>) and a ship's selection kind is 1
    /// or −1 (S 006156a0), never this box's 4.</para>
    /// </summary>
    [ReadsWorld]
    public static float ConstructionProgress(IWorldView world, IBuildingView b)
    {
        if (b.Upgrading) return ProgressOf(b.UpgradeRemainingB, b.UpgradeRemainingA);
        if (b.SiteShip is { } ship)
            return ProgressOf(ship.RemainingFrame, ship.RemainingMain);
        return ProgressOf(b.RemainingB, b.RemainingA);
    }

    /// <summary>
    /// <c>((1 − a) + (1 − b)) × 0.5</c> of two remaining fractions (S 006397e0).
    /// </summary>
    public static float ProgressOf(float remainingA, float remainingB) => ((1f - remainingA) + (1f - remainingB)) * 0.5f;

    /// <summary>
    /// The construction's progress as the box writes it [known]: S 006397e0 multiplies the float progress by the double 100.0
    /// (007d8ff0) and formats it with <c>vsprintf_s(buf, 0x20, "%.0f%%")</c> (<c>Str_Format32</c> S 0062fda0); the VS2005 CRT's
    /// <c>__fptostr</c> S 00710d2c rounds up when the next digit is 5 or more, half away from zero on these non-negative values.
    /// The x87 runs at 24-bit precision in a match (<c>Fpu_SetDefaultControlWord</c> S 0057b9b0 sets <c>_PC_24</c> every in-game
    /// frame, <c>FrameTick_InGame</c> S 004018e0; the device is created with <c>D3DCREATE_FPU_PRESERVE</c>, S 004d5bf0), so the
    /// product is the float product widened to double.
    /// </summary>
    public static string Percent(float progress) =>
        Math.Round((double)(progress * 100f), MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// The production box's percent text (S 00635c50): the productivity × 100 truncated (<c>__ftol2</c>), then <c>%</c>.
    /// </summary>
    public static string ProductivityPercent(float productivity) => $"{(long)(productivity * 100f)}%";
}
