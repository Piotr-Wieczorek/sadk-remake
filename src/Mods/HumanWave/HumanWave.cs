using Core.Game.Military;
using Sadk.Engine.Simulation;

namespace HumanWaveMod;

/// <summary>
/// Doctrine of the Human Wave: while one of the mod's sacrifices (<c>humanwave.doctrine*</c>) runs for a player,
/// that player's sword groups strike with at least the superiority <see cref="DoctrineSuperiority"/> (the original's is 0.2), so three
/// attackers deal twice and five three times one soldier's net damage; a higher superiority of the rule below stays. Every
/// other player keeps the rule below. The rule
/// reads what runs through the query's sacrifices view, so it keeps no state of its own and a save needs nothing of it.
/// </summary>
[SlotImplementation]
public sealed class HumanWave(IGroupSuperiorityRule below) : GroupSuperiorityLayer(below)
{
    /// <summary>
    /// The superiority while the doctrine runs.
    /// </summary>
    public const double DoctrineSuperiority = 0.5;

    /// <summary>
    /// The keys of the mod's sacrifices begin with it.
    /// </summary>
    public const string Prefix = "humanwave.doctrine";

    public override double Superiority(in GroupSuperiorityQuery q) =>
        RunsFor(q) ? Math.Max(DoctrineSuperiority, base.Superiority(q)) : base.Superiority(q);

    /// <summary>
    /// One of the doctrines runs for the query's player.
    /// </summary>
    public static bool RunsFor(in GroupSuperiorityQuery q)
    {
        if (q.Sacrifices is not { } sacrifices) return false;
        foreach (var s in sacrifices.RunningOf(q.Player))
            if (s.Definition.Key.StartsWith(Prefix, StringComparison.Ordinal)) return true;
        return false;
    }
}
