using Core.Game.Sacrifices;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's <c>sacrifice.targets</c> (SacrificeCheckTests): a sacrifice aimed at enemies may be aimed at nobody.
/// </summary>
[SlotImplementation]
public sealed class NoSacrificeTargets(ISacrificeTargetRule below) : SacrificeTargetLayer(below)
{
    public override bool MayTarget(in SacrificeTargetQuery q) =>
        q.Def.Target != Sadk.Engine.Content.SacrificeTarget.Enemies && base.MayTarget(q);
}
