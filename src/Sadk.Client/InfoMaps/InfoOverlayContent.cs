using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// What a building's overlay shows (<c>UpdateFromBuilding</c> S 006403c0): the values its state is worked out from
/// (<see cref="InfoMapRules.Building"/>) and its missing goods, a run of <see cref="OverlayContent.Goods"/>.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct BuildingOverlayContent(BuildingOverlayInput Input, int GoodsStart, int GoodsCount);

/// <summary>
/// What a soldier's overlay shows (<c>OverlaySoldier::UpdateHealthAndColor</c> S 0063dd30): the life points over the soldier
/// good's health (null without a health) and the owner's colour index.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct SoldierOverlayContent(float? Health, int Colour);

/// <summary>
/// What a fight's overlay shows (<c>OverlayFight::UpdateWorldPosition</c> S 0063e310, <c>UpdateDisplay</c> S 0063e190).
/// </summary>
/// <param name="Shown">the fight has a cell and a target (an overlay without them is hidden at once)</param>
/// <param name="Cell">the fight's cell</param>
/// <param name="TargetSize">the size of the target building's type, −1 when the target is no building in the world</param>
/// <param name="TargetName">the target building's type's name</param>
/// <param name="Clock">the clock's number (<see cref="InfoMapRules.FightClock"/>)</param>
[ModApi(Since = "0.3")]
public readonly record struct FightOverlayContent(bool Shown, MapPos Cell, int TargetSize, string? TargetName, int? Clock);

/// <summary>
/// The content of the info overlays that are asked for (<see cref="OverlayQuestion"/>), by entity: plain values, filled again
/// with every answer. An entity that was asked for and is not in its table is gone from the world.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class OverlayContent
{
    /// <summary>The buildings' content.</summary>
    public readonly Dictionary<EntityId, BuildingOverlayContent> Buildings = new();

    /// <summary>The soldiers' content.</summary>
    public readonly Dictionary<EntityId, SoldierOverlayContent> Soldiers = new();

    /// <summary>The fights' content.</summary>
    public readonly Dictionary<EntityId, FightOverlayContent> Fights = new();

    /// <summary>The buildings' missing goods, one run per building (<see cref="BuildingOverlayContent.GoodsStart"/>).</summary>
    public readonly List<RegistryEntry> Goods = new();

    /// <summary>The overlays this content was read for (<see cref="OverlayQuestion.Wanted"/> at that time).</summary>
    public OverlayWanted For = OverlayWanted.None;
}

/// <summary>
/// The overlays whose content is asked for: the buildings and soldiers whose overlays show, and every fight (a fight's
/// overlay stands where the world says its fight is). The arrays are never written after the object is made.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record OverlayWanted(EntityId[] Buildings, EntityId[] Soldiers, EntityId[] Fights)
{
    /// <summary>Nothing asked for.</summary>
    public static readonly OverlayWanted None = new(Array.Empty<EntityId>(), Array.Empty<EntityId>(), Array.Empty<EntityId>());
}

/// <summary>
/// The entities that have an info overlay in a world as it stands (<see cref="OverlaySeedQuery"/>).
/// </summary>
/// <param name="Buildings">the local player's buildings: id, type and anchor cell</param>
/// <param name="Fights">the fights</param>
/// <param name="Soldiers">the soldiers that are in a fight</param>
[ModApi(Since = "0.3")]
public sealed record OverlaySeed(IReadOnlyList<(EntityId Id, RegistryEntry Type, MapPos Cell)> Buildings, IReadOnlyList<EntityId> Fights,
                                 IReadOnlyList<EntityId> Soldiers);

/// <summary>
/// The overlays of a world that already has entities (a loaded save), asked once when the panel is made: the ticks' records
/// bring every later one (<see cref="InfoOverlayPanel.Apply"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record OverlaySeedQuery(int Local) : IWorldQuery<OverlaySeed>
{
    /// <inheritdoc/>
    public OverlaySeed Answer(IWorldView live)
    {
        var buildings = new List<(EntityId, RegistryEntry, MapPos)>();
        var fights = new List<EntityId>();
        var soldiers = new List<EntityId>();
        if (live.Map is not { } map) return new OverlaySeed(buildings, fights, soldiers);
        var all = new GridRect(0, 0, map.Width - 1, map.Height - 1);
        var ids = new List<EntityId>();
        live.Query(EntityKind.Building, all, ids);
        foreach (var id in ids)
            if (live.TryGet<IBuildingView>(id, out var b) && b.Owner == Local && b.Type is { } type) buildings.Add((id, type, b.Cell));
        live.Query(EntityKind.Fight, all, fights);
        ids.Clear();
        live.Query(EntityKind.Settler, all, ids);
        foreach (var id in ids)
            if (live.TryGet<ISoldierView>(id, out var s) && s.InFight) soldiers.Add(id);
        return new OverlaySeed(buildings, fights, soldiers);
    }
}

/// <summary>
/// The info overlays' question, watched for as long as the overlay panel stands (sim-boundary.md §4.4): the content of the
/// overlays that show, read on the thread that holds the world between two ticks. The panel names the overlays it wants
/// (<see cref="Wanted"/>, swapped whole when the shown ones change), so the answer is sized by what is on the screen, and one
/// question stands for the whole match. Two such questions are never equal.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class OverlayQuestion : IWorldRefill<OverlayContent>, IEquatable<OverlayQuestion>
{
    readonly int local;
    volatile OverlayWanted wanted = OverlayWanted.None;
    // the answer's scratch, used only by the thread that answers
    readonly HashSet<RegistryEntry> inStock = new();
    readonly List<RegistryEntry> missing = new();
    readonly Dictionary<RegistryEntry, Dictionary<RegistryEntry, int>> soldierGoods = new();
    static readonly Dictionary<RegistryEntry, int> NoSoldierGoods = new();

    /// <param name="local">the local player (whose fights' clocks count for him)</param>
    public OverlayQuestion(int local) => this.local = local;

    /// <summary>
    /// The overlays asked for; the panel sets a new object when they change.
    /// </summary>
    public OverlayWanted Wanted
    {
        get => wanted;
        set => wanted = value;
    }

    /// <inheritdoc/>
    public bool Equals(OverlayQuestion? other) => ReferenceEquals(this, other);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => ReferenceEquals(this, obj);

    /// <inheritdoc/>
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    /// <inheritdoc/>
    public OverlayContent Answer(IWorldView live, OverlayContent? into)
    {
        var content = into ?? new OverlayContent();
        var asked = wanted;
        content.For = asked;
        content.Buildings.Clear();
        content.Soldiers.Clear();
        content.Fights.Clear();
        content.Goods.Clear();
        foreach (var id in asked.Buildings)
            if (live.TryGet<IBuildingView>(id, out var b) && b.Type?.Definition is BuildingDef def) content.Buildings[id] = Building(live, id, b, def, content.Goods);
        var players = live.View<IPlayersView>();
        foreach (var id in asked.Soldiers)
        {
            if (!live.TryGet<ISoldierView>(id, out var s)) continue;
            int health = (s.Type?.Definition as GoodDef)?.Soldier?.Health ?? 0;
            content.Soldiers[id] = new SoldierOverlayContent(InfoMapRules.HealthRatio(s.LifePoints, health), players?.PlayerOf(s.Owner).ColorIndex ?? s.Owner);
        }
        foreach (var id in asked.Fights)
        {
            if (!live.TryGet<IFightView>(id, out var f)) continue;
            IBuildingView? target = f.Target.IsValid && live.TryGet<IBuildingView>(f.Target, out var t) ? t : null;
            int destroy = target is not null && live.TryGet<IMilitaryBuildingView>(f.Target, out var m) ? m.DestroyCountdown : -1;
            var targetDef = target?.Type?.Definition as BuildingDef;
            content.Fights[id] = new FightOverlayContent(f.Cell != MapPos.None && f.Target.IsValid, f.Cell, targetDef?.Size ?? -1, targetDef?.Name,
                InfoMapRules.FightClock(f.AttackerPlayer == local, f.Ending, f.EndCountdown, target is not null, target?.Owner == local, destroy));
        }
        return content;
    }

    // UpdateFromBuilding S 006403c0: the building's state from the views, its missing goods appended to the answer's
    BuildingOverlayContent Building(IWorldView w, EntityId id, IBuildingView b, BuildingDef def, List<RegistryEntry> goods)
    {
        var input = Input(w, id, b, def);
        int start = goods.Count;
        if (InfoMapRules.Building(input).MissingGoods)
        {
            // UpdateMissingGoodIcons S 0063fd10: the requested goods with no delivery on its way that are not in the stock,
            // once each, in the goods' order, at most ten
            inStock.Clear();
            foreach (var (good, amount) in b.InputStock)
                if (amount > 0) inStock.Add(good);
            missing.Clear();
            var requests = b.Requests;
            for (int i = 0; i < requests.Count; i++)                // by index: a list's enumerator through its interface is garbage
            {
                var r = requests[i];
                if (!r.OnTheWay && !inStock.Contains(r.Good) && !missing.Contains(r.Good)) missing.Add(r.Good);
            }
            missing.Sort(static (x, y) => x.Id.CompareTo(y.Id));
            for (int i = 0; i < missing.Count && i < BuildingOverlayView.GoodIconCount; i++) goods.Add(missing[i]);
        }
        return new BuildingOverlayContent(input, start, goods.Count - start);
    }

    BuildingOverlayInput Input(IWorldView w, EntityId id, IBuildingView b, BuildingDef def)
    {
        int swords = 0, bows = 0;
        bool attacked = false;
        if (def.Military.Casern || def.Military.TerritoryBuilding)
        {
            // the garrison's soldiers by kind, plus the soldiers the store holds as goods: per kind every level's soldier good
            // of the building's tribe (MilitaryConfig::GetSoldierId over SoldierLevelRange) counted in Depot+0x28
            if (w.TryGet<IMilitaryBuildingView>(id, out var m))
            {
                var garrison = m.Garrison;
                for (int i = 0; i < garrison.Count; i++)
                    if (w.TryGet<ISoldierView>(garrison[i], out var sv)) { if (sv.SoldierKind == 0) swords++; else if (sv.SoldierKind == 1) bows++; }
                attacked = m.UnderAttackBy.IsValid;
            }
            var kinds = SoldierGoods(w, b.Tribe);
            foreach (var (good, amount) in b.OutputStock)
                if (kinds.TryGetValue(good, out int kind)) { if (kind == 0) swords += amount; else if (kind == 1) bows += amount; }
        }
        float? productivity = w.View<IStatisticsView>() is { } stats && stats.TryGetProductivity(id, out var pr) ? pr : null;
        // the effective construction (Building::GetEffectiveConstruction S 0055bf90): the upgrade's while one runs
        bool upgrading = b.Upgrading;
        // a barracks' coin icon: its soldier training's promotion (SoldierTraining+0x10 SoldierUpgrade, +4 enabled) is off
        bool coinsOff = def.Military.Casern && w.TryGet<ISoldierTrainingView>(id, out var training) && !training.UpgradeEnabled;
        return new BuildingOverlayInput
        {
            Name = def.Name,
            RemainingA = upgrading ? b.UpgradeRemainingA : b.RemainingA, RemainingB = upgrading ? b.UpgradeRemainingB : b.RemainingB,
            Paused = b.Paused, BuilderMissing = !b.Builder.IsValid,
            Catapult = def.Military.Catapult, WorkerLimit = def.Production.WorkerLimit, HasProductivity = def.Production.Productivity,
            Casern = def.Military.Casern, Depot = def.Depot, TerritoryBuilding = def.Military.TerritoryBuilding,
            Plants = def.Production.PlantingDeposit?.Entry is not null, Produces = def.Production.Product.Good?.Entry is not null,
            Workers = b.WorkerCount, ProductionEnabled = b.ProductionEnabled, CoinUpgradeOff = coinsOff,
            Swordsmen = swords, Bowmen = bows, UnderAttack = attacked, HitpointRatio = b.HitpointRatio, Productivity = productivity,
        };
    }

    // the soldier goods of a tribe and their kinds (the military config's tables, mi_setSoldierId)
    Dictionary<RegistryEntry, int> SoldierGoods(IWorldView w, RegistryEntry? tribe)
    {
        if (tribe is null) return NoSoldierGoods;
        if (soldierGoods.TryGetValue(tribe, out var map)) return map;
        map = new Dictionary<RegistryEntry, int>();
        if (w.Config<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey) is { } config && tribe.Definition is TribeDef t)
            for (int kind = 0; kind < config.SoldierKinds.Count; kind++)
                foreach (var level in config.SoldierKinds[kind].Levels)
                    if (level.Soldier.TryGetValue(t, out var good) && good.Entry is { } g) map.TryAdd(g, kind);
        return soldierGoods[tribe] = map;
    }
}
