using Sadk.Engine;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the rich tips show (read in the binary; ingame-ui.md §3.2.2): the lists of buildings and goods their <c>ShowFor</c>
/// functions compute from the properties, and their number texts.
/// </summary>
public static class RichTipRules
{
    /// <summary>
    /// The label of the good tip's producers (the string at S 008809c0, set by S 007c88a0).
    /// </summary>
    public const string ProducedBy = "!Produced by:";

    /// <summary>
    /// The good tip's producers when there are none (<c>TooltipGood::ShowFor</c> S 00647d20).
    /// </summary>
    public const string NoProducer = "-";

    /// <summary>
    /// The text key of the soldier tip's rank (<c>TooltipSoldier::ShowFor</c> S 00648070).
    /// </summary>
    public const string Rank = "!RANK";

    /// <summary>
    /// The separator of the building lists (<c>", "</c>, S 00647d20 and S 00648700).
    /// </summary>
    public const string ListSeparator = ", ";

    /// <summary>
    /// The text key of a building's long description: <c>"!" + name + "_tipp_lang"</c> (<c>TooltipInfoboxBuilding::ShowFor</c>
    /// S 00648700).
    /// </summary>
    public static string DescriptionKey(BuildingDef b) => "!" + b.Name + "_tipp_lang";

    /// <summary>
    /// <c>BuildingProperty::ProducesGood</c> S 00552fa0: product slot 0 or 1 holds the good.
    /// </summary>
    public static bool ProducesGood(BuildingDef b, GoodDef good) => Is(b.Production.Product.Good, good) || Is(b.Production.SecondProduct.Good, good);

    static bool Is(Ref<GoodDef>? r, GoodDef good) => r?.Entry?.Definition == good;

    /// <summary>
    /// <c>GoodProperty::CostsContainGood</c> S 00554a60: the good is in the costs of <paramref name="of"/>; with
    /// <paramref name="expandGroup"/> the first entry that is an either-group good (type 3) moves the search into that good's own
    /// list, once, and the entries after it are not looked at.
    /// </summary>
    public static bool CostsContainGood(GoodDef of, GoodDef good, bool expandGroup)
    {
        var list = of;
        while (true)
        {
            GoodDef? group = null;
            foreach (var c in list.Costs)
            {
                var entry = c.Good?.Entry?.Definition as GoodDef;
                if (entry == good) return true;
                if (expandGroup && entry is { Type: GoodType.EitherGroup })
                {
                    group = entry;
                    break;
                }
            }
            if (group is null) return false;
            list = group;
            expandGroup = false;
        }
    }

    /// <summary>
    /// <c>BuildingProperty::ConsumesGood</c> S 00553080: a product (slot 0 or 1) of the building has the good in its costs, an
    /// either-group good among them expanded (<see cref="CostsContainGood"/>).
    /// </summary>
    public static bool ConsumesGood(BuildingDef b, GoodDef good)
    {
        foreach (var slot in new[] { b.Production.Product, b.Production.SecondProduct })
            if (slot.Good?.Entry?.Definition is GoodDef product && CostsContainGood(product, good, true)) return true;
        return false;
    }

    /// <summary>
    /// <c>Economy_CollectProducerBuildings</c> S 00534d00: the tribe's buildings (in its list's order) that make the good; for
    /// an either-group good (type 3) the producers of each of its cost goods in turn, appended (a building can come twice).
    /// A building counts that has the good in a product slot, or, for a soldier good (type settler, settler type soldier),
    /// a barracks (casern) that is not both a depot and a territory building.
    /// </summary>
    public static List<BuildingDef> Producers(TribeDef tribe, GoodDef good)
    {
        var list = new List<BuildingDef>();
        if (good.Type == GoodType.EitherGroup)
        {
            foreach (var c in good.Costs)
                if (c.Good?.Entry?.Definition is GoodDef part) list.AddRange(Producers(tribe, part));
            return list;
        }
        foreach (var r in tribe.Buildings)
        {
            if (r.Entry?.Definition is not BuildingDef b) continue;
            if (ProducesGood(b, good)
                || (good.Type == GoodType.Settler && good.SettlerType == SettlerType.Soldier && b.Military.Casern && !(b.Depot && b.Military.TerritoryBuilding)))
                list.Add(b);
        }
        return list;
    }

    /// <summary>
    /// <c>Economy_CollectConsumerBuildings</c> S 00534f40: the tribe's buildings (in its list's order) that consume the good
    /// (<see cref="ConsumesGood"/>) and have a construction time above 0, or are depot, casern and territory building at once.
    /// </summary>
    public static List<BuildingDef> Consumers(TribeDef tribe, GoodDef good)
    {
        var list = new List<BuildingDef>();
        foreach (var r in tribe.Buildings)
            if (r.Entry?.Definition is BuildingDef b && ConsumesGood(b, good)
                && (b.Construction.ConstructionTime > 0 || (b.Depot && b.Military.Casern && b.Military.TerritoryBuilding)))
                list.Add(b);
        return list;
    }

    /// <summary>
    /// The goods a building makes, as the building tips list them (S 00647150, S 00648700): product slot 0, or, when it is
    /// empty, the good of the deposit it plants (<c>PropertyKeyD4_GetField3C</c> S 00553040), then product slot 1.
    /// </summary>
    public static List<GoodDef> Produced(BuildingDef b)
    {
        var list = new List<GoodDef>();
        if (b.Production.Product.Good?.Entry?.Definition is GoodDef first) list.Add(first);
        else if (b.Production.PlantingDeposit?.Entry?.Definition is DepositDef { Good.Entry.Definition: GoodDef planted }) list.Add(planted);
        if (b.Production.SecondProduct.Good?.Entry?.Definition is GoodDef second) list.Add(second);
        return list;
    }

    /// <summary>
    /// <c>BuildingProperty::GetAllCosts</c> S 00553460: the frame cost, then the cost, merged per good
    /// (<c>GoodAmountList_AddList</c> S 00552bb0).
    /// </summary>
    public static GoodAmountList AllCosts(BuildingDef b)
    {
        var all = new GoodAmountList();
        foreach (var c in b.Construction.FrameCost) all.AddAmount(c.Good, c.Amount);
        foreach (var c in b.Construction.Cost) all.AddAmount(c.Good, c.Amount);
        return all;
    }

    /// <summary>
    /// The building tip's needs (S 00647150): the costs of the first good it makes, when it makes one and does not ignore the
    /// good costs or is a barracks (casern); else none.
    /// </summary>
    public static IReadOnlyList<GoodAmount> Needs(BuildingDef b)
    {
        var produced = Produced(b);
        if (produced.Count > 0 && (!b.Production.IgnoreGoodCosts || b.Military.Casern))
            return b.Production.Recipe.Count > 0 ? b.Production.Recipe : produced[0].Costs;
        return Array.Empty<GoodAmount>();
    }

    /// <summary>
    /// The building tip's production: each good it makes once (S 00647150, <c>GoodAmount::Set(good, 1)</c>).
    /// </summary>
    public static List<GoodAmount> Production(BuildingDef b) => Produced(b).Select(g => new GoodAmount(Ref<GoodDef>.To(g), 1)).ToList();

    /// <summary>
    /// The info-box building tip's dependants (S 00648700): the consumers of every good the building makes, each once, in the
    /// order of their type ids (a <c>map&lt;int, byte&gt;</c>).
    /// </summary>
    public static List<BuildingDef> Dependants(TribeDef tribe, BuildingDef b)
    {
        var set = new SortedDictionary<int, BuildingDef>();
        foreach (var good in Produced(b))
            foreach (var c in Consumers(tribe, good))
                set.TryAdd(TypeOrder(c), c);
        return set.Values.ToList();
    }

    // a building type's id order: the original's id where it has one, mods' types after in definition order
    static int TypeOrder(BuildingDef b) => b.Entry is { } e ? (e.IdIndex >= 0 ? e.IdIndex : 1_000_000 + e.Index) : int.MaxValue;

    /// <summary>
    /// The good tip's producer line's value (S 00647d20): the producers' names, localised and joined by <c>", "</c>, or
    /// <see cref="NoProducer"/> when there are none.
    /// </summary>
    public static string ProducerList(IReadOnlyList<BuildingDef> producers, Func<string, string> text) =>
        producers.Count == 0 ? NoProducer : string.Join(ListSeparator, producers.Select(p => text(p.Name)));

    /// <summary>
    /// The soldier tip's health: <c>"current | max"</c> (S 00648070).
    /// </summary>
    public static string Health(int current, int max) => $"{current} | {max}";

    /// <summary>
    /// The soldier tip's armour or damage (S 00648070): <c>"base + bonus"</c> when the value with the sacrifice bonus is above the
    /// good's own, else the value alone.
    /// </summary>
    public static string WithBonus(int baseValue, int value) => baseValue < value ? $"{baseValue} + {value - baseValue}" : $"{value}";

    /// <summary>
    /// The soldier tip's rank: the localised <c>!RANK</c>, a space, the level + 1 (S 00648070; a soldier good of no level gives 0).
    /// </summary>
    public static string RankText(string rank, int level) => $"{rank} {level + 1}";
}

/// <summary>
/// The good tip (<c>nMenu::TooltipGood::ShowFor</c> S 00647d20; template <c>tipGood</c>, 260 × 134): the good's name in
/// <c>lbGoodName</c>, <c>!Produced by:</c> and the local player's tribe's buildings that make it in <c>lbBuildingName</c>
/// (<see cref="RichTipRules.ProducerList"/>), and its own costs in <c>good0..3</c>.
/// </summary>
public sealed partial class GoodTip : UiRichTip
{
    public GoodTip() { }

    /// <param name="ui">the builder with <c>templates.xml</c></param>
    /// <param name="good">the good (the tip's data)</param>
    /// <param name="tribe">the local player's tribe (the active screen's player, S 00647d20)</param>
    /// <param name="icon">a good's icon</param>
    public GoodTip(UiBuilder ui, GoodDef good, TribeDef? tribe, Func<GoodDef, Texture2D?> icon) : base(ui, RichTipKinds.Good)
    {
        if (Root is null) return;
        SetText("lbGoodName", Text(good.Name));
        var producers = tribe is null ? new List<BuildingDef>() : RichTipRules.Producers(tribe, good);
        // FormatLabelValue(label translated, value as it is) into the text block (TooltipGood::LoadFromXml S 00647be0 binds it)
        LabelValue("lbBuildingName", Text(RichTipRules.ProducedBy), RichTipRules.ProducerList(producers, Text));
        FillGoodSlots(good.Costs, 4, "good", icon);
    }
}

/// <summary>
/// The building tip (<c>nMenu::TooltipBuilding::ShowFor</c> S 00647150; template <c>tipBuilding</c>, 246 × 200): the name in
/// <c>lbName</c>, the building costs in <c>costs0..3</c> (<see cref="RichTipRules.AllCosts"/>), the goods it makes in
/// <c>production0..3</c>, and the costs of its first good in <c>needs0..4</c> (<see cref="RichTipRules.Needs"/>).
/// </summary>
public sealed partial class BuildingTip : UiRichTip
{
    public BuildingTip() { }

    /// <param name="ui">the builder with <c>templates.xml</c></param>
    /// <param name="building">the building type (the tip's data)</param>
    /// <param name="icon">a good's icon</param>
    public BuildingTip(UiBuilder ui, BuildingDef building, Func<GoodDef, Texture2D?> icon) : base(ui, RichTipKinds.Building)
    {
        if (Root is null) return;
        SetText("lbName", Text(building.Name));
        FillGoodSlots(RichTipRules.AllCosts(building), 4, "costs", icon);
        FillGoodSlots(RichTipRules.Production(building), 4, "production", icon);
        FillGoodSlots(RichTipRules.Needs(building), 5, "needs", icon);
    }
}

/// <summary>
/// The info boxes' building tip (<c>nMenu::TooltipInfoboxBuilding::ShowFor</c> S 00648700; template <c>tipInfoboxBuilding</c>,
/// 296 × 200): the name in <c>lbName</c>, the long description <c>!&lt;name&gt;_tipp_lang</c> in <c>lbDesc</c>, and the local
/// player's tribe's buildings that use what it makes in <c>lbDepends</c> (<see cref="RichTipRules.Dependants"/>).
/// </summary>
public sealed partial class InfoboxBuildingTip : UiRichTip
{
    public InfoboxBuildingTip() { }

    /// <param name="ui">the builder with <c>templates.xml</c></param>
    /// <param name="building">the building type (the tip's data)</param>
    /// <param name="tribe">the local player's tribe</param>
    public InfoboxBuildingTip(UiBuilder ui, BuildingDef building, TribeDef? tribe) : base(ui, RichTipKinds.InfoboxBuilding)
    {
        if (Root is null) return;
        SetText("lbName", Text(building.Name));
        SetText("lbDesc", Text(RichTipRules.DescriptionKey(building)));
        var dependants = tribe is null ? new List<BuildingDef>() : RichTipRules.Dependants(tribe, building);
        SetText("lbDepends", string.Join(RichTipRules.ListSeparator, dependants.Select(d => Text(d.Name))));
    }
}

/// <summary>
/// The soldier tip (<c>nMenu::TooltipSoldier::ShowFor</c> S 00648070; template <c>tipSoldier</c>, 246 × 60): only for a settler
/// that exists and is a soldier (<see cref="Make"/>: otherwise nothing of the tip is seen): its good's name in
/// <c>lbName</c>, its life points and its good's health in <c>lbHealth</c>, its armour and hit damage with the sacrifice bonus
/// (<see cref="RichTipRules.WithBonus"/>) in <c>lbArmor</c> and <c>lbDamage</c>, and <c>!RANK</c> with its level + 1 in
/// <c>lbRank</c>.
/// </summary>
public sealed partial class SoldierTip : UiRichTip
{
    public SoldierTip() { }

    // the tip stays empty and unseen until the world has answered for its soldier
    SoldierTip(UiBuilder ui) : base(ui, RichTipKinds.Soldier)
    {
        if (Root is not null) Root.Visible = false;
    }

    /// <summary>
    /// Whether the world has answered for the tip's settler, and whether it is a soldier (the tip shows).
    /// </summary>
    public bool Answered { get; private set; }

    void Fill(in SoldierTipFacts s)
    {
        Answered = true;
        if (Root is null || s.Good is not { } good || good.Soldier is null) return;
        SetText("lbName", Text(good.Name));
        SetText("lbHealth", RichTipRules.Health(s.LifePoints, good.Soldier.Health));
        SetText("lbArmor", RichTipRules.WithBonus(good.Soldier.Armor, s.Armor));
        SetText("lbDamage", RichTipRules.WithBonus(good.Soldier.HitDamage, s.HitDamage));
        // MilitaryConfig::FindSoldierLevel with the local player's tribe (the active screen's player)
        SetText("lbRank", RichTipRules.RankText(Text(RichTipRules.Rank), s.Level));
        Root.Visible = true;
    }

    /// <summary>
    /// The tip for the settler <paramref name="id"/>: its values are asked of the world once (<see cref="SoldierTipQuery"/>)
    /// and the tip shows with the answer, a frame later while the match runs; for a settler that is gone or no soldier it
    /// stays unseen (null when that is known at once, or without a valid id).
    /// </summary>
    /// <param name="ui">the builder with <c>templates.xml</c></param>
    /// <param name="questions">asks the world (the match's menu selection)</param>
    /// <param name="id">the settler</param>
    public static SoldierTip? Make(UiBuilder ui, MenuSelection questions, EntityId id)
    {
        if (!id.IsValid) return null;
        var tip = new SoldierTip(ui);
        bool soldier = false;
        questions.Ask(new SoldierTipQuery(id), facts =>
        {
            soldier = facts.Good is not null;
            if (IsInstanceValid(tip)) tip.Fill(facts);
        });
        if (tip.Answered && !soldier)
        {
            tip.Free();
            return null;
        }
        return tip;
    }
}

/// <summary>
/// What the soldier tip shows of its soldier (<see cref="SoldierTipQuery"/>): its good (null: the settler is gone or no
/// soldier), its life points, its armour and hit damage with the sacrifice bonus, and its level.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct SoldierTipFacts(GoodDef? Good, int LifePoints, int Armor, int HitDamage, int Level);

/// <summary>
/// The soldier tip's question, asked once when the tip opens (sim-boundary.md §4.4).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record SoldierTipQuery(EntityId Id) : IWorldQuery<SoldierTipFacts>
{
    /// <inheritdoc/>
    public SoldierTipFacts Answer(IWorldView live) =>
        Id.IsValid && live.TryGet<ISoldierView>(Id, out var s) && live.TryGet<ISettlerView>(Id, out var settler)
            && settler.SettlerType == SettlerType.Soldier && s.Type?.Definition is GoodDef { Soldier: not null } good
            ? new SoldierTipFacts(good, s.LifePoints, s.Armor, s.HitDamage, s.Level) : default;
}

/// <summary>
/// What the base game's rich tips read in a match: the builder with <c>templates.xml</c>, the match's menu selection (through
/// which a tip asks the world, <see cref="MenuSelection.Ask{TResult}(IWorldQuery{TResult}, Action{TResult})"/>), the local
/// player's tribe and a good's icon (<c>iconconfig.xml</c>). The tribe is read when a tip opens.
/// </summary>
public sealed record RichTipSource(UiBuilder Ui, MenuSelection Questions, Func<TribeDef?> Tribe, Func<GoodDef, Texture2D?> Icon);

/// <summary>
/// The base game's rich tips (<c>TooltipCache</c>, S 0062bfd0) in the tip host's registry (<see cref="UiTips"/>): registered
/// once, when core.game loads (<see cref="Register"/>); each provider reads the running match's <see cref="RichTipSource"/>,
/// which the match's build controller gives (<see cref="Use"/>) and which goes with it, so no closed match stays alive
/// through a tip. Without a running match the providers make nothing and the widgets show their text.
/// </summary>
public static class RichTips
{
    // the controller of the running match and its source: held only as long as the controller is
    static WeakReference<Node>? owner;
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node, RichTipSource> sources = new();

    /// <summary>
    /// Makes <paramref name="source"/> the one the tips read while <paramref name="match"/> (the match's build controller)
    /// is in the tree; a later match's call replaces it.
    /// </summary>
    public static void Use(Node match, RichTipSource source)
    {
        sources.AddOrUpdate(match, source);
        owner = new WeakReference<Node>(match);
    }

    /// <summary>
    /// The running match's source, null when there is none.
    /// </summary>
    public static RichTipSource? Current =>
        owner is not null && owner.TryGetTarget(out var node) && GodotObject.IsInstanceValid(node) && node.IsInsideTree()
            && sources.TryGetValue(node, out var source) ? source : null;

    /// <summary>
    /// Registers the providers of <see cref="RichTipKinds"/> (a mod may replace any of them afterwards, by kind); dispose the
    /// results to take them away.
    /// </summary>
    public static IDisposable[] Register() => new[]
    {
        UiTips.RegisterProvider(RichTipKinds.Good, (_, data) =>
            Current is { } m && Def<GoodDef>(data) is { } g ? new GoodTip(m.Ui, g, m.Tribe(), m.Icon) : null),
        UiTips.RegisterProvider(RichTipKinds.Building, (_, data) =>
            Current is { } m && Def<BuildingDef>(data) is { } b ? new BuildingTip(m.Ui, b, m.Icon) : null),
        UiTips.RegisterProvider(RichTipKinds.InfoboxBuilding, (_, data) =>
            Current is { } m && Def<BuildingDef>(data) is { } b ? new InfoboxBuildingTip(m.Ui, b, m.Tribe()) : null),
        UiTips.RegisterProvider(RichTipKinds.Soldier, (_, data) =>
            Current is { } m && data is EntityId id ? SoldierTip.Make(m.Ui, m.Questions, id) : null),
        UiTips.RegisterProvider(RichTipKinds.Sacrifice, (_, data) =>
            Current is { } m && Def<SacrificeDef>(data) is { } s ? new SacrificeTip(m.Ui, s, m.Icon) : null),
    };

    // a tip's data: the definition itself, its registry entry or a reference to it
    static T? Def<T>(object? data) where T : Def => data switch
    {
        T d => d,
        RegistryEntry e => e.Definition as T,
        Ref r => r.Entry?.Definition as T,
        _ => null,
    };
}
