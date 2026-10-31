using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A component's panel section written as data (mods.md §14.4, architecture §6 "Bindings"): the entry of the kind
/// <c>componentSection</c> whose key is the component's name gives the section's title and its rows, each row an element
/// named by its kind whose attributes bind to the component's values. It shows in place of the rows the state's
/// <see cref="IInspectable"/> describes, so a component needs no code for its section, and a mod restyles or changes another
/// mod's section with an <c>&lt;Update kind="componentSection" key="…"&gt;</c>. Only the info box reads it: the kind is left out
/// of the registry checksum.
/// <code><![CDATA[
/// <ComponentSection key="brewery.yeast" Title="!YEAST">
///   <Rows>
///     <Text text="{Yeast} / {limit}"/>
///     <Bar label="!YEAST_STOCK" value="{Yeast}" max="{limit}"/>
///     <Good good="weissbeer" count="{Yeast}"/>
///     <Button text="!EMPTY" action="1" if="{Yeast}"/>
///   </Rows>
/// </ComponentSection>
/// ]]></code>
/// The rows (<see cref="ComponentSections"/> evaluates them):
/// <list type="bullet">
/// <item><description><c>Text</c> <c>text</c>: a line (<see cref="ComponentText"/>);</description></item>
/// <item><description><c>Bar</c> <c>value</c>, <c>max</c> and an optional <c>label</c>: a value of a maximum as a bar
/// (<see cref="ComponentBar"/>);</description></item>
/// <item><description><c>Good</c> <c>good</c> and <c>count</c>: a good's picture and a count (<see cref="ComponentGood"/>);
/// the good is a key or a binding to a registry entry, a reference or a key;</description></item>
/// <item><description><c>Button</c> <c>text</c> and <c>action</c> (a number): a button that sends the component's command with
/// the action (<see cref="ComponentButton"/>, the type's <see cref="IComponentType.Validate"/> and
/// <see cref="IComponentType.Execute"/>).</description></item>
/// </list>
/// Every row takes <c>if</c> and <c>unless</c>: a binding the row shows only when it is (not) true (a number other than 0,
/// <c>true</c>, a text other than empty, <c>0</c> and <c>false</c>, any entry).
/// <para>
/// <c>{Name}</c> is a binding: a public property of the state (the name as written) or else a parameter of the component's
/// use (<c>&lt;Component use="brewery.yeast" limit="6"/&gt;</c>: <c>{limit}</c>, without case). A number attribute is one
/// binding or a number; a text attribute is a text key as it is, or a text with bindings filled in. A binding that names
/// nothing stays as written (<c>{Yeast}</c>), a number from it is 0.
/// </para>
/// </summary>
[ModApi]
[Presentation]
public sealed class ComponentSectionDef : Def
{
    string title = "";

    /// <summary>
    /// The section's headline, a text key or a text with bindings; empty for none.
    /// </summary>
    public string Title { get => title; set => Set(ref title, value); }

    /// <summary>
    /// The rows top to bottom, each a use named by its kind (<c>Text</c>, <c>Bar</c>, <c>Good</c>, <c>Button</c>) with its
    /// attributes as parameters.
    /// </summary>
    public UseList Rows { get; } = new();
}

/// <summary>
/// The components' panel sections written as data (<see cref="ComponentSectionDef"/>): the kind, the evaluation of a section
/// against a state and the check at load.
/// </summary>
[ModApi]
public static class ComponentSections
{
    /// <summary>
    /// The registry kind of the sections, keyed by the component's name.
    /// </summary>
    public const string Kind = "componentSection";

    // per row kind: the parameters it needs and the ones it may have beside if and unless
    static readonly Dictionary<string, (string[] Required, string[] Optional)> RowKinds = new(StringComparer.Ordinal)
    {
        ["Text"] = (new[] { "text" }, Array.Empty<string>()),
        ["Bar"] = (new[] { "value", "max" }, new[] { "label" }),
        ["Good"] = (new[] { "good", "count" }, Array.Empty<string>()),
        ["Button"] = (new[] { "text", "action" }, Array.Empty<string>()),
    };

    // per state type its readable public properties by name; weak, so a mod's types unload
    static readonly ConditionalWeakTable<Type, Dictionary<string, PropertyInfo>> Properties = new();

    /// <summary>
    /// The section a mod set wrote for the component <paramref name="component"/>, or null.
    /// </summary>
    public static ComponentSectionDef? Of(Registry.Registry registry, string component) =>
        registry.TryGetKind(Kind, out _) && registry.TryGet(Kind, component, out var e) ? e.Definition as ComponentSectionDef : null;

    /// <summary>
    /// The section's rows for <paramref name="state"/> as it is now, top to bottom; a row whose <c>if</c> is not true (or
    /// whose <c>unless</c> is), and a good row whose good names no good, are left out.
    /// </summary>
    public static void Describe(ComponentSectionDef section, ComponentState state, in ComponentContext component, List<ComponentRow> rows)
    {
        foreach (var row in section.Rows)
        {
            if (row.Get("if") is { } shown && !True(Value(shown, state, component.Use))) continue;
            if (row.Get("unless") is { } hidden && True(Value(hidden, state, component.Use))) continue;
            switch (row.Use)
            {
                case "Text":
                    rows.Add(new ComponentText(Text(row.Get("text"), state, component.Use)));
                    break;
                case "Bar":
                    rows.Add(new ComponentBar(Text(row.Get("label"), state, component.Use), Number(row, "value", state, component.Use),
                        Number(row, "max", state, component.Use)));
                    break;
                case "Good":
                    if (GoodOf(Value(row.Get("good") ?? "", state, component.Use), component.World.Registry) is { } good)
                        rows.Add(new ComponentGood(good, Number(row, "count", state, component.Use)));
                    break;
                case "Button":
                    rows.Add(new ComponentButton(Text(row.Get("text"), state, component.Use), Number(row, "action", state, component.Use)));
                    break;
            }
        }
    }

    /// <summary>
    /// The title of <paramref name="section"/> with its bindings filled in.
    /// </summary>
    public static string TitleOf(ComponentSectionDef section, ComponentState state, in ComponentContext component) =>
        Text(section.Title, state, component.Use);

    /// <summary>
    /// The load's check of every section: its key names a component type of the mod set, each row is a known kind with the
    /// parameters it needs and no others, its bindings are closed, an action is a number and a good written as a key is a
    /// good.
    /// </summary>
    public static void Check(SimulationCatalog catalog, Registry.Registry registry, Diagnostics diagnostics)
    {
        if (!registry.TryGetKind(Kind, out var kind)) return;
        foreach (var e in kind.Entries)
        {
            if (e.Definition is not ComponentSectionDef section) continue;
            void Error(string message) => diagnostics.Error(e.Owner, message, e.ToString());
            if (!catalog.Named.TryGet<IComponentType>(ComponentTypes.Registry, e.Key, out _))
                Error($"the section names no component type '{e.Key}'");
            if (Unclosed(section.Title) is { } badTitle) Error($"the title has an unclosed binding: {badTitle}");
            int i = 0;
            foreach (var row in section.Rows)
            {
                string where = $"row {i++} ({row.Use})";
                if (!RowKinds.TryGetValue(row.Use, out var parameters))
                {
                    Error($"{where}: no row kind '{row.Use}' (Text, Bar, Good, Button)");
                    continue;
                }
                if (row.Children.Count > 0) Error($"{where}: a row has no child elements");
                foreach (var name in parameters.Required)
                    if (row.Get(name) is null) Error($"{where}: needs {name}");
                foreach (var p in row.Parameters)
                {
                    bool known = parameters.Required.Concat(parameters.Optional).Append("if").Append("unless")
                        .Any(n => string.Equals(n, p.Name, StringComparison.OrdinalIgnoreCase));
                    if (!known) Error($"{where}: no parameter {p.Name}");
                    else if (Unclosed(p.Value) is { } bad) Error($"{where}: {p.Name} has an unclosed binding: {bad}");
                }
                if (row.Get("action") is { } action && !int.TryParse(action, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                    Error($"{where}: action=\"{action}\" is not a number");
                if (row.Use == "Good" && row.Get("good") is { } good && BindingName(good) is null
                    && !(registry.TryGet(BaseKinds.Good, good, out var g) && g.Definition is GoodDef))
                    Error($"{where}: good=\"{good}\" names no good");
            }
        }
    }

    // ---- bindings ----

    // the name of a value that is one binding ("{Yeast}"), or null
    static string? BindingName(string value) =>
        value.Length > 2 && value[0] == '{' && value[^1] == '}' && value.IndexOf('{', 1) < 0 ? value[1..^1] : null;

    // the first binding without its closing brace, an empty one, or a stray closing brace; null when all are closed
    static string? Unclosed(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '}') return text;
            if (text[i] != '{') continue;
            int end = text.IndexOf('}', i + 1);
            if (end < 0 || end == i + 1 || text.IndexOf('{', i + 1, end - i - 1) >= 0) return text;
            i = end;
        }
        return null;
    }

    // a bound value: the state's property, else the use's parameter, else null
    static object? Bound(string name, ComponentState state, SlotUse use)
    {
        var properties = Properties.GetValue(state.GetType(), t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetMethod!.IsPublic)
            .GroupBy(p => p.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal));
        if (properties.TryGetValue(name, out var property)) return property.GetValue(state);
        return use.Get(name);
    }

    // a parameter's value: one binding's value, or the text as written
    static object? Value(string written, ComponentState state, SlotUse use) =>
        BindingName(written) is { } name ? Bound(name, state, use) : written;

    static int Number(SlotUse row, string parameter, ComponentState state, SlotUse use) =>
        Value(row.Get(parameter) ?? "0", state, use) switch
        {
            int i => i,
            long l => (int)l,
            short s => s,
            byte b => b,
            bool b => b ? 1 : 0,
            float f => (int)f,
            double d => (int)d,
            Enum e => Convert.ToInt32(e, CultureInfo.InvariantCulture),
            string s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0,
            _ => 0,
        };

    static bool True(object? value) => value switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0 && s != "0" && !string.Equals(s, "false", StringComparison.OrdinalIgnoreCase),
        Enum e => Convert.ToInt64(e, CultureInfo.InvariantCulture) != 0,
        IConvertible c and not char => c.ToDouble(CultureInfo.InvariantCulture) != 0,
        _ => true,
    };

    static string Text(string? written, ComponentState state, SlotUse use)
    {
        if (string.IsNullOrEmpty(written) || written.IndexOf('{') < 0) return written ?? "";
        var sb = new System.Text.StringBuilder(written.Length);
        for (int i = 0; i < written.Length; i++)
        {
            int end = written[i] == '{' ? written.IndexOf('}', i + 1) : -1;
            if (end < 0)
            {
                sb.Append(written[i]);
                continue;
            }
            string name = written[(i + 1)..end];
            sb.Append(Bound(name, state, use) is { } v ? Format(v) : written[i..(end + 1)]);
            i = end;
        }
        return sb.ToString();
    }

    static string Format(object value) => value switch
    {
        RegistryEntry e => e.Key,
        Ref r => r.Key ?? "",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    static RegistryEntry? GoodOf(object? value, Registry.Registry? registry) => value switch
    {
        RegistryEntry { Definition: GoodDef } e => e,
        Ref { Entry: { Definition: GoodDef } e } => e,
        string key when registry is not null && registry.TryGet(BaseKinds.Good, key, out var e) && e.Definition is GoodDef => e,
        _ => null,
    };
}
