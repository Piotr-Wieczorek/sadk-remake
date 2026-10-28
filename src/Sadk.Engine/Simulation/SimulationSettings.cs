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
