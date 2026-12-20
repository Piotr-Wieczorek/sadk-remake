using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// The soldier kinds of a mod (Simulation/SoldierKindTests), as a mod of owner "pikes" brings them: a kind, its training, and two
// kinds the resolve refuses.

/// <summary>
/// A mod's third kind: pikemen at close quarters, at most three on one enemy, whose group strikes half again as hard as a
/// sword group.
/// </summary>
[SlotImplementation(Name)]
public sealed class Pikemen : SoldierKindBase
{
    public const string Name = "pikes.pikemen";

    public const int Number = 2;

    public override int Id => Number;

    public override int GroupCap => 3;

    public override float StrikeMultiplier(in GroupStrikeQuery query) => base.StrikeMultiplier(query) * 1.5f;
}

/// <summary>
/// The mod's training of its kind: every tenth tick each finished building that wants pikemen and has room gets a pikeman of
/// level 0 at its door (<see cref="Garrisons.SpawnSoldier(Building, int, int)"/>).
/// </summary>
[SimSystem("pikes.training", After = "core.game.military")]
public sealed class PikeTraining : SimSystem
{
    /// <summary>
    /// The pikemen made so far.
    /// </summary>
    [Saved] public int Trained { get; set; }

    public override void Update()
    {
        if (World.Tick % 10 != 0) return;
        var garrisons = World.System<MilitarySystem>().Garrisons;
        foreach (var b in World.System<VillageSystem>().Buildings.ToArray())
            if (b.SoldierKind == Pikemen.Number && b.Finished && b.Military.Garrison.Count < garrisons.WantedGarrison(b)
                && garrisons.SpawnSoldier(b, Pikemen.Number, 0) is not null)
                Trained++;
    }
}

/// <summary>
/// A mod's kind under the bow's number: refused when the kinds are resolved.
/// </summary>
[SlotImplementation("pikes.clash")]
public sealed class ClashingSoldierKind : SoldierKindBase
{
    public override int Id => SoldierKind.Bow;
}

/// <summary>
/// A mod's kind with a gap before its number: refused when the kinds are resolved.
/// </summary>
[SlotImplementation("pikes.gap")]
public sealed class GappedSoldierKind : SoldierKindBase
{
    public override int Id => 3;
}
