using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The stacking of core.game's overridable base classes (<see cref="StackedPiece{TSelf, TContract}"/>), on a base class built
/// the way they are: its steps go to the piece below, the base game's code at the bottom calls its steps on the top, so every
/// piece's override takes part, and <c>base</c> goes one piece down.
/// </summary>
public sealed class StackedPieceTests
{
    public interface IGreeter
    {
        string Greet(string name);
    }

    // the "base game": Greet = Salute + " " + Name, each a step
    public class Greeter : StackedPiece<Greeter, IGreeter>, IGreeter
    {
        public Greeter() { }

        protected Greeter(IGreeter below) : base(below) { }

        public virtual string Greet(string name) => Below?.Greet(name) ?? Top.Salute() + " " + Top.Name(name);

        protected virtual string Salute() => Lower?.Salute() ?? "Hello";

        protected virtual string Name(string name) => Lower?.Name(name) ?? name;
    }

    // a mod over it: louder names
    public sealed class Loud(IGreeter below) : Greeter(below)
    {
        protected override string Name(string name) => base.Name(name).ToUpperInvariant();
    }

    // a second mod over the first: its own salute, and the name with a title over whatever the mods below make of it
    public sealed class Formal(IGreeter below) : Greeter(below)
    {
        protected override string Salute() => "Good day";

        protected override string Name(string name) => "Sir " + base.Name(name);
    }

    // a plain wrapper of the contract: no steps, only the whole answer
    public sealed class Exclaim(IGreeter below) : IGreeter
    {
        public string Greet(string name) => below.Greet(name) + "!";
    }

    // a mod that replaces the name: nothing below it
    public sealed class Replacing : Greeter
    {
        protected override string Salute() => "Hi";
    }

    [Fact]
    public void EveryPiecesStepsTakePartAndBaseGoesOneDown()
    {
        IGreeter game = new Greeter();
        Assert.Equal("Hello ada", game.Greet("ada"));
        IGreeter loud = new Loud(game);
        Assert.Equal("Hello ADA", loud.Greet("ada"));
        IGreeter formal = new Formal(loud);
        // the base game's code runs at the bottom, with the top's salute and the name through both mods
        Assert.Equal("Good day Sir ADA", formal.Greet("ada"));
        // a plain wrapper over the stack sees its whole answer
        Assert.Equal("Good day Sir ADA!", new Exclaim(formal).Greet("ada"));
        // a stepped piece over a plain wrapper reaches only the contract's member below it
        Assert.Equal("Good day Sir ADA!", new Loud(new Exclaim(formal)).Greet("ada"));
        Assert.Equal("Hi bob", new Replacing().Greet("bob"));
    }
}
