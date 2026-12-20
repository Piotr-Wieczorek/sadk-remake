using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's <c>production.mustEat</c> over core.game's: a mine works without eating (it still asks for its food while its
/// owner's mines need food).
/// </summary>
[SlotImplementation]
public sealed class MinersFast(IMustEatRule below) : MustEatLayer(below)
{
    public override bool MustEat(in MustEatQuery q) => false;
}
