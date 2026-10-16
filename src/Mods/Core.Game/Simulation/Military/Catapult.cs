using Sadk.Engine.Simulation;

namespace Core.Game;

// The catapult's impact (Building::OnCatapultHit S 0055e080; military.md §3.10 step 5, village-buildings.md §3.15).
public sealed partial class MilitarySystem
{
    /// <summary>
    /// <c>Building::OnCatapultHit</c> S 0055e080: <c>trunc(damage / buildingArmorFactor)</c> of the hit building's owner;
    /// <c>!Building hit by Catapult</c> to the owner and, when the damage reaches the hit points, <c>!Building destroyed by
    /// Catapult</c> to the owner and <c>!Enemy Building destroyed by Catapult</c> to the attacker; the damage applied
    /// (<c>Hitpoints::ApplyDamage</c> S 0055b970, not while the cinematic flag is set) through the village's change handler.
    /// </summary>
    void OnCatapultHit(Building b, Projectile p)
    {
        float armor = Sacrifices?.BuildingArmorFactor(b.Owner) ?? 1f;
        int damage = (int)(p.Damage / (double)armor);
        Village.PostMilitaryMessage(b.Owner, "!Building hit by Catapult", b);
        if (damage >= b.Hitpoints)
        {
            Village.PostMilitaryMessage(b.Owner, "!Building destroyed by Catapult", b);
            Village.PostMilitaryMessage(p.Source.Player, "!Enemy Building destroyed by Catapult", b);
            b.RemovalReason = RemoveReason.Destroyed;
        }
        if (!CinematicActive) Village.ApplyBuildingDamage(b, damage);
    }
}
