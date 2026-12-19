using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Settings;

/// <summary>
/// A setting declared by the attribute on the code that reads it (docs/remake/mods.md §6.2, mod-api M10): the mod set's settings
/// stage declares it after the mod's own stages, with the attribute's default, bounds, choices, description and section, in the
/// order of the classes and their properties; a system's setting properties take their values when its world makes it.
/// </summary>
public sealed class SettingAttributeTests
{
    public enum Weather { Dry, Wet }

    [OptionsSection("rain", Title = "!rain", Tab = "game")]
    [MatchSetting("rainy", Default = false, Description = "It rains")]
    [UserSetting("drops", Default = 0.5f, Min = 0, Max = 1, Description = "The drops' size", Order = 1)]
    public static class RainSettings;

    [SimSystem("rain.clouds")]
    public sealed class Clouds : SimSystem
    {
        [MatchSetting("clouds", Default = 3, Min = 1, Max = 9, Description = "Clouds")] public int Count { get; set; }
        [MatchSetting("weather", Default = Weather.Wet, Section = "elsewhere")] public Weather Kind { get; set; }
        [StartupSetting("sky", Default = "blue", Choices = new[] { "blue", "grey" })] public string Sky { get; set; } = "";
        [MatchSetting("rainy")] public bool Rainy { get; set; }
    }

    public static class WrongType
    {
        public sealed class Holder
        {
            [MatchSetting("wrong", Default = 2)] public float Value { get; set; }
        }
    }

    static ModSettings Declared(params Type[] types)
    {
        var settings = new ModSettings();
        settings.DeclareMod("rain", types);
        return settings;
    }

    [Fact]
    public void TheAttributeDeclaresWhatAStageWould()
    {
        var s = Declared(typeof(RainSettings), typeof(Clouds));
        var d = s.Declarations.ToDictionary(x => x.Name);
        Assert.Equal(new[] { "rain.clouds", "rain.drops", "rain.rainy", "rain.sky", "rain.weather" }, d.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((SettingScope.Match, (object)3, 1.0, 9.0, "Clouds"), (d["rain.clouds"].Scope, d["rain.clouds"].Default, d["rain.clouds"].Min, d["rain.clouds"].Max, d["rain.clouds"].Description));
        Assert.Equal((SettingScope.User, (object)0.5f), (d["rain.drops"].Scope, d["rain.drops"].Default));
        Assert.Equal(new[] { "Dry", "Wet" }, d["rain.weather"].Choices);
        Assert.Equal(new[] { "blue", "grey" }, d["rain.sky"].Choices);
        Assert.Equal(SettingScope.Startup, d["rain.sky"].Scope);
        // the places: the section the class names, with the settings in the classes' order (Clouds before RainSettings), the
        // class's own before its properties', Order last; the one that names another section stands there
        var rain = s.Sections.Single(x => x.Id == "rain");
        Assert.Equal(("!rain", "game"), (rain.TitleKey, rain.Tab));
        Assert.Equal(new[] { "rain.clouds", "rain.sky", "rain.rainy", "rain.drops" }, rain.Settings);
        Assert.Equal(new[] { "rain.weather" }, s.Sections.Single(x => x.Id == "elsewhere").Settings);
    }

    [Fact]
    public void ADefaultOfAnotherTypeThanItsPropertyIsRefused()
    {
        var e = Assert.Throws<ArgumentException>(() => Declared(typeof(WrongType.Holder)));
        Assert.Contains("WrongType+Holder.Value: the default of the setting wrong is a Int32, the property a Single", e.Message);
    }

    [Fact]
    public void ASystemsSettingPropertiesTakeTheMatchsValues()
    {
        var settings = Declared(typeof(RainSettings), typeof(Clouds));
        settings.SetValues(new[] { ("rain.sky", "grey") });
        var catalog = SimKit.Build(new[] { SimulationSource.Of("rain", typeof(Clouds)) }, settings);
        Assert.Empty(catalog.Diagnostics.Errors);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0 } },
            new WorldInputs { MatchSettings = new[] { ("rain.clouds", "7"), ("rain.rainy", "true") } });
        var clouds = world.System<Clouds>();
        Assert.Equal((7, Weather.Wet, "grey", true), (clouds.Count, clouds.Kind, clouds.Sky, clouds.Rainy));
        var defaults = new World(catalog, new MatchSetup { Players = new[] { 0 } }, new WorldInputs()).System<Clouds>();
        Assert.Equal((3, false), (defaults.Count, defaults.Rainy));
    }
}
