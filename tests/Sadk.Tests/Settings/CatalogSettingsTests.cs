using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Settings;

/// <summary>
/// A simulation catalog declares the attribute settings of the code it is built from (docs/remake/mods.md §6.2;
/// <see cref="SimulationCatalog.Build"/>) by the mod set's path (<see cref="ModSettings.DeclareMod(string, IEnumerable{Type}, IEnumerable{ISettingsStage})"/>):
/// a catalog built without a mod set's settings (the tests, the tools) takes them at their defaults, one built with them finds
/// them declared and declares nothing twice, and a setting declared twice is an error of its source. A setting at its default
/// leaves the match as it was.
/// </summary>
public sealed class CatalogSettingsTests
{
    const string Share = "declared.share";

    static SimulationSource Source(params Type[] types) => SimulationSource.Of("declared", types);

    static MatchSetup Setup(params (int Slot, string Value)[] shares)
    {
        var slots = MatchSetup.DefaultSlots.ToArray();
        foreach (var (slot, value) in shares) slots[slot] = slots[slot].WithValue(Share, value);
        return new MatchSetup { Players = new[] { 0, 1 }, Slots = slots };
    }

    [Fact]
    public void ACatalogWithoutAModSetsSettingsTakesItsSourcesSettingsAtTheirDefaults()
    {
        var catalog = SimKit.Build(new[] { Source(typeof(DeclaredSum)) });
        Assert.Empty(catalog.Diagnostics.Errors);
        var world = new World(catalog, Setup(), new WorldInputs());
        Assert.Empty(world.BuildWarnings);
        var sum = world.System<DeclaredSum>();
        Assert.Equal((3, 2), (sum.Depth, sum.Weight));
        Assert.All(sum.Share, v => Assert.Equal(10, v));
        // the slot setting is declared, so a set-up's value is taken
        var valued = new World(catalog, Setup((1, "40")), new WorldInputs());
        Assert.Empty(valued.BuildWarnings);
        Assert.Equal(40, valued.System<DeclaredSum>().Share[1]);
        Assert.Equal(new[] { (1, Share, "40") }, valued.Identity.SlotSettings);
    }

    [Fact]
    public void AModSetsSettingsHoldTheSameDeclarationAndTheMatchIsTheSame()
    {
        var settings = new ModSettings();
        settings.DeclareMod("declared", new[] { typeof(DeclaredSum) });
        int declared = settings.Declarations.Count;
        var catalog = SimKit.Build(new[] { Source(typeof(DeclaredSum)) }, settings);
        Assert.Empty(catalog.Diagnostics.Errors);
        Assert.Equal(declared, settings.Declarations.Count);
        Assert.Equal(new[] { "declared.depth", "declared.share", "declared.weight" }, settings.Declarations.Select(d => d.Name).Order());

        // a catalog that declared them itself makes the same match: at the defaults and with a value
        var alone = SimKit.Build(new[] { Source(typeof(DeclaredSum)) });
        foreach (var setup in new[] { Setup(), Setup((1, "40")) })
        {
            var a = new World(catalog, setup, new WorldInputs());
            var b = new World(alone, setup, new WorldInputs());
            Assert.Equal(Bytes(a.Identity), Bytes(b.Identity));
            Assert.Equal(a.ComputeStateHash(), b.ComputeStateHash());
        }
        // a slot at its default records nothing: the identity of a set-up that names the default is the plain one
        var plain = new World(alone, Setup(), new WorldInputs());
        var named = new World(alone, Setup((1, "10")), new WorldInputs());
        Assert.Null(plain.Identity.SlotSettings);
        Assert.Equal(Bytes(plain.Identity), Bytes(named.Identity));
        Assert.Equal(plain.ComputeStateHash(), named.ComputeStateHash());
    }

    [Fact]
    public void ASettingDeclaredTwiceIsAnErrorOfItsSource()
    {
        var catalog = SimKit.Build(new[] { Source(typeof(DeclaredSum), typeof(DeclaredAgain)) });
        Assert.Contains(catalog.Diagnostics.Errors, e => e.Message.Contains("declared.share declared twice"));

        // against the mod set's declaration from another class: the same
        var settings = new ModSettings();
        settings.DeclareMod("declared", new[] { typeof(DeclaredSum) });
        var against = SimKit.Build(new[] { Source(typeof(DeclaredAgain)) }, settings);
        Assert.Contains(against.Diagnostics.Errors, e => e.Message.Contains("declared.share declared twice"));
    }

    static byte[] Bytes(MatchIdentity identity)
    {
        var w = new SimBinaryWriter();
        identity.Write(w);
        return w.ToArray();
    }
}
