using System.Xml.Linq;
using Core.Game.Rendering;
using Core.Game.Rendering.Options;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Settings;

/// <summary>
/// The settings sections as a registry (<see cref="SettingsSections"/>, the engine's own registered in
/// <see cref="EngineOptions.Sections"/>), the options' typed items and their control kinds (<see cref="OptionsControlKinds"/>,
/// a mod's kind registered before the base kinds), and the tabs and unlisted settings declared by attribute.
/// </summary>
public sealed class OptionsKindsTests
{
    [SettingsSection("Test", "!test")]
    public sealed class TestSection : SettingsSection
    {
        [Setting("level", Min = 0, Max = 10)] public int Level { get; set; } = 3;
        [Setting("note")] public string Note { get; set; } = "";
    }

    [Fact]
    public void TheEnginesSectionsAreRegisteredInTheirOrderWithTheirPrefixes()
    {
        var entries = EngineOptions.Sections.Entries;
        Assert.Equal(new[] { "RenderSettings", "WindowSettings", "AudioSettings", "InterfaceSettings", "NetworkSettings", "UpdateSettings" },
            entries.Select(e => e.Name));
        Assert.Equal(new[] { "gfx", "win", "aud", "ifc", "net", "upd" }, entries.Select(e => e.ControlPrefix));
        Assert.All(entries, e => Assert.Equal(OptionsRegistry.Engine, e.Owner));
        Assert.Same(RenderSettings.Current, EngineOptions.CurrentOf(typeof(RenderSettings)));
        Assert.Equal(nameof(RenderSettings.Shadows), EngineOptions.SettingOf(EngineOptions.Item<RenderSettings>(nameof(RenderSettings.Shadows)))!.Value.Setting.Name);
        Assert.Null(EngineOptions.SettingOf("TestSection.Level"));
    }

    [Fact]
    public void ARegisteredSectionIsFoundByItsItems()
    {
        var sections = new SettingsSections();
        var section = new TestSection();
        var entry = sections.Register(section, "testmod", "tst");
        Assert.Equal("testmod", entry.Owner);
        Assert.Same(section, sections.Of(typeof(TestSection))!.Section);
        // a mod's section is named by its owner's key, not by its type's name
        Assert.Equal($"testmod/{entry.Schema.Element}", entry.Key);
        var (found, setting) = sections.SettingOf(entry.Item(nameof(TestSection.Level)))!.Value;
        Assert.Same(entry, found);
        Assert.Equal(3, setting.Get(section));
        Assert.Null(sections.SettingOf(SettingsSections.Item(typeof(TestSection), nameof(TestSection.Level))));
        Assert.Null(sections.SettingOf(entry.Item("Missing")));
        Assert.Throws<InvalidOperationException>(() => sections.Register(new TestSection()));
    }

    static SettingDescriptor Mod(object @default, IReadOnlyList<string>? choices = null, double min = double.NaN, double max = double.NaN) =>
        new("testmod", "testmod.value", SettingScope.User, @default, "A value", choices, min, max) { TextKey = "!testmod.value" };

    static string ControlType(XElement e) => (string)e.Attribute("controltype")!;

    [Fact]
    public void TheBaseKindsShowAnItemByWhatItIs()
    {
        static OptionsItem Of(SettingDescriptor d) => OptionsItem.OfMod(d, _ => false);
        // a switch, a list of choices, a range, a free text: a mod's setting has a control whatever it is
        var on = OptionsLayout.Element(Of(Mod(true)))!;
        Assert.Equal("modtestmod_value", on.Name.LocalName);
        Assert.Equal("comboboxnew", ControlType(on));
        Assert.Equal("!Off", (string?)on.Attribute("string0"));
        var list = OptionsLayout.Element(Of(Mod("b", new[] { "a", "b" })))!;
        Assert.Equal("comboboxnew", ControlType(list));
        Assert.Equal("a", (string?)list.Attribute("string0"));
        Assert.Equal("slider2", ControlType(OptionsLayout.Element(Of(Mod(4, min: 0, max: 9)))!));
        Assert.Equal("editex", ControlType(OptionsLayout.Element(Of(Mod("text")))!));
        // the label: the description without a text
        Assert.Equal("A value", Of(Mod(true)).Label);
        // an engine section's: a range is a slider, a text without a kind is not shown
        var sections = new SettingsSections();
        var entry = sections.Register(new TestSection(), "testmod", "tst");
        var level = OptionsItem.OfEngine(entry, entry.Schema.Find(nameof(TestSection.Level))!, _ => false);
        Assert.Equal("tstLevel", level.ControlName);
        Assert.Equal("slider2", ControlType(OptionsLayout.Element(level)!));
        Assert.Null(OptionsLayout.Element(OptionsItem.OfEngine(entry, entry.Schema.Find(nameof(TestSection.Note))!, _ => false)));
    }

    sealed class StarsControl : OptionsControlKind
    {
        public override bool Shows(OptionsItem item) => item.Descriptor.Name == "testmod.value";

        public override XElement Element(OptionsItem item) => new(item.ControlName, new XAttribute("controltype", "stars"));

        public override Action? Bind(Control control, OptionsItem item, OptionsValue value) => null;
    }

    [Fact]
    public void AModsControlKindIsTriedBeforeTheBaseKinds()
    {
        var item = OptionsItem.OfMod(Mod(4, min: 0, max: 9), _ => false);
        using (TestRegistrar.To.Register(OptionsControlKinds.Registry, "testmod.stars", new StarsControl()))
        {
            Assert.IsType<StarsControl>(OptionsControlKinds.Of(item));
            Assert.Equal("stars", ControlType(OptionsLayout.Element(item)!));
            // another setting still has its base kind
            Assert.Equal("comboboxnew", ControlType(OptionsLayout.Element(OptionsItem.OfMod(Mod(true) with { Name = "testmod.other" }, _ => false))!));
        }
        Assert.Equal("slider2", ControlType(OptionsLayout.Element(item)!));
    }

    [OptionsTab("testmod.tab", Title = "!testmod.tab")]
    [OptionsSection("place", Title = "Place", Tab = "testmod.tab")]
    [UserSetting("testmod.shown", Default = true, Section = "place", Order = 1)]
    [UserSetting("testmod.kept", Default = "", Unlisted = true, Order = 2)]
    [UserSetting("testmod.after", Default = 1, Section = "place", Order = 3)]
    static class TabSettings;

    [Fact]
    public void ATabAndAnUnlistedSettingAreDeclaredByAttribute()
    {
        var s = new ModSettings();
        s.SetTitle("testmod", "Test mod");
        s.DeclareMod("testmod", new[] { typeof(TabSettings) });
        var tab = Assert.Single(s.Tabs);
        Assert.Equal(("testmod.tab", "testmod", "!testmod.tab"), (tab.Id, tab.ModId, tab.TitleKey));
        var section = Assert.Single(s.Sections);
        Assert.Equal("testmod.tab", section.Tab);
        // the unlisted setting is declared but stands in no section; the one after it in its own again
        Assert.Equal(new[] { "testmod.shown", "testmod.after" }, section.Settings);
        Assert.NotNull(s.Find("testmod.kept"));
        Assert.Equal(new[] { "testmod.shown", "testmod.kept", "testmod.after" }, s.Declarations.Select(d => d.Name));
    }

    [Fact]
    public void CoreGamesChoiceSettingsListTheirEnumsNames()
    {
        // the attributes name the choices as text (an attribute cannot ask the enum): they are the enum's names in its order
        var s = new ModSettings();
        CoreGameSettings.DeclareAll(s);
        Assert.Equal(Enum.GetNames<MatchCameraStyle>(), s.Find(CoreGameSettings.CameraStyle)!.Choices);
        Assert.Equal(Enum.GetNames<MatchCameraZoom>(), s.Find(CoreGameSettings.ZoomName)!.Choices);
        Assert.Equal(Enum.GetNames<PauseBar>(), s.Find(CoreGameSettings.PauseBarName)!.Choices);
        Assert.Equal(Enum.GetNames<MapWeather>(), s.Find(CoreGameSettings.WeatherName)!.Choices);
    }
}
