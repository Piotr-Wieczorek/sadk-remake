using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The catapults (<c>NVillage::Catapult</c>, <c>Building+0xf4</c>; military.md §3.10, village-buildings.md §3.15), owned by
/// <see cref="MilitarySystem"/>: the target search (<c>Catapult::SelectTarget</c> S 00567d20, <c>CatapultTargetSearch</c> S 00567c60
/// / S 00567be0 / S 00567ac0, <c>Military::IsValidCatapultTarget</c> S 0055fff0), the state the worker's <c>CatapultAttack</c> movie
/// changes (<c>AimAtTarget</c> S 00567600, <c>ClearAim</c> S 00567620, <c>ClearTarget</c> S 005675f0, the rotation of
/// <c>RotateCatapult::Start</c> S 0077e980), the shot (<c>Catapult::Fire</c> S 005678b0) and the impact
/// (<c>Building::OnCatapultHit</c> S 0055e080). The worker's side (<c>ChooseNextWork</c> mode 5, <c>TryStartCatapultAttack</c>
/// S 0065d410) is in <see cref="Settlers.VillageWorkerJobs"/>, the movies in CatapultMovies.cs. The catapult draws no random
/// number (military.md §8).
/// </summary>
public sealed class Catapults : MilitaryPart
{
    internal Catapults(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    FightController FightController => Military.FightController;

    ProjectileList ProjectileList => Military.ProjectileList;

    /// <summary>
    /// <c>Military::IsActiveMilitaryBuilding</c> S 0055fea0: a headquarters type (type <c>+0x54</c>, <c>+0xf1</c>, <c>+0xf5</c>), a
    /// catapult (<c>+0xb0</c>), or a type with a soldier limit (<c>+0x98</c>) whose territory updater is active (building
    /// <c>+0xc4</c> is the <c>TerritoryUpdater</c>, byte <c>+0x08</c> its <c>bActive</c>: an occupied military building).
    /// </summary>
    public static bool IsActiveMilitaryBuilding(Building b)
    {
        var d = b.Definition;
        return VillageSystem.IsHeadquartersType(d) || d.Military.Catapult || d.Military.SoldierLimit != 0 && b.TerritoryActive;
    }

    /// <summary>
    /// <c>Military::IsValidCatapultTarget(player)</c> S 0055fff0: the building's cell is explored by the player, its owner is the
    /// player's enemy, it is finished (both remaining amounts at most 0), a fight on it is led by an enemy of the player, and it
    /// is an active military building (<see cref="IsActiveMilitaryBuilding"/>).
    /// </summary>
    public bool IsValidCatapultTarget(Building b, int player)
    {
        if (!PlayerTable.IsSlot(player) || !PlayerTable.IsSlot(b.Owner) || !Map.InMap(b.Cell) || !Map.IsExplored(b.Cell, player)) return false;
        var me = Players[player];
        if (!Players[b.Owner].IsEnemyOf(me) || !b.Finished) return false;
        if (b.Fight.IsValid && FightController.FightOf(b) is { } f && PlayerTable.IsSlot(f.AttackerPlayer) && !Players[f.AttackerPlayer].IsEnemyOf(me)) return false;
        return IsActiveMilitaryBuilding(b);
    }

    /// <summary>
    /// The candidates of <c>CatapultTargetSearch::CollectAll</c> S 00567be0 as <c>SelectTarget</c> runs it (no landmass filter,
    /// military pass on): the village's catapult list, its territory-building list, the catapult list <b>again</b>, each filtered
    /// to types that are not headquarters, then the territory-building list filtered to headquarters types; each building a valid
    /// target (<see cref="IsValidCatapultTarget"/>) within <paramref name="range"/> cells of <paramref name="centre"/>
    /// (<c>&lt;=</c>, <c>CollectFromList</c> S 00567ac0). An enemy catapult is listed twice.
    /// </summary>
    public List<Building> CatapultTargetCandidates(int player, MapPos centre, int range)
    {
        var candidates = new List<Building>();
        void Collect(IReadOnlyList<Building> list, bool headquarters)
        {
            foreach (var b in list)
                if (IsValidCatapultTarget(b, player) && VillageSystem.IsHeadquartersType(b.Definition) == headquarters
                    && HexGrid.Distance(b.Cell, centre) <= range)
                    candidates.Add(b);
        }
        Collect(Village.CatapultBuildings, false);
        Collect(Village.TerritoryBuildings, false);
        Collect(Village.CatapultBuildings, false);
        Collect(Village.TerritoryBuildings, true);
        return candidates;
    }

    /// <summary>
    /// <c>Catapult::SelectTarget</c> S 00567d20: of the candidates around the catapult's anchor within its working radius
    /// (<see cref="CatapultTargetCandidates"/>), <c>candidates[targetSeed mod count]</c> (unsigned); its anchor becomes the target
    /// cell, (−1, −1) without a candidate. Returns the chosen building.
    /// </summary>
    public Building? SelectCatapultTarget(Building catapult)
    {
        var c = catapult.Military.Catapult;
        var candidates = CatapultTargetCandidates(catapult.Owner, catapult.Cell, catapult.Definition.Production.WorkingRadius);
        var chosen = candidates.Count == 0 ? null : candidates[(int)((uint)c.TargetSeed % (uint)candidates.Count)];
        c.Target = chosen?.Cell ?? MapPos.None;
        return chosen;
    }

    /// <summary>
    /// The ammunition: the first good of the recipe of the type's product slot 0 (<c>BuildingProperty::GetGoods(0)</c>, the cost
    /// list of that good, entry 0; S 00567a30, S 005678b0). For the shipped catapults <c>bp_setGoods</c> names the catapult stone
    /// group and its first cost is the tribe's stone. Null without one.
    /// </summary>
    public static RegistryEntry? CatapultAmmunition(Building catapult) =>
        ProductionRules.RecipeOf(catapult.Definition) is { Count: > 0 } recipe ? recipe[0].Good?.Entry : null;

    /// <summary>
    /// <c>Catapult::HasAmmo</c> S 00567a30: the input stock holds the ammunition.
    /// </summary>
    public static bool HasCatapultAmmo(Building catapult) =>
        CatapultAmmunition(catapult) is { } ammo && catapult.InputStock.GetCount(ammo) > 0;

    /// <summary>
    /// <c>Catapult::ClearTarget</c> S 005675f0: the target cell (−1, −1); the worker's <c>ChooseNextWork</c> does it when it brings a
    /// ware out or the production is off.
    /// </summary>
    public static void ClearCatapultTarget(Building catapult) => catapult.Military.Catapult.Target = MapPos.None;

    /// <summary>
    /// <c>Catapult::AimAtTarget</c> S 00567600 (<c>CatapultAttack::Start</c>): <c>targetSeed + 1</c>, the aim = the target.
    /// </summary>
    internal void AimCatapult(Building catapult)
    {
        var c = catapult.Military.Catapult;
        c.TargetSeed++;
        c.Aim = c.Target;
        CatapultChanged(catapult);
    }

    /// <summary>
    /// <c>Catapult::ClearAim</c> S 00567620 (the shot finished): the aim (−1, −1).
    /// </summary>
    internal void ClearCatapultAim(Building catapult)
    {
        catapult.Military.Catapult.Aim = MapPos.None;
        CatapultChanged(catapult);
    }

    /// <summary>
    /// <c>RotateCatapult::Start</c> S 0077e980: the target direction is the hex direction from the anchor to the aim, 1 when the
    /// aim is outside the map; <c>turns</c> the shorter way round from the current direction (<see cref="CatapultTurns"/>); the
    /// target direction becomes the pending one. Returns the rotation's ticks, <c>(turns + 1) ×
    /// cfg_setCatapultRotationTimeFactor</c> (float32).
    /// </summary>
    internal float StartCatapultRotation(Building catapult)
    {
        var c = catapult.Military.Catapult;
        int target = Map.InMap(c.Aim) ? HexGrid.DirectionTo(catapult.Cell, c.Aim) : 1;
        int turns = CatapultTurns(c.Direction, target);
        float factor = GameConfig.CatapultRotationTimeFactor;
        c.PendingDirection = target;
        CatapultChanged(catapult);
        return (turns + 1) * factor;
    }

    /// <summary>
    /// The turn steps of <c>RotateCatapult::Start</c> S 0077e980: <c>min(|cur − target|, |target − cur|)</c>, and when that is above
    /// 3, <c>min(|cur − target + 6|, |target − cur + 6|)</c>.
    /// </summary>
    public static int CatapultTurns(int current, int target)
    {
        int a = current - target, b = target - current;
        int turns = Math.Min(Math.Abs(a), Math.Abs(b));
        if (turns > 3) turns = Math.Min(Math.Abs(a + 6), Math.Abs(b + 6));
        return turns;
    }

    /// <summary>
    /// <c>Catapult::CommitPendingDirection</c> (<c>RotateCatapult::Update</c> S 0077e950, the rotation run out): the pending
    /// direction becomes the direction.
    /// </summary>
    internal void CommitCatapultDirection(Building catapult)
    {
        var c = catapult.Military.Catapult;
        c.Direction = c.PendingDirection;
        CatapultChanged(catapult);
    }

    /// <summary>
    /// <c>Catapult::ClearLastFireStamp</c> (<c>ShootCatapult::Update</c> S 0077eb00, the shot's animation run out): the fire stamp 0.
    /// </summary>
    internal static void ClearCatapultFireStamp(Building catapult)
    {
        catapult.Military.Catapult.LastFireStamp = 0f;
        // the running shot the presentation draws (BuildingRenderInputs.CatapultFiring)
        catapult.MarkRenderInputs();
    }

    /// <summary>
    /// <c>Catapult::Fire</c> S 005678b0 (<c>ShootCatapult::Start</c> S 0077eb30): unless the cinematic flag is set, one unit of the
    /// ammunition out of the input stock and one requested again; the fire stamp = <c>GameSystem+0x78</c> (also under the
    /// cinematic); a projectile of type 1 (one id) with <c>flightTicks = trunc(hexDistance(anchor, aim) ×
    /// cfg_setCatapultFlightTimeFactor)</c> (the FPU set to truncation, S 005679b5); when the aim is the target and a building is
    /// anchored on the target cell (<c>FindBuildingAtOrNearest(target, 0)</c>), the projectile flies at that building, else at the
    /// aim cell; then the catapult is its source (<c>SetSourceCatapult</c> S 00572de0: the damage = the type's
    /// <c>bp_setCatapultDamage</c>, the launch announced when the flight is not 0) and the catapult's projectile reference.
    /// </summary>
    internal void FireCatapult(Building catapult)
    {
        var c = catapult.Military.Catapult;
        if (!CinematicActive && CatapultAmmunition(catapult) is { } ammo)
        {
            catapult.InputStock.RemoveOne(ammo);
            catapult.Requests.AddRequest(ammo);
            World.Emit(new BuildingStockChanged(catapult.Id));
        }
        c.LastFireStamp = Village.NextTickTime;
        catapult.MarkRenderInputs();
        var p = new Projectile(World.Ids.NewId())
        {
            Type = (int)Sadk.Engine.Content.ProjectileType.CatapultStone,
            FlightTicks = ProjectileList.BowFlightTicks(HexGrid.Distance(catapult.Cell, c.Aim), GameConfig.CatapultFlightTimeFactor),
        };
        ProjectileList.List.Add(p);
        if (c.Aim == c.Target && Village.BuildingAt(c.Target) is { } target)
        {
            p.Target.Kind = 1;
            p.Target.Building = target.Id;
            p.Target.Cell = target.Cell;
            p.Target.Player = target.Owner;
            target.IncomingProjectiles.Add(p.Id);   // MilitaryLink_LinkProjectileToTargetBuilding S 0053ce00
        }
        else
        {
            p.Target.Kind = 2;
            p.Target.Cell = c.Aim;
        }
        p.Source.Kind = 1;
        p.Source.Building = catapult.Id;
        p.Source.Cell = catapult.Cell;
        p.Source.Player = catapult.Owner;
        p.Damage = catapult.Definition.Military.CatapultDamage;
        ProjectileList.Launched(p, catapult.Id, catapult.Owner, catapult.Cell, catapult.FinePos, p.Target.Building);
        c.Projectile = p.Id;
    }

    /// <summary>
    /// The damage a catapult's hit does to a building, <c>trunc(damage / buildingArmorFactor)</c> (<c>Building::OnCatapultHit</c>
    /// S 0055e080). A factor that is not above 0 (a mod's sacrifices answering 0, a negative value or NaN; core.game's is above 0
    /// always) divides nothing: the hit does its plain damage, where the original's division would destroy the building with
    /// any hit or heal it.
    /// </summary>
    public static int DamageAfterArmor(int damage, float armorFactor) =>
        armorFactor > 0f ? (int)(damage / (double)armorFactor) : damage;

    /// <summary>
    /// <c>Building::OnCatapultHit</c> S 0055e080 (read 2026-10-16): <c>!Building hit by Catapult</c> (type 1, the hit building's
    /// type name) to the owner at the projectile's source cell (<c>MilitaryProjectile +0xc0</c>, the catapult's anchor), posted or
    /// refreshed (<c>PlayerMessages_FindNearWithArgForPlayer</c> + <c>Timer_ResetTo600AndRegister</c> S 005c0230: one row per
    /// catapult, not one per hit); <c>trunc(damage / buildingArmorFactor)</c> of the hit building's owner; when it reaches the hit
    /// points, <c>!Building destroyed by Catapult</c> to the owner at the source cell and <c>!Enemy Building destroyed by
    /// Catapult</c> to the attacker at the hit building's anchor (both posted); the damage applied (<c>Hitpoints::ApplyDamage</c>
    /// S 0055b970, not while the cinematic flag is set) through the village's change handler.
    /// </summary>
    internal void OnCatapultHit(Building b, Projectile p)
    {
        Village.PostMilitaryMessage(b.Owner, "!Building hit by Catapult", b, p.Source.Cell, refresh: true);
        float armor = Sacrifices?.BuildingArmorFactor(b.Owner) ?? 1f;
        int damage = DamageAfterArmor(p.Damage, armor);
        if (damage >= b.Hitpoints)
        {
            Village.PostMilitaryMessage(b.Owner, "!Building destroyed by Catapult", b, p.Source.Cell);
            Village.PostMilitaryMessage(p.Source.Player, "!Enemy Building destroyed by Catapult", b);
            b.RemovalReason = RemoveReason.Destroyed;
        }
        if (!CinematicActive) Village.ApplyBuildingDamage(b, damage);
    }

    void CatapultChanged(Building catapult)
    {
        var c = catapult.Military.Catapult;
        World.Emit(new CatapultChanged(catapult.Id, c.Direction, c.PendingDirection, c.Aim));
    }
}
