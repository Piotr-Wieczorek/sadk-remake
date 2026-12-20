using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The mods' states by name (<see cref="ModState"/>, docs/remake/mods.md §14.2): a state's number is its name's, at or above
/// <see cref="ModStates.First"/>, and the load refuses two mods that declare one name or two names with one number. The
/// load-order proof on a running match is <c>NavyPieceTests.AModsStateLoadsInItUnderEitherLoadOrder</c>.
/// </summary>
public sealed class ModStateTests
{
    /// <summary>
    /// The number is a fixed function of the name: a save holds it, so it may never change. Fleet's docked state, written
    /// down once.
    /// </summary>
    [Fact]
    public void TheNumberIsTheNamesOnEveryMachine()
    {
        var docked = new ModState("fleet.docked");
        Assert.Equal(0x2814F5E5, docked.Id);
        Assert.Equal(docked.Id, ModStates.IdOf("fleet.docked"));
        Assert.True(ModStates.IsModState(docked));
        Assert.False(ModStates.IsModState(0x35));   // the original's last settler state
        int state = docked;
        Assert.True(state == docked);
        Assert.Equal(docked, new ModState("fleet.docked"));
        Assert.NotEqual(docked.Id, ModStates.IdOf("fleet.Docked"));
        Assert.Throws<ArgumentException>(() => ModStates.IdOf(""));
    }

    static class OneMod
    {
        public static readonly ModState Walking = new("test.walking");
    }

    static class OneModAgain
    {
        public static readonly ModState Walking = new("test.walking");
    }

    static class OtherMod
    {
        public static readonly ModState Walking = new("test.walking");
    }

    // two names with one number (found by a search over test.collide.<n>)
    static class Colliding
    {
        public static readonly ModState A = new("test.collide.10858");
        public static readonly ModState B = new("test.collide.290326");
    }

    static string[] Errors(params SimulationSource[] sources) =>
        SimulationCatalog.Build(sources).Diagnostics.Errors.Select(e => e.ToString()).ToArray();

    [Fact]
    public void TheLoadRefusesOneNameInTwoModsAndOneNumberForTwoNames()
    {
        Assert.Equal(ModStates.IdOf("test.collide.10858"), ModStates.IdOf("test.collide.290326"));
        // one mod may name its state in two places
        Assert.Empty(Errors(SimulationSource.Of("one", typeof(OneMod), typeof(OneModAgain))));
        Assert.Contains(Errors(SimulationSource.Of("one", typeof(OneMod)), SimulationSource.Of("other", typeof(OtherMod))),
            e => e.Contains("the mod state test.walking is declared by one too"));
        Assert.Contains(Errors(SimulationSource.Of("one", typeof(Colliding))), e => e.Contains("have the same number"));
    }
}
