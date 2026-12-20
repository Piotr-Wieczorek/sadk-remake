using Core.Game.Village.Kernels;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A mod's building buff (BuildingBuffKindTests), as a mod of owner "test" brings it.

/// <summary>
/// A mod's buff: a store shows its effect while its owner is in peace time.
/// </summary>
[SlotImplementation(Name)]
public sealed class PeacefulStoreBuff : BuildingBuffKind
{
    public const string Name = "test.peacefulStore";

    public override int Id => 6;

    public override string Effect => "test.calm";

    public override bool? Runs(BuildingDef def, IWorkBehaviour work, in BuffInputs at) =>
        def.Depot ? at.Flag(at.Modifiers.PeaceTime) > 0 : null;
}
