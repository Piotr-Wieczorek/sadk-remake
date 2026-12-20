using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Settings;

/// <summary>
/// A component state's setting properties (docs/remake/mods.md §14.2, mod-api M10): a <see cref="ComponentState"/> class of the
/// set's simulation code with <see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/> or
/// <see cref="SlotSettingAttribute"/> properties gets the values on every state its type makes, as a system gets its own when the
/// world makes it; one that names a setting nobody declares is a load error.
/// </summary>
public sealed class ComponentSettingTests
{
    static SimulationCatalog Catalog(ModSettings settings, params Type[] types)
    {
        var catalog = SimKit.Build(new[] { SimulationSource.Of("slots", types) }, settings);
        return catalog;
    }

    [Fact]
    public void AStatesSettingPropertiesTakeTheMatchsValues()
    {
        var settings = new ModSettings();
        settings.DeclareMod("slots", new[] { typeof(SlotHandicap), typeof(TallyState) });
        settings.SetValues(new[] { ("slots.tallyBase", "7") });
        var catalog = Catalog(settings, typeof(TallyType), typeof(TallyState));
        Assert.Empty(catalog.Diagnostics.Errors);
        var slots = MatchSetup.DefaultSlots.ToArray();
        slots[1] = slots[1].WithValue("slots.handicap", "30");
        var world = new World(catalog, new MatchSetup { Players = new[] { 0, 1 }, Slots = slots },
            new WorldInputs { MatchSettings = new[] { ("slots.tallyWeight", "4") } });
        var state = Assert.IsType<TallyState>(world.Components.OfWorld!.Single().State);
        Assert.Equal((7, 4, 30, 100), (state.Base, state.Weight, state.Handicap[1], state.Handicap[0]));
        // a world of the profile's values: the match setting's default, the slots' defaults
        var plain = Assert.IsType<TallyState>(new World(catalog, new MatchSetup { Players = new[] { 0, 1 } }, new WorldInputs()).Components.OfWorld!.Single().State);
        Assert.Equal((7, 2, 100), (plain.Base, plain.Weight, plain.Handicap[1]));
    }

    [Fact]
    public void AStateThatNamesASettingNobodyDeclaresIsALoadError()
    {
        var catalog = Catalog(new ModSettings(), typeof(UndeclaredState));
        Assert.Contains(catalog.Diagnostics.Errors, e => e.Message.Contains("reads slots.nobody, which is no declared match setting"));
    }
}
