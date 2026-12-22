using System.Xml.Linq;

namespace Sadk.Engine.Settings;

/// <summary>
/// One section of the game's settings file (<c>settings.xml</c>, <see cref="GameFolderSettings"/>): a class whose public
/// properties marked <see cref="SettingAttribute"/> are kept under one element of the file. The values a new object
/// starts with are the defaults; a value the file does not have keeps its default, one the file has wrong is reported
/// and keeps it too (<see cref="SettingsSchema.Read"/>).
/// <code><![CDATA[
/// [SettingsSection("Window", "!engine.window")]
/// public sealed class WindowSettings : SettingsSection
/// {
///     [Setting("mode")] public WindowMode Mode { get; set; } = WindowMode.Windowed;
///     [Setting("maxFps", Min = 0, Max = 1000, Choices = new[] { 0, 30, 60 })] public int MaxFps { get; set; }
/// }
/// ]]></code>
/// <para>
/// Whoever changes a value calls <see cref="NotifyChanged"/>: the code that applies the section follows, and the game
/// writes the file shortly after.
/// </para>
/// <para>
/// The file keeps the settings the player chose and nothing else (docs/remake/mod-api.md M10, the maintainer's decision of
/// 2026-12-21): a setting is chosen (<see cref="IsChosen"/>) when the file had a valid value for it, when a control set it
/// (<see cref="SettingInfo.Set"/>, a graphics preset included), when code that sets its property marked it
/// (<see cref="Choose"/>), or when it differs from its default as the file is written. A chosen setting is written even when it
/// equals today's default; an untouched one is not, so a default a later version changes reaches it. Putting a setting back
/// (<see cref="SettingInfo.Reset"/>, <see cref="SettingsSchema.Reset"/>) makes it untouched again.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public abstract class SettingsSection
{
    // the properties whose values the player chose (IsChosen)
    readonly HashSet<string> chosen = new(StringComparer.Ordinal);

    /// <summary>
    /// Raised by <see cref="NotifyChanged"/>.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Applies changed values where they are used and has them saved.
    /// </summary>
    public void NotifyChanged() => Changed?.Invoke();

    /// <summary>
    /// Whether the setting of a property (its name, <c>Shadows</c>) is chosen, so the file keeps its value; false for an
    /// untouched setting, which follows its default.
    /// </summary>
    public bool IsChosen(string property) => chosen.Contains(property);

    /// <summary>
    /// Marks the setting of a property as the player's choice, for code that sets the property itself on a player's choice
    /// (the window's size from a list): the file keeps its value even when it equals today's default.
    /// </summary>
    public void Choose(string property) => chosen.Add(property);

    // a setting made untouched again (SettingInfo.Reset)
    internal void Unchoose(string property) => chosen.Remove(property);

    /// <summary>
    /// Reads what the section keeps in its element beyond its declared settings (lists, such as the key bindings), after
    /// the settings are read; <c>element</c> is null when the file has none. What the element has wrong goes into
    /// <c>problems</c>, one line each.
    /// </summary>
    protected internal virtual void ReadElement(XElement? element, ICollection<string> problems) { }

    /// <summary>
    /// Writes what <see cref="ReadElement"/> reads into the section's element, after the declared settings, keeping what
    /// else the element has.
    /// </summary>
    protected internal virtual void WriteElement(XElement element) { }
}

/// <summary>
/// The element a <see cref="SettingsSection"/> is kept under in the settings file, and the prefix of its text keys: a
/// setting's label is <c>&lt;prefix&gt;.&lt;element&gt;.&lt;attribute&gt;</c> (<c>&lt;prefix&gt;.&lt;attribute&gt;</c> for one on the
/// section's own element), the heading of an element's group <c>&lt;prefix&gt;.&lt;element&gt;</c>, an enum value
/// <c>&lt;prefix&gt;.&lt;enum type&gt;.&lt;value&gt;</c>, a listed number <c>&lt;label key&gt;.&lt;number&gt;</c> when a table has it, a
/// hint <c>&lt;label key&gt;.tip</c> when a table has it.
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SettingsSectionAttribute : Attribute
{
    /// <param name="element">the section's element: under the file's root for the engine's, under its owner's
    /// <c>&lt;Mod id&gt;</c> element for a mod's (<see cref="GameFolderSettings"/>)</param>
    /// <param name="textPrefix">the prefix of its text keys (<c>!engine.graphics</c>); a mod's section is titled by it in the
    /// options</param>
    public SettingsSectionAttribute(string element, string textPrefix)
    {
        Element = element;
        TextPrefix = textPrefix;
    }

    public string Element { get; }
    public string TextPrefix { get; }

    /// <summary>
    /// The options tab a section of a mod stands on (<c>display</c>, <c>graphics</c>, <c>audio</c>, <c>keys</c>, <c>game</c>,
    /// or any mod's), as a group of all its settings in their order; null, or a tab no one adds, puts it on its owner's own tab
    /// (<see cref="OptionsRegistry.AddSections"/>). The engine places its own sections itself.
    /// </summary>
    public string? Tab { get; set; }
}

/// <summary>
/// A property of a <see cref="SettingsSection"/> kept in the settings file: as the attribute <c>attribute</c> of the child
/// element <c>element</c> of the section's element, or of the section's element itself. Its type is <c>bool</c>, <c>int</c>,
/// <c>float</c>, <c>double</c>, <c>string</c> or an enum (written by name).
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class SettingAttribute : Attribute
{
    /// <summary>
    /// A setting on the section's own element.
    /// </summary>
    public SettingAttribute(string attribute) : this("", attribute) { }

    /// <summary>
    /// A setting on a child element of the section's element.
    /// </summary>
    public SettingAttribute(string element, string attribute)
    {
        Element = element;
        Attribute = attribute;
    }

    /// <summary>
    /// The child element (empty: the section's own element); settings of one element form a group.
    /// </summary>
    public string Element { get; }

    public string Attribute { get; }

    /// <summary>
    /// The smallest valid number (NaN: no limit).
    /// </summary>
    public double Min { get; set; } = double.NaN;

    /// <summary>
    /// The largest valid number (NaN: no limit).
    /// </summary>
    public double Max { get; set; } = double.NaN;

    /// <summary>
    /// The step a slider of the options screen moves in (NaN: 1 for integers, a hundredth of the range otherwise).
    /// </summary>
    public double Step { get; set; } = double.NaN;

    /// <summary>
    /// The numbers the options screen offers; without <see cref="Min"/> and <see cref="Max"/> also the only valid ones.
    /// </summary>
    public int[]? Choices { get; set; }
}
