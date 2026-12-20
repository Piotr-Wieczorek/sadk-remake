using Sadk.Engine;

namespace Core.Game.Military;

/// <summary>
/// <c>FightGroupSizePlan::Init</c> S 00578aa0 (military.md §3.6.2): <c>own</c> soldiers against <c>enemy</c> targets at
/// <c>ratio = own / enemy</c> (f32): floor and ceil of the ratio (both 1 below 1); for swords from 6 up both 6 with one ceil group
/// per enemy (a kind's group cap, <see cref="ISoldierKind.GroupCap"/>: the sword's 6, none for the bow); else <c>ceilGroups = own − floor × enemy</c> when positive and <c>floorGroups = (own − ceilGroups × ceil) / floor</c>
/// (unsigned division). Without soldiers on either side there is no group to form: no groups of size 1 (the original's callers
/// ask only with both sides above 0, <see cref="FightAssigner"/>; a mod's caller gets an empty plan where the ratio would be an
/// infinity or NaN).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct FightGroupSizePlan(int Floor, int Ceil, int CeilGroups, int FloorGroups)
{
    /// <summary>
    /// The plan for <paramref name="own"/> soldiers of a kind with the group cap <paramref name="groupCap"/> (0 none) against
    /// <paramref name="enemy"/> targets.
    /// </summary>
    public static FightGroupSizePlan Create(int groupCap, int own, int enemy)
    {
        if (own <= 0 || enemy <= 0) return new FightGroupSizePlan(1, 1, 0, 0);
        float ratio = (float)own / enemy;
        int floor = (int)MathF.Floor(ratio), ceil = (int)MathF.Ceiling(ratio);
        if (ratio < 1f) floor = ceil = 1;
        if (groupCap > 0 && floor >= groupCap) return new FightGroupSizePlan(groupCap, groupCap, enemy, 0);
        int ceilGroups = own > floor * enemy ? own - floor * enemy : 0;
        int floorGroups = (int)((uint)(own - ceilGroups * ceil) / (uint)floor);
        return new FightGroupSizePlan(floor, ceil, ceilGroups, floorGroups);
    }
}
