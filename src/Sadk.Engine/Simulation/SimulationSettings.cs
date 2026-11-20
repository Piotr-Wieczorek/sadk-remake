using System.Reflection;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Sadk.Engine.Simulation;

/// <summary>
/// Gives a property of a game rule (<see cref="RuleAttribute"/>) or a named implementation (<see cref="NamedAttribute"/>:
/// placement rules, work behaviours, component types, carriers' decision points) the value of a startup setting
/// (<see cref="SettingScope.Startup"/>; a name without a dot is the mod's own) when the mod set's simulation is collected:
/// the parameter of a rule that a mod's option sets. The property is public, settable and of the setting's type
/// (<c>bool</c>, <c>int</c>, <c>float</c>, <c>double</c>, <c>string</c> or an enum). The values are part of the
/// implementation as a match records it (<c>owner:class[name=value]</c>), so a save, a log and the checksum name them with it.
/// <code><![CDATA[
/// [Rule(Setting = "richFisheries")]
/// public sealed class RichFisheries(IProductAmountRule below) : IProductAmountRule
/// {
///     [StartupSetting("fishFactor")] public int Factor { get; set; } = 2;     // s.Int("fishFactor", 2, 1, 5, SettingScope.Startup)
///     public int Amount(in ProductAmountQuery q) => below.Amount(q) * Factor;
/// }
/// ]]></code>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class StartupSettingAttribute(string name) : Attribute
{
    /// <summary>
    /// The setting's name.
    /// </summary>
    public string Name { get; } = name;
}

/// <summary>
/// Gives a property of a game rule (<see cref="RuleAttribute"/>) the value of a match setting (<see cref="SettingScope.Match"/>;
/// a name without a dot is the mod's own): the parameter of a rule that the host may change during the match
/// (<see cref="SetMatchSetting"/>). The world's rule set sets it when the world is made and again at the tick a command changes
/// the setting (<see cref="RuleSet.ForMatch"/>); the property is public, settable and of the setting's type. Its value is part
/// of the layer as the match's checksum and record name it (<c>owner:class[name=value]</c>), as a startup setting's is.
/// <code><![CDATA[
/// [Rule(Setting = "longWaterStreets")]          // a bool match setting: switched during the match
/// public sealed class WaterStreetsByLength(IWaterStreetRule below) : IWaterStreetRule
/// {
///     [MatchSetting("waterStreetLength")] public int MaxWaterCells { get; set; } = 12;
///     ...
/// }
/// ]]></code>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class MatchSettingAttribute(string name) : Attribute
{
    /// <summary>
    /// The setting's name.
    /// </summary>
    public string Name { get; } = name;
}

/// <summary>
/// A setting property of a game rule's implementation: the property, the name its attribute gives (the record's label), the
/// setting's full name, its scope and, for a startup setting, its value as the rule set was resolved.
/// </summary>
sealed record RuleParameter(PropertyInfo Property, string Label, string Setting, SettingScope Scope, object? StartupValue);

/// <summary>
/// The startup settings a mod set's simulation code reads when it is collected: the switches of rules, named implementations
/// and systems (their <c>Setting</c>), and the values of <see cref="StartupSettingAttribute"/> properties.
/// </summary>
static class SimulationSettings
{
    static string FullName(string setting, string owner) => setting.Contains('.') ? setting : $"{owner}.{setting}";

    /// <summary>
    /// Whether the switch <paramref name="setting"/> of a class of <paramref name="owner"/> is on; a setting that is no declared
    /// bool startup setting is an error, and the class is then left out.
    /// </summary>
    public static bool SwitchedOn(string setting, string owner, string where, ModSettings? settings, Diagnostics diagnostics)
    {
        var full = FullName(setting, owner);
        if (settings?.Find(full) is not { Scope: SettingScope.Startup, Default: bool })
        {
            diagnostics.Error(owner, $"its switch {full} is no declared bool startup setting", where);
            return false;
        }
        return settings.Get<bool>(full);
    }

    /// <summary>
    /// The switch of a game rule (<see cref="RuleAttribute.Setting"/>): a declared bool startup setting gives its value
    /// (<paramref name="on"/>), a declared bool match setting its full name (<paramref name="match"/>; the layer then stays and
    /// is switched during the match). Anything else is an error; false then.
    /// </summary>
    public static bool RuleSwitch(string setting, string owner, string where, ModSettings? settings, Diagnostics diagnostics,
        out bool on, out string? match)
    {
        on = false;
        match = null;
        var full = FullName(setting, owner);
        switch (settings?.Find(full))
        {
            case { Scope: SettingScope.Startup, Default: bool }:
                on = settings.Get<bool>(full);
                return true;
            case { Scope: SettingScope.Match, Default: bool }:
                match = full;
                return true;
            default:
                diagnostics.Error(owner, $"its switch {full} is no declared bool startup or match setting", where);
                return false;
        }
    }

    /// <summary>
    /// The setting properties of a game rule's class (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>)
    /// in property name order, a startup setting's with its value. A property that is not public and settable, a setting
    /// that is not declared in the attribute's scope or one of another type is an error; false then.
    /// </summary>
    public static bool RuleParameters(Type type, string owner, string where, ModSettings? settings, Diagnostics diagnostics,
        out IReadOnlyList<RuleParameter> parameters)
    {
        var list = new List<RuleParameter>();
        parameters = list;
        bool ok = true;
        foreach (var p in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                     .OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            var (name, scope) = p.GetCustomAttribute<StartupSettingAttribute>(false) is { } s ? (s.Name, SettingScope.Startup)
                : p.GetCustomAttribute<MatchSettingAttribute>(false) is { } m ? (m.Name, SettingScope.Match)
                : (null, SettingScope.User);
            if (name is null) continue;
            var full = FullName(name, owner);
            var kind = scope == SettingScope.Startup ? "startup" : "match";
            if (p.SetMethod is not { IsPublic: true })
            {
                diagnostics.Error(owner, $"its [{(scope == SettingScope.Startup ? "Startup" : "Match")}Setting] property {p.Name} needs a public setter", where);
                ok = false;
            }
            else if (settings?.Find(full) is not { } declaration || declaration.Scope != scope)
            {
                diagnostics.Error(owner, $"its property {p.Name} reads {full}, which is no declared {kind} setting", where);
                ok = false;
            }
            else if (declaration.Type != p.PropertyType)
            {
                diagnostics.Error(owner, $"its property {p.Name} is a {p.PropertyType.Name}; the setting {full} is a {declaration.Type.Name}", where);
                ok = false;
            }
            else list.Add(new RuleParameter(p, name, full, scope, scope == SettingScope.Startup ? settings.Value(full) : null));
        }
        return ok;
    }

    /// <summary>
    /// Sets every <see cref="StartupSettingAttribute"/> property of <paramref name="instance"/> to its setting's value and
    /// returns the values as the record's suffix (<c>[name=value,…]</c> in property name order, empty without any). A
    /// property that is not public and settable, a setting that is not a declared startup setting or one of another type is
    /// an error; false then.
    /// </summary>
    public static bool Apply(object instance, string owner, string where, ModSettings? settings, Diagnostics diagnostics, out string suffix)
    {
        suffix = "";
        var values = new List<string>();
        bool ok = true;
        foreach (var p in instance.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                     .OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (p.GetCustomAttribute<MatchSettingAttribute>(false) is not null)
            {
                diagnostics.Error(owner, $"its property {p.Name} is a [MatchSetting], which only game rules read", where);
                ok = false;
                continue;
            }
            if (p.GetCustomAttribute<StartupSettingAttribute>(false) is not { } attribute) continue;
            var full = FullName(attribute.Name, owner);
            if (p.SetMethod is not { IsPublic: true })
            {
                diagnostics.Error(owner, $"its [StartupSetting] property {p.Name} needs a public setter", where);
                ok = false;
            }
            else if (settings?.Find(full) is not { Scope: SettingScope.Startup } declaration)
            {
                diagnostics.Error(owner, $"its property {p.Name} reads {full}, which is no declared startup setting", where);
                ok = false;
            }
            else if (declaration.Type != p.PropertyType)
            {
                diagnostics.Error(owner, $"its property {p.Name} is a {p.PropertyType.Name}; the setting {full} is a {declaration.Type.Name}", where);
                ok = false;
            }
            else
            {
                var value = settings.Value(full);
                p.SetValue(instance, value);
                values.Add($"{attribute.Name}={SettingValue.Format(value)}");
            }
        }
        if (values.Count > 0) suffix = $"[{string.Join(",", values)}]";
        return ok;
    }
}
