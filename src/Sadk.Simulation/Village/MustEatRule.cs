using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// What <see cref="IMustEatRule"/> is asked about a mine: the building and its type, its owner, the owner's answer whether
/// its mines need food (<see cref="Player.MinesNeedFood"/>: <c>players.startLevel</c>, <c>Player::IsStateNotDefault</c>
/// S 005be330) and the owner's sacrifice flag 7 (<c>Effect_MinerNeedNoFood</c>: 1 while an own sacrifice frees the miners
/// from food).
/// </summary>
/// <param name="Building">the mine</param>
/// <param name="Type">its type</param>
/// <param name="Owner">its owner's slot</param>
/// <param name="MinesNeedFood">the owner's mines need food (<c>players.startLevel</c>'s answer)</param>
/// <param name="MinerNeedNoFood">the owner's sacrifice flag 7</param>
[ModApi(Since = "0.4")]
public readonly record struct MustEatQuery(Building Building, BuildingDef Type, int Owner, bool MinesNeedFood, int MinerNeedNoFood);

/// <summary>
/// <c>production.mustEat</c> (mod-surface.md E4): whether a mine must eat for its cycle, as the original's
/// <c>CanStartProduction</c> S 00565bd0 (a mine that must eat starts only with its first recipe entry in stock) and
/// <c>Production::Start</c> S 005657c0 (only a mine that must eat takes its food) ask it. Whether a mine files its food
/// requests at all (<c>Production::RequestAllInputs</c> S 00565a70) is the owner's <see cref="Player.MinesNeedFood"/>, as in the
/// original (<c>IsStateNotDefault</c> without the sacrifice flag): a layer that frees a player's mines from food altogether
/// layers <c>players.startLevel</c>, one that lets a mine work without eating the food it still asks for layers this rule.
/// <para>
/// The village asks it only while a mod layers it, and only for a mine (<see cref="VillageSystem.MineOwnerOf"/>);
/// core.game's (<see cref="CoreGameMustEat"/>) is the original's <c>MineRules.MustEat</c>: the flag is not 1 and the mines need
/// food. A pure answer: the production asks it again each tick a mine could start.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("production.mustEat")]
public interface IMustEatRule
{
    /// <summary>
    /// The mine must eat: it starts a cycle only with its food in stock and takes it at the start.
    /// </summary>
    bool MustEat(in MustEatQuery q);
}

/// <summary>
/// core.game's <c>production.mustEat</c> (<see cref="IMustEatRule"/>): the original's test of S 00565bd0 and S 005657c0.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameMustEat : IMustEatRule
{
    /// <inheritdoc/>
    public virtual bool MustEat(in MustEatQuery q) => Original(q.MinesNeedFood, q.MinerNeedNoFood);

    /// <summary>
    /// The original's test (<c>MineRules.MustEat</c>): the sacrifice flag 7 is not 1 and the owner's mines need food.
    /// </summary>
    public static bool Original(bool minesNeedFood, int minerNeedNoFood) => minerNeedNoFood != 1 && minesNeedFood;
}
