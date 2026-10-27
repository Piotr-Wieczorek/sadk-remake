using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Placement rules for the placement rules' tests (PlacementRuleTests), most of them broken on purpose: apart from
// Sadk.Tests, whose assembly is a built-in test mod's simulation code, where every [PlacementRule] would join the catalog.

/// <summary>
/// A mod's replacement of core.game's rule under its name: every site is near water.
/// </summary>
[PlacementRule("placement.nearWater")]
public sealed class EverywhereNearWater : IPlacementRule
{
    public bool Allows(in PlacementSite site) => true;
}

/// <summary>
/// Not a placement rule: it implements no named contract.
/// </summary>
[PlacementRule("test.loose")]
public sealed class LooseRule;

/// <summary>
/// Not concrete.
/// </summary>
[PlacementRule("test.abstract")]
public abstract class AbstractRule : IPlacementRule
{
    public abstract bool Allows(in PlacementSite site);
}

/// <summary>
/// No constructor without parameters.
/// </summary>
[PlacementRule("test.argument")]
public sealed class RuleWithArgument(int distance) : IPlacementRule
{
    public bool Allows(in PlacementSite site) => distance > 0;
}

/// <summary>
/// No name.
/// </summary>
[PlacementRule("")]
public sealed class NamelessRule : IPlacementRule
{
    public bool Allows(in PlacementSite site) => true;
}

/// <summary>
/// The first of two classes of one mod under one name.
/// </summary>
[PlacementRule("test.twice")]
public sealed class TwiceRuleA : IPlacementRule
{
    public bool Allows(in PlacementSite site) => true;
}

/// <summary>
/// The second of two classes of one mod under one name.
/// </summary>
[PlacementRule("test.twice")]
public sealed class TwiceRuleB : IPlacementRule
{
    public bool Allows(in PlacementSite site) => false;
}
