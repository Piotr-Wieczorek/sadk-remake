using Core.Game.Military;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The soldier's serialisation: its save record, its load and relink, its checksum record (<see cref="WriteUntagged"/>)
/// and its part of the state hash, in one place; the base's are <see cref="Settler"/>'s (Settler.Store.cs).
/// </para>
/// </remarks>
public partial class Soldier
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
    /// (<see cref="SoldierFightState.Save"/>), the order building, paired soldier and order references, then the base.
    /// <para>
    /// The remake's own, in the settler's tail (<see cref="Settler.TailKind"/>) after the base's: the cell of the last tick,
    /// which the exploration step compares (<c>TakePreviousCell</c>).
    /// </para>
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        var tail = w.Tail(TailKind, Id.Value);
        WriteMovieRecords(w);
        FightState.Save(w, tail);
        WriteOrderRecords(w);
        SaveDerived(w, typeof(Soldier));
        SaveBase(w);
        FightState.SaveDeferred(w, tail);
        tail.Cell(lastCell);
    }

    // the class part of Soldier::Store before the fight state, which the checksum hashes as it is (StoreUntagged); a walk the
    // soldier has not made yet is written as the world's fresh record of it (FreshMovieRecords)
    void WriteMovieRecords(SaveWriter w)
    {
        var fresh = System.FreshMovies;
        w.Section("SettlersSoldier", 1);
        if (goToWorkingPlace is { } goTo) goTo.Save(w);
        else fresh.SoldierGoToWorkingPlace.Write(w, this, static (s, soldier) =>
            new GoToWorkingPlace(soldier, new MoveToStreetPosition(soldier, soldier.WorkingPlaceGridCell), new EnterBuilding(soldier, soldier.System.Buildings)).Save(s));
        w.Unique(Building);
        OwnLeaveBuilding.Save(w);
        if (moveToAttackBuilding is { } attack) attack.Save(w);
        else fresh.SoldierMoveToAttackBuilding.Write(w, this, static (s, soldier) => new MoveToAttackBuilding(soldier).Save(s));
        if (returnToMilitaryBuilding is { } back) back.Save(w);
        else fresh.SoldierReturnToMilitaryBuilding.Write(w, this, static (s, soldier) => new ReturnToMilitaryBuilding(soldier).Save(s));
        w.Section("SettlersLivePoints", 1);
        w.Int32(HitPoints);
        w.Int32(RegenCounter);
        w.Section("SettlersBow", 0);
        w.Unique(LastProjectile?.Id ?? EntityId.None);
        w.Section("Logic ReferncesProjectile", 0);
        w.Count(IncomingProjectiles.Count);
        foreach (var p in IncomingProjectiles) w.Unique(p.Id);
    }

    // the class part after the fight state: the order building, the paired soldier, the order
    void WriteOrderRecords(SaveWriter w)
    {
        w.Unique(OrderBuilding);
        w.Unique(PairedSoldier);
        w.Unique(Order?.Id ?? EntityId.None);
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
        bool deferred = FightState.Load(r, out var fight, out var targetedBy, out var group);
        OrderBuilding = r.Unique();
        PairedSoldier = r.Unique();
        var order = r.Unique();
        LoadDerived(r, load, typeof(Soldier));
        LoadBase(r);
        // the record names the soldier only in its base: its tail continues after the base's part
        var tail = r.Tail(TailKind, Id.Value);
        if (deferred) FightState.LoadDeferred(tail, targetedBy, ref group);
        if (tail is not null) lastCell = tail.Cell();
        pending = (lastProjectile, projectiles, fight, targetedBy, group, order);
    }

    /// <summary>
    /// The relink of <c>Soldier::PostLoad</c> S 00658ba0: the projectiles, the fight, the fight groups
    /// (<see cref="ProjectileList.ProjectileById"/>, <see cref="FightController.FightById"/>, <see cref="FightController.GroupById"/>)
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
        LastProjectile = Find((x, id) => x.ProjectileList.ProjectileById(id), p.LastProjectile, "projectile");
        IncomingProjectiles.Clear();
        foreach (var id in p.Projectiles)
            if (Find((x, i) => x.ProjectileList.ProjectileById(i), id, "incoming projectile") is { } projectile) IncomingProjectiles.Add(projectile);
        FightState.Fight = Find((x, id) => x.FightController.FightById(id), p.Fight, "fight");
        FightState.TargetedBy.Clear();
        foreach (var id in p.TargetedBy)
            if (Find((x, i) => x.FightController.GroupById(i), id, "fight group") is { } g) FightState.TargetedBy.Add(g);
        FightState.Group = Find((x, id) => x.FightController.GroupById(id), p.Group, "fight group");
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

    /// <summary>
    /// <c>Soldier::StoreUntagged</c> S 00658c30: the class part of <see cref="SaveRecord"/> through the checksum's stream
    /// (<see cref="ChecksumWriter.Record{T}"/>: no tags), except the fight state, which the checksum writes in its own form
    /// (<see cref="SoldierFightState.WriteChecksum"/>, S 0065ba40); then the base. The remake's appended cell is not hashed.
    /// </summary>
    public override void WriteUntagged(ChecksumWriter w)
    {
        w.Record(this, static (s, soldier) => soldier.WriteMovieRecords(s));
        FightState.WriteChecksum(w);
        w.Record(this, static (s, soldier) => soldier.WriteOrderRecords(s));
        WriteDerivedChecksum(w, typeof(Soldier));
        WriteBaseUntagged(w);
    }

    /// <summary>
    /// The base's state, then what the save keeps of the soldier beyond the checksum's record: the cell before the last
    /// movement (the exploration's).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        base.WriteState(w);
        w.Int32(lastCell.X);
        w.Int32(lastCell.Y);
    }
}
