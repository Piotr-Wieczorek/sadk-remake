using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace OldNames;

/// <summary>
/// Old names: a test mod written with the slots' deprecated attribute names, on the engine alone. It declares a rule of its
/// own (<c>[GameRule]</c>) with an implementation and a layer (<c>[Rule]</c>), a piece registry of its own
/// (<c>[NamedContract]</c>) with a piece (<c>[Named]</c>), a piece of its registry in the new spelling beside it, and a
/// placement rule under the engine's registry by its derived attribute (<c>[PlacementRule]</c>). The tests load it as "a mod
/// built for 0.3": it loads and runs, and the mod set names it among the mods that use deprecated names.
/// </summary>
public sealed class OldNamesMod : IMod
{
    public void OnLoad(ModContext ctx) { }
}

[GameRule("oldnames.answer")]
public interface IOldAnswerRule
{
    int Answer();
}

[Rule]
public sealed class OldAnswer : IOldAnswerRule
{
    public int Answer() => 21;
}

/// <summary>
/// A layer over <see cref="OldAnswer"/>: twice the answer below.
/// </summary>
[Rule]
public sealed class OldAnswerTwice(IOldAnswerRule below) : IOldAnswerRule
{
    public int Answer() => 2 * below.Answer();
}

[NamedContract("oldnames.greeting")]
public interface IGreeting
{
    string Text { get; }
}

[Named("oldnames.hello")]
public sealed class Hello : IGreeting
{
    public string Text => "hello";
}

/// <summary>
/// A piece of the old-named registry in the new spelling: the two spellings meet in one registry.
/// </summary>
[SlotImplementation("oldnames.goodDay")]
public sealed class GoodDay : IGreeting
{
    public string Text => "good day";
}

[PlacementRule("oldnames.anywhere")]
public sealed class Anywhere : IPlacementRule
{
    public bool Allows(in PlacementSite site) => true;
}
