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
/// A mod's rule over the one registered under its name before it (core.game's, or a mod's): it keeps that one and asks it.
/// </summary>
[PlacementRule("placement.nearWater")]
public sealed class WrappedNearWater(IPlacementRule below) : IPlacementRule
{
    public IPlacementRule Below { get; } = below;

    public bool Allows(in PlacementSite site) => Below.Allows(site);
}

/// <summary>
/// A second mod's rule over the first's.
/// </summary>
[PlacementRule("placement.nearWater")]
public sealed class WrappedAgainNearWater(IPlacementRule below) : IPlacementRule
{
    public IPlacementRule Below { get; } = below;

    public bool Allows(in PlacementSite site) => Below.Allows(site);
}

/// <summary>
/// Wraps a name nothing is registered under.
/// </summary>
[PlacementRule("test.nothingBelow")]
public sealed class WrapsNothing(IPlacementRule below) : IPlacementRule
{
    public bool Allows(in PlacementSite site) => below.Allows(site);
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

/// <summary>
/// A piece with both constructors (the one slot core's two-constructor rule): it wraps the one registered under its name
/// before it when there is one, else it replaces (and allows everything).
/// </summary>
[PlacementRule("test.bothWays")]
public sealed class BothWaysPlacement : IPlacementRule
{
    public BothWaysPlacement() { }

    public BothWaysPlacement(IPlacementRule below) => Below = below;

    public IPlacementRule? Below { get; }

    public bool Allows(in PlacementSite site) => Below?.Allows(site) ?? true;
}

/// <summary>
/// A piece that only replaces, under <c>test.bothWays</c>, to stand below <see cref="BothWaysPlacement"/>.
/// </summary>
[PlacementRule("test.bothWays")]
public sealed class NothingAllowedPlacement : IPlacementRule
{
    public bool Allows(in PlacementSite site) => false;
}
