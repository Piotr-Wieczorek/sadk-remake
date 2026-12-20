using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Sadk.Tests.Settings;

/// <summary>
/// The one settings value codec (<see cref="SettingValue"/>): the settings file's settings (<see cref="SettingInfo"/>) and the
/// mods' settings (<see cref="ModSettings"/>) parse, write and range-check a value alike: trimmed text, finite numbers only,
/// enums by name, the limits in the value's own precision.
/// </summary>
public sealed class SettingValueTests
{
    public enum Mode { Off, Planar, Screen }

    [SettingsSection("Test", "!test")]
    sealed class TestSection : SettingsSection
    {
        [Setting("f", Min = 0.1, Max = 2)] public float F { get; set; } = 1;
        [Setting("d")] public double D { get; set; } = 1;
        [Setting("i", Min = -3, Max = 3)] public int I { get; set; }
        [Setting("m")] public Mode M { get; set; } = Mode.Planar;
        [Setting("s")] public string S { get; set; } = "";
    }

    [SettingsSection("Listed", "!listed")]
    sealed class ListedSection : SettingsSection
    {
        [Setting("only", Choices = new[] { 0, 30, 60 })] public int Only { get; set; }
        [Setting("offered", Min = 0, Max = 300, Choices = new[] { 0, 75, 100 })] public int Offered { get; set; } = 100;
    }

    /// <summary>
    /// An engine setting is described as a mod's (<see cref="SettingDescriptor"/>): owned by the engine, a user setting named after
    /// its section's type and property; its listed numbers are offered, and without a range they are its only valid values.
    /// </summary>
    [Fact]
    public void AnEngineSettingHasTheOneDescriptor()
    {
        var schema = SettingsSchema.Of<ListedSection>();
        var only = schema.Find(nameof(ListedSection.Only))!.Descriptor;
        Assert.Equal(("engine", "ListedSection.Only", SettingScope.User, "!listed.only"), (only.Owner, only.Name, only.Scope, only.TextKey));
        Assert.Equal(new[] { "0", "30", "60" }, only.Choices);
        Assert.Equal("not one of 0, 30, 60", only.Check(45));
        Assert.Null(only.Check(30));
        var offered = schema.Find(nameof(ListedSection.Offered))!.Descriptor;
        Assert.Null(offered.Choices);
        Assert.Equal(new[] { 0.0, 75, 100 }, offered.Offered);
        Assert.Null(offered.Check(45));
        Assert.NotNull(offered.Check(400));
        Assert.Equal((object)100, offered.Default);
    }

    static ModSettings Mods()
    {
        var m = new ModSettings();
        m.Float("mod.f", 1, 0.1f, 2, SettingScope.User);
        m.Double("mod.d", 1, SettingScope.User);
        m.Int("mod.i", 0, -3, 3, SettingScope.User);
        m.Enum("mod.m", Mode.Planar, SettingScope.User);
        m.String("mod.s", "", SettingScope.User);
        return m;
    }

    // what both readers make of one text: the parsed value, or null when it is refused (unparsed or out of range)
    static (object? Info, object? Mod) Both(string name, string text)
    {
        var info = SettingsSchema.Of<TestSection>().Settings.Single(s => s.Attribute == name);
        object? fromInfo = info.TryParse(text, out var v) && info.Check(v) is null ? v : null;
        var decl = Mods().Find("mod." + name)!;
        object? fromMod = decl.Parse(text) is { } w && decl.Accepts(w) ? w : null;
        return (fromInfo, fromMod);
    }

    [Theory]
    [InlineData("f", "NaN")]
    [InlineData("f", "Infinity")]
    [InlineData("f", "-Infinity")]
    [InlineData("d", "NaN")]
    [InlineData("d", "Infinity")]
    [InlineData("d", "-Infinity")]
    [InlineData("d", "1e400")]
    [InlineData("f", "2.5")]
    [InlineData("f", "0.05")]
    [InlineData("i", "4")]
    [InlineData("i", "-4")]
    [InlineData("i", "1.5")]
    [InlineData("m", "1")]
    [InlineData("m", "-1")]
    [InlineData("m", "Nowhere")]
    [InlineData("m", "")]
    public void BothRefuse(string name, string text) => Assert.Equal((null, null), Both(name, text));

    [Theory]
    [InlineData("f", " 0.5 ", 0.5f)]
    [InlineData("f", "0.1", 0.1f)]
    [InlineData("f", "2", 2f)]
    [InlineData("d", "\t1e300\n", 1e300)]
    [InlineData("i", " -3", -3)]
    [InlineData("m", " screen ", Mode.Screen)]
    [InlineData("m", "PLANAR", Mode.Planar)]
    [InlineData("s", "  a b  ", "a b")]
    public void BothAccept(string name, string text, object expected) => Assert.Equal((expected, expected), Both(name, text));

    [Fact]
    public void FormatRoundTrips()
    {
        foreach (var value in new object[] { true, false, 0.1f, 1e-7f, 1e300, -3, Mode.Screen, "text" })
        {
            var text = SettingValue.Format(value);
            Assert.True(SettingValue.TryParse(value.GetType(), text, out var back), text);
            Assert.Equal(value, back);
        }
        Assert.Equal("true", SettingValue.Format(true));
        Assert.Equal("Screen", SettingValue.Format(Mode.Screen));
        Assert.Equal("0.1", SettingValue.Format(0.1f));
    }

    [Fact]
    public void ModSettingsRefuseNonFiniteAndOutOfRangeValues()
    {
        var m = Mods();
        Assert.Throws<ArgumentException>(() => m.Set("mod.f", float.NaN));
        Assert.Throws<ArgumentException>(() => m.Set("mod.d", double.PositiveInfinity));
        Assert.Throws<ArgumentException>(() => m.Set("mod.i", 4));
        Assert.Throws<ArgumentException>(() => m.Set("mod.m", (Mode)7));
        Assert.Throws<ArgumentException>(() => m.Float("mod.g", 3, 0, 2, SettingScope.User));
        m.SetValues(new[] { ("mod.f", "NaN"), ("mod.d", " 2.5 "), ("mod.i", "9"), ("mod.m", " screen") });
        Assert.Equal(1f, m.Get<float>("mod.f"));
        Assert.Equal(2.5, m.Get<double>("mod.d"));
        Assert.Equal(0, m.Get<int>("mod.i"));
        Assert.Equal(Mode.Screen, m.Get<Mode>("mod.m"));
    }

    [Fact]
    public void AnEnumModSettingIsAChoiceOfItsNames()
    {
        var d = Mods().Find("mod.m")!;
        Assert.Equal(new[] { "Off", "Planar", "Screen" }, d.Choices);
        Assert.Equal(Mode.Screen, d.ChoiceValue(2));
        Assert.Equal(1, d.ChoiceIndex(Mode.Planar));
        Assert.Equal(1.0, Mods().Find("mod.d")!.FromNumber(1.0));
        Assert.Equal(2, Mods().Find("mod.i")!.FromNumber(1.6));
    }
}
