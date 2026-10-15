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
/// </summary>
public abstract class SettingsSection
{
    /// <summary>
    /// Raised by <see cref="NotifyChanged"/>.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Applies changed values where they are used and has them saved.
    /// </summary>
    public void NotifyChanged() => Changed?.Invoke();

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
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SettingsSectionAttribute : Attribute
{
    /// <param name="element">the section's element under the file's root</param>
    /// <param name="textPrefix">the prefix of its text keys (<c>!engine.graphics</c>)</param>
    public SettingsSectionAttribute(string element, string textPrefix)
    {
        Element = element;
        TextPrefix = textPrefix;
    }

    public string Element { get; }
    public string TextPrefix { get; }
}

/// <summary>
/// A property of a <see cref="SettingsSection"/> kept in the settings file: as the attribute <c>attribute</c> of the child
/// element <c>element</c> of the section's element, or of the section's element itself. Its type is <c>bool</c>, <c>int</c>,
/// <c>float</c>, <c>double</c>, <c>string</c> or an enum (written by name).
/// </summary>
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

    /// <summary>
    /// The tab of the options screen it shows on (empty: the section's first).
    /// </summary>
    public string Tab { get; set; } = "";
}
