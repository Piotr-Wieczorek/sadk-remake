using Sadk.Engine.Simulation;

namespace Core.Game;

// The military half of the computer player (ai-player.md §3.10-§3.16: soldiers, posture, attacks, fights, catapults,
// sacrifices) is not built. Its entry points exist so the next step only fills them: the fight hooks below (the military
// calls them through IMilitaryAi), the per-player schedule (AiPlayer.UpdateMilitary: MilitarySettings 53, AttackSystem 141,
// SoldierCreation 409, CatapultConstruction 5, catapult production 141, WeaponProduction 631, CoinProduction 647,
// MilitaryUpgrade 37, Casern 3, attack watches 127, MilitaryLimiter 53 after MilitaryBuildingCreation 311, S 00585380),
// the sacrifice manager (647, AiPlayer.UpdateConquered's row 14) and the casern placement switch
// (AiPlayer.CasernPlacementEnabled, set by need creation's stage 2).
public sealed partial class ComputerPlayerSystem
{
    /// <summary>
    /// <c>Fight::SetTargetBuilding</c> S 00570760 → S 0053be90: the defending computer player's attack watch
    /// (<c>AiAttackWatch_InitFromAttack</c> S 0059b3f0: a defence score draw and an ignore roll, §3.13, §8). Not built: no
    /// watch, no draw.
    /// </summary>
    public void FightCreated(Fight fight) { }

    /// <summary>
    /// <c>Fight::dtor</c> S 00571790 → S 0053bed0: the attack watches of both parties removed. Not built.
    /// </summary>
    public void FightRemoved(Fight fight) { }

    /// <summary>
    /// <c>AIPlayers_RecordFightInHistory</c> at the start countdown's end: the fight history (<c>Ai FightSettings</c>, §7).
    /// Not built.
    /// </summary>
    public void RecordFight(Fight fight) { }
}
