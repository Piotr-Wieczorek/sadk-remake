using System.Runtime.CompilerServices;
using System.Globalization;
using System.Reflection;
using System.Xml.Linq;

namespace Sadk.Engine.Settings;

/// <summary>
/// One setting of a section, as <see cref="SettingAttribute"/> declares it.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SettingInfo
{
    internal SettingInfo(string section, PropertyInfo property, SettingAttribute a, object defaultValue, string textPrefix)
    {
        Property = property;
        Element = a.Element;
        Attribute = a.Attribute;
        Min = a.Min;
        Max = a.Max;
        Choices = a.Choices;
        Default = defaultValue;
        TextPrefix = textPrefix;
        TextKey = Element.Length == 0 ? $"{textPrefix}.{Attribute}" : $"{textPrefix}.{Element}.{Attribute}";
        HeadingKey = Element.Length == 0 ? textPrefix : $"{textPrefix}.{Element}";
        Step = !double.IsNaN(a.Step) ? a.Step
            : IsInteger ? 1
            : HasRange ? (Max - Min) / 100
            : 0.01;
        Descriptor = SettingDescriptor.OfSection(section, property.Name, defaultValue, a, Step, TextKey);
    }

    /// <summary>
    /// The setting as every store's settings are described (<see cref="SettingDescriptor"/>): owned by the engine, a user
    /// setting named <c>&lt;section type&gt;.&lt;property&gt;</c>, with this setting's default, range, step and listed numbers.
    /// </summary>
    public SettingDescriptor Descriptor { get; }

    public PropertyInfo Property { get; }

    /// <summary>
    /// The property's name (<c>ReflectionStrength</c>).
    /// </summary>
    public string Name => Property.Name;

    public Type Type => Property.PropertyType;

    /// <summary>
    /// The child element of the section's element; empty for the section's own element.
    /// </summary>
    public string Element { get; }

    public string Attribute { get; }
    public double Min { get; }
    public double Max { get; }
    public double Step { get; }
    public int[]? Choices { get; }

    /// <summary>
    /// The value a new section object has.
    /// </summary>
    public object Default { get; }

    /// <summary>
    /// The text key of its label (<c>!engine.graphics.Reflections.strength</c>).
    /// </summary>
    public string TextKey { get; }

    /// <summary>
    /// The text key of its element's group (<c>!engine.graphics.Reflections</c>).
    /// </summary>
    public string HeadingKey { get; }

    /// <summary>
    /// The section's text prefix (<c>!engine.graphics</c>).
    /// </summary>
    public string TextPrefix { get; }

    /// <summary>
    /// The text key of an enum value (<c>!engine.graphics.ReflectionMode.Planar</c>).
    /// </summary>
    public string ValueKey(object value) => $"{TextPrefix}.{Type.Name}.{value}";

    /// <summary>
    /// The text key of a listed number, shown where a table has it (<c>!engine.window.maxFps.0</c>).
    /// </summary>
    public string ChoiceKey(int value) => $"{TextKey}.{value.ToString(CultureInfo.InvariantCulture)}";

    public bool IsInteger => Type == typeof(int);
    public bool IsNumber => SettingValue.IsNumber(Type);
    public bool HasRange => !double.IsNaN(Min) && !double.IsNaN(Max);

    /// <summary>
    /// Where it is in the file, for messages: <c>&lt;Graphics&gt;&lt;Reflections strength&gt;</c>.
    /// </summary>
    public string Where(string section) => Element.Length == 0 ? $"<{section} {Attribute}>" : $"<{section}><{Element} {Attribute}>";

    /// <summary>
    /// Parses a value as the file writes it (<see cref="SettingValue.TryParse"/>); false when it is not one of the type's.
    /// </summary>
    public bool TryParse(string text, out object value)
    {
        var v = Descriptor.Parse(text);
        value = v ?? Default;
        return v is not null;
    }

    /// <summary>
    /// Why a value of the right type is not valid (out of range, not one of the choices), or null
    /// (<see cref="SettingDescriptor.Check"/>).
    /// </summary>
    public string? Check(object value) => Descriptor.Check(value);

    /// <summary>
    /// A number as a value of the setting's type (an integer rounded).
    /// </summary>
    public object FromNumber(double v) => Descriptor.FromNumber(v);

    public object Get(object section) => Property.GetValue(section)!;

    /// <summary>
    /// Sets the value as a choice of the player's (a control, a preset): the file keeps it, even when it equals the default
    /// (<see cref="SettingsSection.IsChosen"/>).
    /// </summary>
    public void Set(object section, object value)
    {
        Property.SetValue(section, value);
        if (section is SettingsSection s) s.Choose(Name);
    }

    /// <summary>
    /// Puts the setting back to its default and makes it untouched: the file keeps no value for it, so a default a later
    /// version changes reaches it.
    /// </summary>
    public void Reset(object section)
    {
        Property.SetValue(section, Default);
        if (section is SettingsSection s) s.Unchoose(Name);
    }
}

/// <summary>
/// The settings of a <see cref="SettingsSection"/> type, in declaration order, and how they are read from and written to
/// the section's element of the settings file (docs/remake/assets.md §3). Reading keeps the defaults for what the file
/// does not have and reports what it has wrong; writing sets the attribute of every chosen setting
/// (<see cref="SettingsSection.IsChosen"/>), takes away that of every untouched one, and leaves every other element and
/// attribute as it is, so a file written by a newer version keeps what this one does not know.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SettingsSchema
{
    // by type, without holding it: a mod's section type goes with its unloaded assembly
    static readonly ConditionalWeakTable<Type, SettingsSchema> cache = new();

    SettingsSchema(Type type)
    {
        Type = type;
        var section = type.GetCustomAttribute<SettingsSectionAttribute>()
                      ?? throw new ArgumentException($"{type.FullName} has no [SettingsSection]");
        Element = section.Element;
        TextPrefix = section.TextPrefix;
        Tab = section.Tab;
        var defaults = Activator.CreateInstance(type)
                       ?? throw new ArgumentException($"{type.FullName} has no constructor without parameters");
        var list = new List<SettingInfo>();
        // declaration order: the file's and the options screen's
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.MetadataToken))
        {
            if (p.GetCustomAttribute<SettingAttribute>() is not { } a) continue;
            if (!p.CanRead || !p.CanWrite) throw new ArgumentException($"{type.Name}.{p.Name}: a setting needs get and set");
            var t = p.PropertyType;
            if (!SettingValue.IsSettingType(t))
                throw new ArgumentException($"{type.Name}.{p.Name}: {t.Name} is no setting type");
            list.Add(new SettingInfo(type.Name, p, a, p.GetValue(defaults)!, TextPrefix));
        }
        Settings = list;
    }

    /// <summary>
    /// The schema of a section type (made once per type, kept while the type lives).
    /// </summary>
    public static SettingsSchema Of(Type type) => cache.GetValue(type, t => new SettingsSchema(t));

    public static SettingsSchema Of<T>() where T : SettingsSection => Of(typeof(T));

    public Type Type { get; }

    /// <summary>
    /// The section's element under the file's root.
    /// </summary>
    public string Element { get; }

    public string TextPrefix { get; }

    /// <summary>
    /// The options tab a mod's section stands on (<see cref="SettingsSectionAttribute.Tab"/>); null: its owner's own.
    /// </summary>
    public string? Tab { get; }

    public IReadOnlyList<SettingInfo> Settings { get; }

    /// <summary>
    /// The setting of a property, or null.
    /// </summary>
    public SettingInfo? Find(string propertyName) => Settings.FirstOrDefault(s => s.Name == propertyName);

    /// <summary>
    /// Takes the values the section's element has into <c>target</c>, each a chosen setting (a file of before 0.4 wrote every
    /// setting, and which of them the player chose cannot be told, so all are kept). An absent element or attribute keeps the
    /// target's value; one that does not parse or is not valid is reported in <c>problems</c>, the setting gets its default and
    /// is untouched, so the next write takes the wrong value out of the file.
    /// </summary>
    public void Read(XElement? section, SettingsSection target, ICollection<string> problems)
    {
        if (section is null)
        {
            target.ReadElement(null, problems);
            return;
        }
        foreach (var s in Settings)
        {
            var at = s.Element.Length == 0 ? section : section.Element(s.Element);
            if (at?.Attribute(s.Attribute) is not { } attr) continue;
            string? why = !s.TryParse(attr.Value, out var value) ? $"\"{attr.Value}\" is no {Describe(s)}"
                        : s.Check(value) is { } bad ? $"{attr.Value} is {bad}"
                        : null;
            if (why is null) { s.Set(target, value); continue; }
            problems.Add($"{s.Where(Element)}: {why}; the default {SettingValue.Format(s.Default)} is used");
            s.Reset(target);
        }
        target.ReadElement(section, problems);
    }

    /// <summary>
    /// Writes the chosen settings of <c>target</c> into the section's element, keeping what else is there: a setting that
    /// differs from its default is chosen now (code set its property), a chosen one gets its attribute (made with its child
    /// element when missing), an untouched one loses it (a value the file had wrong, a setting put back), and a child element
    /// of the settings that is left without attributes and content goes.
    /// </summary>
    public void Write(XElement section, SettingsSection target)
    {
        foreach (var s in Settings)
        {
            var value = s.Get(target);
            if (!Equals(value, s.Default)) target.Choose(s.Name);
            var at = s.Element.Length == 0 ? section : section.Element(s.Element);
            if (!target.IsChosen(s.Name))
            {
                at?.Attribute(s.Attribute)?.Remove();
                if (at is not null && at != section && !at.HasAttributes && at.IsEmpty) at.Remove();
                continue;
            }
            if (at is null) section.Add(at = new XElement(s.Element));
            at.SetAttributeValue(s.Attribute, SettingValue.Format(value));
        }
        target.WriteElement(section);
    }

    /// <summary>
    /// Sets every setting of <c>target</c> back to its default and makes it untouched (<see cref="SettingInfo.Reset"/>).
    /// </summary>
    public void Reset(SettingsSection target)
    {
        foreach (var s in Settings) s.Reset(target);
    }

    static string Describe(SettingInfo s) =>
        s.Type == typeof(bool) ? "true or false"
        : s.Type.IsEnum ? $"one of {string.Join(", ", Enum.GetNames(s.Type))}"
        : s.IsInteger ? "whole number"
        : "number";
}
