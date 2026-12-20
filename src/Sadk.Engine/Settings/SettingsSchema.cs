using System.Collections.Concurrent;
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

    public void Set(object section, object value) => Property.SetValue(section, value);
}

/// <summary>
/// The settings of a <see cref="SettingsSection"/> type, in declaration order, and how they are read from and written to
/// the section's element of the settings file (docs/remake/assets.md §3). Reading keeps the defaults for what the file
/// does not have and reports what it has wrong; writing sets every setting's attribute and leaves every other element and
/// attribute as it is, so a file written by a newer version keeps what this one does not know.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SettingsSchema
{
    static readonly ConcurrentDictionary<Type, SettingsSchema> cache = new();

    SettingsSchema(Type type)
    {
        Type = type;
        var section = type.GetCustomAttribute<SettingsSectionAttribute>()
                      ?? throw new ArgumentException($"{type.FullName} has no [SettingsSection]");
        Element = section.Element;
        TextPrefix = section.TextPrefix;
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
    /// The schema of a section type (made once per type).
    /// </summary>
    public static SettingsSchema Of(Type type) => cache.GetOrAdd(type, t => new SettingsSchema(t));

    public static SettingsSchema Of<T>() where T : SettingsSection => Of(typeof(T));

    public Type Type { get; }

    /// <summary>
    /// The section's element under the file's root.
    /// </summary>
    public string Element { get; }

    public string TextPrefix { get; }

    public IReadOnlyList<SettingInfo> Settings { get; }

    /// <summary>
    /// The setting of a property, or null.
    /// </summary>
    public SettingInfo? Find(string propertyName) => Settings.FirstOrDefault(s => s.Name == propertyName);

    /// <summary>
    /// Takes the values the section's element has into <c>target</c>. An absent element or attribute keeps the target's
    /// value; one that does not parse or is not valid is reported in <c>problems</c> and the setting gets its default.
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
            s.Set(target, s.Default);
        }
        target.ReadElement(section, problems);
    }

    /// <summary>
    /// Writes every setting of <c>target</c> into the section's element (made when missing), keeping what else is there.
    /// </summary>
    public void Write(XElement section, SettingsSection target)
    {
        foreach (var s in Settings)
        {
            var at = section;
            if (s.Element.Length > 0)
            {
                at = section.Element(s.Element);
                if (at is null) section.Add(at = new XElement(s.Element));
            }
            at.SetAttributeValue(s.Attribute, SettingValue.Format(s.Get(target)));
        }
        target.WriteElement(section);
    }

    /// <summary>
    /// Sets every setting of <c>target</c> back to its default.
    /// </summary>
    public void Reset(SettingsSection target)
    {
        foreach (var s in Settings) s.Set(target, s.Default);
    }

    static string Describe(SettingInfo s) =>
        s.Type == typeof(bool) ? "true or false"
        : s.Type.IsEnum ? $"one of {string.Join(", ", Enum.GetNames(s.Type))}"
        : s.IsInteger ? "whole number"
        : "number";
}
