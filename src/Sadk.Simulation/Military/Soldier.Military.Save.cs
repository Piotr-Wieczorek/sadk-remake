using Core.Game.Military;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

public sealed partial class Soldier
{
    // the references read by the load, resolved by the relink
    (EntityId LastProjectile, List<EntityId> Projectiles, EntityId Fight, List<EntityId> TargetedBy, EntityId Group, EntityId Order)? pending;

    /// <summary>
    /// <c>Soldier::Store</c> S 00658960: the tag <c>SettlersSoldier</c> v1, <c>GoToWorkingPlace</c>, the home reference,
    /// <c>LeaveBuilding</c>, <c>MoveToAttackBuilding</c>, <c>Fight</c> (nothing), <c>ReturnToMilitaryBuilding</c>,
    /// <c>MoveToPosition</c> (nothing), the life points (<c>Livepoints::Store</c> S 0065da90: the tag
    /// <c>SettlersLivePoints</c> v1, ints life points and regeneration ticks), the bow (<c>Bow::Store</c> S 0065f170: the tag
    /// <c>SettlersBow</c> v0, the projectile reference), the incoming projectiles (<c>ReferencesProjectile::Store</c>
    /// S 0053de50: the tag <c>Logic ReferncesProjectile</c> v0, count, references), the fight state
    /// (<see cref="SaveFightState"/>), the order building, paired soldier and order references, then the base.
    /// <para>
    /// Appended after the base (the remake's own): the cell of the last tick, which the exploration step compares
    /// (<c>TakePreviousCell</c>).
    /// </para>
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        w.Section("SettlersSoldier", 1);
        (goToWorkingPlace ?? new GoToWorkingPlace(this, new MoveToStreetPosition(this, WorkingPlaceGridCell), new EnterBuilding(this, System.Buildings))).Save(w);
        w.Unique(Building);
        OwnLeaveBuilding.Save(w);
        (moveToAttackBuilding ?? new MoveToAttackBuilding(this)).Save(w);
        (returnToMilitaryBuilding ?? new ReturnToMilitaryBuilding(this)).Save(w);
        w.Section("SettlersLivePoints", 1);
        w.Int32(HitPoints);
        w.Int32(RegenCounter);
        w.Section("SettlersBow", 0);
        w.Unique(LastProjectile?.Id ?? EntityId.None);
        w.Section("Logic ReferncesProjectile", 0);
        w.Count(IncomingProjectiles.Count);
        foreach (var p in IncomingProjectiles) w.Unique(p.Id);
        SaveFightState(w);
        w.Unique(OrderBuilding);
        w.Unique(PairedSoldier);
        w.Unique(Order?.Id ?? EntityId.None);
        SaveBase(w);
        w.Cell(lastCell);
    }

    /// <summary>
    /// <c>SoldierFightState::Store</c> S 0065b8b0: the tag <c>Settlers Fight</c> v3, the fight reference and, in the original
    /// only when it is valid, int <c>+4</c>, the attackers (<c>ReferencesSoldier::Store</c> S 0053d500: the tag
    /// <c>Soldiers Container</c> v0, count, references), the defended building, byte retarget, the opponent, the attacked
    /// building, cells A and B, vertex C, byte left fight, the groups that target the soldier (<c>Logic ReferncesFightGroup</c>
    /// v0), the group reference, bytes strike hits and in fight. The remake writes the fields also without a fight (a
    /// soldier on its way to attack a building holds the building before any fight exists): appended in the same place.
    /// </summary>
    void SaveFightState(SaveWriter w)
    {
        var fs = FightState;
        w.Section("Settlers Fight", 3);
        w.Unique(fs.Fight?.Id ?? EntityId.None);
        w.Int32(fs.Unused04);
        w.Section("Soldiers Container", 0);
        w.Count(fs.Attackers.Count);
        foreach (var a in fs.Attackers) w.Unique(a);
        w.Unique(fs.DefendedBuilding);
        w.Bool(fs.Retarget);
        w.Unique(fs.Opponent);
        w.Unique(fs.AttackedBuilding);
        w.Cell(fs.CellA);
        w.Cell(fs.CellB);
        w.Fine(fs.CellC);
        w.Bool(fs.LeftFight);
        w.Section("Logic ReferncesFightGroup", 0);
        w.Count(fs.TargetedBy.Count);
        foreach (var g in fs.TargetedBy) w.Unique(g.Id);
        w.Unique(fs.Group?.Id ?? EntityId.None);
        w.Bool(fs.StrikeHits);
        w.Bool(fs.InFight);
    }

    /// <summary>
    /// <c>Soldier::Load</c> for version 1 (the order reference came with it). The references to projectiles, the fight, the
    /// groups and the order are kept by id until <see cref="Relink"/>.
    /// </summary>
    internal override void LoadRecord(SaveReader r, SaveLoad load)
    {
        r.Section("SettlersSoldier", 1);
        GoToWorkingPlaceMovie.Load(r);
        Building = r.Unique();
        OwnLeaveBuilding.Load(r);
        MoveToAttackBuildingMovie.Load(r);
        ReturnToMilitaryBuildingMovie.Load(r);
        r.Section("SettlersLivePoints", 1);
        HitPoints = r.Int32();
        RegenCounter = r.Int32();
        r.Section("SettlersBow", 0);
        var lastProjectile = r.Unique();
        r.Section("Logic ReferncesProjectile", 0);
        int n = r.Count(20);
        var projectiles = new List<EntityId>(n);
        for (int i = 0; i < n; i++) projectiles.Add(r.Unique());
        var fs = FightState;
        r.Section("Settlers Fight", 3);
        var fight = r.Unique();
        fs.Unused04 = r.Int32();
        r.Section("Soldiers Container", 0);
        fs.Attackers.Clear();
        n = r.Count(20);
        for (int i = 0; i < n; i++) fs.Attackers.Add(r.Unique());
        fs.DefendedBuilding = r.Unique();
        fs.Retarget = r.Bool();
        fs.Opponent = r.Unique();
        fs.AttackedBuilding = r.Unique();
        fs.CellA = r.Cell();
        fs.CellB = r.Cell();
        fs.CellC = r.Fine();
        fs.LeftFight = r.Bool();
        r.Section("Logic ReferncesFightGroup", 0);
        n = r.Count(20);
        var targetedBy = new List<EntityId>(n);
        for (int i = 0; i < n; i++) targetedBy.Add(r.Unique());
        var group = r.Unique();
        fs.StrikeHits = r.Bool();
        fs.InFight = r.Bool();
        OrderBuilding = r.Unique();
        PairedSoldier = r.Unique();
        var order = r.Unique();
        LoadBase(r);
        lastCell = r.Cell();
        pending = (lastProjectile, projectiles, fight, targetedBy, group, order);
    }

    /// <summary>
    /// The relink of <c>Soldier::PostLoad</c> S 00658ba0: the projectiles, the fight, the fight groups
    /// (<see cref="MilitarySystem.ProjectileById"/>, <see cref="MilitarySystem.FightById"/>, <see cref="MilitarySystem.GroupById"/>)
    /// and the order (<see cref="VillageSystem.OrderById"/>) by id. A missing one is left out with a warning.
    /// </summary>
    internal override void Relink(SaveLoad load)
    {
        if (pending is not { } p) return;
        pending = null;
        var military = System.World.TryGetSystem<MilitarySystem>(out var m) ? m : null;
        T? Find<T>(Func<MilitarySystem, EntityId, T?> lookup, EntityId want, string what) where T : class
        {
            if (!want.IsValid) return null;
            if (military is not null && lookup(military, want) is { } found) return found;
            load.Warn($"{this}: its {what} {want} is not loaded");
            return null;
        }
        LastProjectile = Find((x, id) => x.ProjectileById(id), p.LastProjectile, "projectile");
        IncomingProjectiles.Clear();
        foreach (var id in p.Projectiles)
            if (Find((x, i) => x.ProjectileById(i), id, "incoming projectile") is { } projectile) IncomingProjectiles.Add(projectile);
        FightState.Fight = Find((x, id) => x.FightById(id), p.Fight, "fight");
        FightState.TargetedBy.Clear();
        foreach (var id in p.TargetedBy)
            if (Find((x, i) => x.GroupById(i), id, "fight group") is { } g) FightState.TargetedBy.Add(g);
        FightState.Group = Find((x, id) => x.GroupById(id), p.Group, "fight group");
        Order = null;
        if (p.Order.IsValid)
        {
            Order = System.World.TryGetSystem<VillageSystem>(out var village) ? village.OrderById(p.Order) : null;
            if (Order is null) load.Warn($"{this}: its order {p.Order} is not loaded");
        }
    }

    /// <summary>
    /// The base's announcement, then <c>Soldier::PostLoad</c> S 00658ba0's: a soldier in a fight raises "entered fight" again
    /// (<see cref="SoldierFightLinkChanged"/>), and the life points as the presentation shows them
    /// (<see cref="SoldierLifeChanged"/>).
    /// </summary>
    internal override void AnnounceLoaded()
    {
        base.AnnounceLoaded();
        System.Emit(new SoldierLifeChanged(Id, HitPoints, MaxHealth <= 0 ? 1f : (float)HitPoints / MaxHealth));
        if (FightState.InFight) System.Emit(new SoldierFightLinkChanged(Id, FightState.Fight?.Id ?? EntityId.None, true));
    }
}
