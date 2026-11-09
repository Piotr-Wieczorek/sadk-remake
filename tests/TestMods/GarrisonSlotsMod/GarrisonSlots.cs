using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace GarrisonSlotsMod;

/// <summary>
/// The slots of a military building (idea 7): one per unit of its soldier limit, each at the default level (−1: one soldier,
/// promoted as the original promotes) or set by hand to a level, which it keeps: four soldiers of level index 0, two of 1,
/// one of a higher level. Where the tribe's kind has one level only (the Egyptians' swordsmen), a default slot holds four too. A slot is set by the <c>ComponentAction</c> command, action <c>slot × 8 + level + 1</c> (level −1:
/// back to the default), the owner's only, a level the tribe has for the building's kind.
/// </summary>
[ComponentType(Name)]
public sealed class SlotsType : IComponentType
{
    public const string Name = "garrisonslots.slots";

    /// <summary>
    /// The most slots a building has (the Bavarian fortress has 9).
    /// </summary>
    public const int MaxSlots = 16;

    /// <summary>
    /// The command's action for a slot and a level (−1 the default).
    /// </summary>
    public static int Action(int slot, int level) => slot * 8 + level + 1;

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new SlotsState();

    public CommandResult Validate(ComponentState state, int action, in ComponentContext component, CommandContext command)
    {
        if (command.World.System<VillageSystem>().ById(component.Entity) is not { } b) return CommandResult.Refused("component-action");
        if (b.Owner != command.Sender) return CommandResult.Refused("not-owner");
        int slot = action / 8, level = action % 8 - 1;
        if (action < 0 || slot >= Math.Min(MaxSlots, b.Definition.Military.SoldierLimit)) return CommandResult.Refused("component-action");
        var military = command.World.System<MilitarySystem>();
        if (level >= 0 && (military.Garrisons.TribeOf(b.Owner) is not { } tribe
                || level > SoldierTable.GetMaxSoldierLevel(military.Config, tribe, b.SoldierKind)))
            return CommandResult.Refused("component-action");
        return CommandResult.Ok;
    }

    public void Execute(ComponentState state, int action, in ComponentContext component, CommandContext command) =>
        ((SlotsState)state).Levels[action / 8] = action % 8 - 1;
}

/// <summary>
/// One slot of a building as its box shows it: its level (−1 the default), the soldiers it holds (<see cref="Places"/>: four of
/// level index 0, two of 1, one otherwise), the soldiers in it and the open orders that will fill it, in garrison order.
/// </summary>
public sealed record SlotView(int Level, int Places, IReadOnlyList<EntityId> Soldiers, IReadOnlyList<RegistryEntry> Orders);

/// <summary>
/// The slots of a building for the presentation (<see cref="IComponentStateView{TView}"/>): the slots it has now (the
/// HP-scaled capacity), and the levels a slot can be set to with their soldier goods (the tribe's levels of the building's
/// kind, ascending).
/// </summary>
public sealed record SlotsView(IReadOnlyList<SlotView> Slots, IReadOnlyList<(int Level, RegistryEntry Good)> Levels);

/// <summary>
/// The slots' levels of one building; −1 is the default.
/// </summary>
public sealed class SlotsState : ComponentState, IComponentStateView<SlotsView>
{
    public int[] Levels { get; } = Enumerable.Repeat(-1, SlotsType.MaxSlots).ToArray();

    public override void Save(SaveWriter w)
    {
        foreach (int l in Levels) w.Int32(l);
    }

    public override void Load(SaveReader r, SaveLoad load)
    {
        for (int i = 0; i < Levels.Length; i++) Levels[i] = Math.Clamp(r.Int32(), -1, 7);
    }

    public override void WriteChecksum(ChecksumWriter w)
    {
        foreach (int l in Levels) w.Int32(l);
    }

    public SlotsView View(in ComponentContext component)
    {
        var military = component.World.System<MilitarySystem>();
        return component.World.System<VillageSystem>().ById(component.Entity) is { } b && military.Garrisons.PolicyOf(b.Definition) is SlotPolicy policy
            ? policy.Slots(new GarrisonContext(military, b))
            : new SlotsView(Array.Empty<SlotView>(), Array.Empty<(int, RegistryEntry)>());
    }
}

/// <summary>
/// The garrison policy of the slots. The original's HP scaling cuts slots (the last ones first); the zone fractions apply
/// to slots; a slot set by hand orders and keeps soldiers of its level (no promotion there), a default slot holds one soldier
/// as the original's garrison does (ordered at level 0, promoted toward the tribe's maximum: the strongest available). A
/// soldier's order is the original's (the supply sends the strongest of the kind); a soldier present that finds no slot while
/// a hand-set slot lacks its level is exchanged for exactly that level (the original's exchange, through order slot 2: the
/// newcomer enters, the old soldier walks back to a castle or barracks). A capture sets every slot to the level of the
/// first soldier to enter, as the kind follows that soldier. The computer players' threat counts the slots filled.
/// </summary>
[GarrisonPolicy(SlotsType.Name)]
public sealed class SlotPolicy : GarrisonPolicy
{
    /// <summary>
    /// The soldiers a slot of the level holds.
    /// </summary>
    public static int PerSlot(int level) => level switch { < 0 => 1, 0 => 4, 1 => 2, _ => 1 };

    // the levels as set: −1 a default slot
    static int[] SetLevels(in GarrisonContext g) => g.Building.Component<SlotsState>(SlotsType.Name)?.Levels ?? Enumerable.Repeat(-1, SlotsType.MaxSlots).ToArray();

    /// <summary>
    /// Whether the building's kind has one level only for its owner's tribe (the Egyptians' swordsmen): then the default
    /// slot's "strongest available" is level index 0, and the slot holds four of them as a slot set to that level does (the
    /// maintainer's decision, 2026-11-09).
    /// </summary>
    static bool SingleLevel(in GarrisonContext g) =>
        g.Garrisons.TribeOf(g.Building.Owner) is { } tribe && SoldierTable.GetMaxSoldierLevel(g.Military.Config, tribe, g.Building.SoldierKind) == 0;

    // the levels the policy works with: a default slot of a kind with a single level counts as set to that level
    static int[] LevelsOf(in GarrisonContext g)
    {
        var levels = SetLevels(g);
        if (!SingleLevel(g) || Array.IndexOf(levels, -1) < 0) return levels;
        var effective = (int[])levels.Clone();
        for (int i = 0; i < effective.Length; i++)
            if (effective[i] < 0) effective[i] = 0;
        return effective;
    }

    // the slots the building has now: the original's HP-scaled capacity, counted in slots
    static int SlotCount(in GarrisonContext g) => Math.Min(SlotsType.MaxSlots, Garrisons.Capacity(g.Building));

    static int Sum(int[] levels, int slots)
    {
        int n = 0;
        for (int i = 0; i < slots; i++) n += PerSlot(levels[i]);
        return n;
    }

    public override int Capacity(in GarrisonContext g) => Sum(LevelsOf(g), SlotCount(g));

    // a slot set by hand is always wanted; the default slots by the owner's garrison fraction of the zone (the original's
    // rule for the whole building), in slot order, at least one soldier while the building has no territory
    public override int WantedSize(in GarrisonContext g)
    {
        var b = g.Building;
        var levels = SetLevels(g);
        int slots = SlotCount(g), defaults = 0, n = 0;
        for (int i = 0; i < slots; i++)
            if (levels[i] >= 0) n += PerSlot(levels[i]);
            else defaults++;
        // a default slot of a kind with a single level holds four: the fraction is of those places
        int perDefault = SingleLevel(g) ? PerSlot(0) : 1;
        n += (int)(defaults * perDefault * (double)g.Garrisons.Fraction(b.Owner, Garrisons.Zone(b.Military.EnemyDistanceA)) + 0.5);
        return !b.TerritoryActive && n < 1 ? 1 : n;
    }

    /// <summary>
    /// The fill of the wanted slots: per slot the soldiers (present or not, in garrison order) and the open orders that take
    /// it (all but <paramref name="except"/>), a hand-set slot those of its level, a default slot one of any level; and the
    /// soldiers left over.
    /// </summary>
    (int[] Fill, List<Soldier> Unplaced, List<Soldier>[] Placed) Assign(in GarrisonContext g, bool withOrders, List<RegistryEntry>[]? orders = null,
        Core.Game.Village.Orders.SettlerOrder? except = null)
    {
        var levels = LevelsOf(g);
        int slots = SlotCount(g);
        var fill = new int[slots];
        var placed = new List<Soldier>[slots];
        for (int i = 0; i < slots; i++) placed[i] = new();
        var unplaced = new List<Soldier>();
        var tribe = g.Garrisons.TribeOf(g.Building.Owner);
        int Place(int level)
        {
            for (int i = 0; i < slots; i++)
                if (levels[i] >= 0 && levels[i] == level && fill[i] < PerSlot(levels[i])) return i;
            for (int i = 0; i < slots; i++)
                if (levels[i] < 0 && fill[i] == 0) return i;
            return -1;
        }
        foreach (var s in g.Garrisons.GarrisonOf(g.Building))
        {
            int i = Place(g.Garrisons.LevelOf(s));
            if (i < 0) unplaced.Add(s);
            else
            {
                fill[i]++;
                placed[i].Add(s);
            }
        }
        if (withOrders && tribe is not null)
            foreach (var o in g.Building.Orders)
                if (!ReferenceEquals(o, except) && Place(SoldierTable.FindSoldierLevel(g.Military.Config, tribe, o.Good)) is var i and >= 0)
                {
                    fill[i]++;
                    orders?[i].Add(o.Good);
                }
        return (fill, unplaced, placed);
    }

    /// <summary>
    /// The building's slots as its box shows them (<see cref="SlotsView"/>), by the fill the policy decides with.
    /// </summary>
    public SlotsView Slots(in GarrisonContext g)
    {
        var levels = LevelsOf(g);
        var set = SetLevels(g);
        var orders = new List<RegistryEntry>[SlotCount(g)];
        for (int i = 0; i < orders.Length; i++) orders[i] = new();
        var (_, _, placed) = Assign(g, true, orders);
        var slots = new SlotView[placed.Length];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = new SlotView(set[i], PerSlot(levels[i]), placed[i].Select(s => s.Id).ToArray(), orders[i].ToArray());
        var choices = new List<(int, RegistryEntry)>();
        if (g.Garrisons.TribeOf(g.Building.Owner) is { } tribe)
            foreach (int level in SoldierTable.LevelRange(g.Military.Config, tribe, g.Building.SoldierKind, true))
                if (Good(g, level) is { } good) choices.Add((level, good));
        return new SlotsView(slots, choices);
    }

    // the level good of the building's kind
    static RegistryEntry? Good(in GarrisonContext g, int level) =>
        g.Garrisons.TribeOf(g.Building.Owner) is { } tribe ? SoldierTable.GetSoldier(g.Military.Config, tribe, g.Building.SoldierKind, level)?.Entry : null;

    public override RegistryEntry? NextOrder(in GarrisonContext g)
    {
        var levels = LevelsOf(g);
        var (fill, _, _) = Assign(g, true);
        for (int i = 0; i < fill.Length; i++)
            if (fill[i] < PerSlot(levels[i])) return levels[i] < 0 ? base.NextOrder(g) : Good(g, levels[i]);
        return base.NextOrder(g);
    }

    // the first hand-set slot that lacks soldiers of its level (orders counted), or −1
    int LackingSlot(in GarrisonContext g)
    {
        var levels = LevelsOf(g);
        var (fill, _, _) = Assign(g, true);
        for (int i = 0; i < fill.Length; i++)
            if (levels[i] >= 0 && fill[i] < PerSlot(levels[i])) return i;
        return -1;
    }

    public override bool Fits(in GarrisonContext g, Soldier s)
    {
        if (!base.Fits(g, s)) return false;
        // on its way in a soldier fits: the supply sends the strongest of the kind, what arrives is exchanged once present
        if (!g.Garrisons.IsPresentInBuilding(s, true)) return true;
        var (_, unplaced, _) = Assign(g, false);
        return !unplaced.Contains(s) || LackingSlot(g) < 0;
    }

    public override GarrisonOrder? Replacement(in GarrisonContext g, Soldier s)
    {
        if (!base.Fits(g, s)) return base.Replacement(g, s);
        // the lacking slot's level exactly (order slot 2), since the supply would send the strongest again
        int slot = LackingSlot(g);
        return slot >= 0 && Good(g, LevelsOf(g)[slot]) is { } good ? new GarrisonOrder(good, Exact: true) : null;
    }

    /// <summary>
    /// The supply sends a level exactly where a slot set by hand waits for it: an exchange of this building (order slot 2)
    /// takes its good only; a kind exchange (order slot 1) the level of the hand-set slot its old soldier holds; a building
    /// order a level that a hand-set slot lacks, unless a default slot is free (any level).
    /// The building's other open orders count as their slots' (each by its good's level), so a soldier stronger than the
    /// order asks is not taken for a slot another order already serves.
    /// </summary>
    public override bool Accepts(in GarrisonContext g, Core.Game.Village.Orders.SettlerOrder order, RegistryEntry good)
    {
        if (order.SoldierSlot == 2) return ReferenceEquals(good, order.Good);
        var levels = LevelsOf(g);
        var tribe = g.Garrisons.TribeOf(g.Building.Owner);
        var config = g.Military.Config;
        int Level(RegistryEntry e) => tribe is not null ? SoldierTable.FindSoldierLevel(config, tribe, e) : -1;
        if (order.SoldierSlot == 1)
        {
            // a kind exchange replaces one soldier (ExchangeWrongKindSoldiers S 00560190): in a hand-set slot only that slot's
            // level of the new kind comes, in a default slot the strongest, as the original sends
            var (_, _, placed) = Assign(g, false);
            for (int i = 0; i < placed.Length; i++)
                if (placed[i].Any(x => x.Id == order.SlotSoldier)) return levels[i] < 0 || Level(good) == levels[i];
            return true;
        }
        if (order.SoldierSlot >= 0) return true;
        var (fill, _, _) = Assign(g, true, except: order);
        int level = Level(good);
        for (int i = 0; i < fill.Length; i++)
            if (levels[i] < 0 ? fill[i] == 0 : levels[i] == level && fill[i] < PerSlot(levels[i])) return true;
        return false;
    }

    public override (Soldier Soldier, RegistryEntry Good)? Promotion(in GarrisonContext g)
    {
        // the original's promotion over the soldiers of the default slots only: a hand-set slot keeps its level
        var levels = LevelsOf(g);
        var (_, _, placed) = Assign(g, false);
        var config = g.Military.Config;
        var garrisons = g.Garrisons;
        if (garrisons.TribeOf(g.Building.Owner) is not { } tribe) return null;
        var candidates = new List<Soldier>();
        for (int i = 0; i < placed.Length; i++)
            if (levels[i] < 0) candidates.AddRange(placed[i].Where(garrisons.IsIdleInBuilding));
        if (candidates.Count == 0) return null;
        int min = candidates.Min(garrisons.LevelOf);
        if (min >= SoldierTable.GetMaxSoldierLevel(config, tribe, g.Building.SoldierKind)) return null;
        var s = candidates.First(c => garrisons.LevelOf(c) == min);
        return SoldierTable.GetSoldier(config, tribe, s.SoldierKind, min + 1)?.Entry is { } good ? (s, good) : null;
    }

    public override void Captured(in GarrisonContext g, Soldier capturer)
    {
        base.Captured(g, capturer);
        if (g.Building.Component<SlotsState>(SlotsType.Name) is { } state)
            Array.Fill(state.Levels, g.Garrisons.LevelOf(capturer));
    }

    public override int Threat(in GarrisonContext g, int typeThreat)
    {
        var (_, _, placed) = Assign(g, false);
        return placed.Count(p => p.Count > 0) * (typeThreat / g.Building.Definition.Military.SoldierLimit);
    }
}
