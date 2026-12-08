using System.Reflection;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Sadk.Engine.Simulation;

/// <summary>
/// Gives a property of a game rule (<see cref="RuleAttribute"/>) or a named implementation (<see cref="NamedAttribute"/>:
/// placement rules, work behaviours, component types, carriers' decision points) the value of a startup setting
/// (<see cref="SettingScope.Startup"/>; a name without a dot is the mod's own) when the mod set's simulation is collected:
/// the parameter of a rule or a piece that a mod's option sets, the same in every match of the set. The property is public, settable and of the setting's type
/// (<c>bool</c>, <c>int</c>, <c>float</c>, <c>double</c>, <c>string</c> or an enum). The values are part of the
/// implementation as a match records it (<c>owner:class[name=value]</c>), so a save, a log and the checksum name them with it.
/// <code><![CDATA[
/// [Rule(Setting = "richFisheries")]
/// public sealed class RichFisheries(IProductAmountRule below) : ProductAmountLayer(below)
/// {
///     [StartupSetting("fishFactor")] public int Factor { get; set; } = 2;     // s.Int("fishFactor", 2, 1, 5, SettingScope.Startup)
///     public override int Amount(in ProductAmountQuery q) => base.Amount(q) * Factor;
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
/// Gives a property of a game rule (<see cref="RuleAttribute"/>) or a named implementation (<see cref="NamedAttribute"/>) the
/// value of a match setting (<see cref="SettingScope.Match"/>; a name without a dot is the mod's own): a parameter that each
/// match takes from its settings. The world sets it when it is made (<see cref="RuleSet.ForMatch"/>,
/// <see cref="NamedImplementations.ForMatch"/>: a layer or piece reading a match setting is made for each world), and it stays
/// for the match; the property is public, settable and of the setting's type. Its value is part of the layer or piece as the
/// match's checksum and record name it (<c>owner:class[name=value]</c>), as a startup setting's is.
/// <code><![CDATA[
/// [Rule(Setting = "longWaterStreets")]          // a bool match setting: in or out of each match's rules
/// public sealed class WaterStreetsByLength(IWaterStreetRule below) : WaterStreetLayer(below)
/// {
///     [MatchSetting("waterStreetLength")] public int MaxWaterCells { get; set; } = 12;
///     ...
/// }
///
/// [NextHop(TransportNames.NextHop, Setting = "toll")]          // a piece in or out of each match's stack
/// public sealed class TollRouter(INextHop below) : NetNextHop(below)
/// {
///     [MatchSetting("tollCoins")] public int Coins { get; set; } = 1;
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
/// A setting property of a game rule's or a named implementation's class: the property, the name its attribute gives (the
/// record's label), the setting's full name, its scope and, for a startup setting, its value as the set was resolved.
/// </summary>
sealed record RuleParameter(PropertyInfo Property, string Label, string Setting, SettingScope Scope, object? StartupValue)
{
    /// <summary>
    /// The value the property takes in a match with <paramref name="settings"/>: a match setting's value there, else the
    /// startup value.
    /// </summary>
    public object Value(MatchSettings settings) => Scope == SettingScope.Match ? settings.Value(Setting) : StartupValue!;

    /// <summary>
    /// The record's suffix of <paramref name="parameters"/> with their values in a match with <paramref name="settings"/>:
    /// <c>[name=value,…]</c> in property name order, empty without any.
    /// </summary>
    public static string Suffix(IReadOnlyList<RuleParameter> parameters, MatchSettings settings) =>
        parameters.Count == 0 ? "" : $"[{string.Join(",", parameters.Select(p => $"{p.Label}={SettingValue.Format(p.Value(settings))}"))}]";
}

/// <summary>
/// The settings a mod set's simulation code declares when it is collected: the switches of rules, named implementations and
/// systems (their <c>Setting</c>: a bool startup setting decides once for the set, a bool match setting for each match), and
/// the properties of <see cref="StartupSettingAttribute"/> and <see cref="MatchSettingAttribute"/>.
/// </summary>
static class SimulationSettings
{
    static string FullName(string setting, string owner) => setting.Contains('.') ? setting : $"{owner}.{setting}";

    /// <summary>
    /// The switch of a game rule, a named implementation or a system (<see cref="RuleAttribute.Setting"/>,
    /// <see cref="NamedAttribute.Setting"/>, <see cref="SimSystemAttribute.Setting"/>): a declared bool startup setting gives
    /// its value (<paramref name="on"/>), a declared bool match setting its full name (<paramref name="match"/>; each match then
    /// decides with its value: <see cref="RuleSet.ForMatch"/>, <see cref="NamedImplementations.ForMatch"/>, the world's systems).
    /// Anything else is an error; false then.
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
    /// The setting properties of a game rule's or a named implementation's class (<see cref="StartupSettingAttribute"/>,
    /// <see cref="MatchSettingAttribute"/>) in property name order, a startup setting's with its value. A property that is not public and settable, a setting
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
}
