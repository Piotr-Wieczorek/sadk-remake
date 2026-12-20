using Core.Game.Sacrifices;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A mod's sacrifice modifier (SacrificeModifierKindTests), as a mod of owner "test" brings it.

/// <summary>
/// A mod's modifier with the original's percent combiner (the stronger of two running ones, divided by an enemy's).
/// </summary>
[SlotImplementation(Name)]
public sealed class TestSuperiority : RaisedPercentModifier
{
    public const string Name = "test.superiority";

    public override int Id => 15;
}

/// <summary>
/// The carrier speed effect over the base game's, which sets the mod's modifier to the same value as well.
/// </summary>
[SlotImplementation("sacrifice.carrierSpeed")]
public sealed class CarrierSpeedAndSuperiority(ISacrificeEffect below) : NamedSacrificeEffect(below)
{
    public override void Modify(in SacrificeModifierContext c)
    {
        base.Modify(c);
        c.Table.Apply(c.Table.Kinds!.Named(TestSuperiority.Name)!, c);
    }
}
