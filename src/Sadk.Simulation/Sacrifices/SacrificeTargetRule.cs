using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// What <see cref="ISacrificeTargetRule"/> is asked: whether <paramref name="Owner"/> may start the sacrifice
/// <paramref name="Entry"/> (its definition <paramref name="Def"/>, with its <see cref="SacrificeDef.Target"/> and
/// <see cref="SacrificeDef.TargetGroup"/>) against the player <paramref name="Candidate"/>, who is the owner's enemy when
/// <paramref name="IsEnemy"/> (<see cref="Player.IsEnemyOf"/>: <c>players.hostility</c>).
/// </summary>
/// <param name="Entry">the sacrifice's registry entry</param>
/// <param name="Def">its definition</param>
/// <param name="Owner">the player who offers it</param>
/// <param name="Candidate">the player it would be aimed at</param>
/// <param name="IsEnemy">the candidate is the owner's enemy</param>
[ModApi(Since = "0.4")]
public readonly record struct SacrificeTargetQuery(RegistryEntry Entry, SacrificeDef Def, int Owner, int Candidate, bool IsEnemy);

/// <summary>
/// <c>sacrifice.targets</c> (mod-surface.md A14): who a sacrifice may be aimed at. core.game's (<see cref="CoreGameSacrificeTargets"/>)
/// is the original's two branches of <see cref="SacrificeDef.Target"/>: a sacrifice aimed at enemies at any enemy of the owner
/// (<c>PlayerTable::HasEnemyOf</c> S 005bdf30, the target chooser <c>ShowTargetChoice</c> S 00627210), one aimed at the owner
/// at the owner alone (<c>VillageSacrifice::Start</c> S 005615e0). A layer gives a sacrifice of its own another group (allies,
/// every other player, by its <see cref="SacrificeDef.TargetGroup"/>); the definition's <see cref="SacrificeDef.Target"/> still
/// says whether it is aimed at others (who is asked to choose, who is told).
/// <para>
/// Asked only while a mod layers it: then the order and start checks' "has an enemy" (codes 2 and 7) is "has a player it may
/// be aimed at", a site of the automatic class waits for an allowed target, the start command refuses a target the rule
/// refuses (<c>target-refused</c>), and the target chooser offers the players it allows. With core.game's alone the village
/// and the chooser compute the original's answers.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("sacrifice.targets")]
public interface ISacrificeTargetRule
{
    /// <summary>
    /// The owner may aim the sacrifice at the candidate.
    /// </summary>
    bool MayTarget(in SacrificeTargetQuery q);
}

/// <summary>
/// core.game's <c>sacrifice.targets</c> (<see cref="ISacrificeTargetRule"/>): the original's two branches.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameSacrificeTargets : ISacrificeTargetRule
{
    /// <inheritdoc/>
    public virtual bool MayTarget(in SacrificeTargetQuery q) => Original(q.Def, q.Owner, q.Candidate, q.IsEnemy);

    /// <summary>
    /// The original's answer: aimed at enemies, an enemy of the owner (S 005bdf30, S 00627210); aimed at the owner, the owner
    /// (S 005615e0).
    /// </summary>
    public static bool Original(SacrificeDef def, int owner, int candidate, bool isEnemy) =>
        def.Target == SacrificeTarget.Enemies ? isEnemy : candidate == owner;
}
