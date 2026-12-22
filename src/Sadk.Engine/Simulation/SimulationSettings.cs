using System.Reflection;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A startup setting (<see cref="SettingScope.Startup"/>; a name without a dot is the mod's own), declared here when the
/// attribute has a <see cref="ModSettingAttribute.Default"/> (<see cref="ModSettingAttribute"/>). On a property of a game rule,
/// a named implementation (<see cref="SlotImplementationAttribute"/>: placement rules, work behaviours, component types,
/// carriers' decision points), a system or a component's state it gives the property the setting's value when the mod set's
/// simulation is collected (a system's when its world makes it, a component state's when its type makes it): the parameter that a mod's option sets, the same in every match of the set. The
/// property is public, settable and of the setting's type (<c>bool</c>, <c>int</c>, <c>float</c>, <c>double</c>,
/// <c>string</c> or an enum). The values are part of the implementation as a match records it (<c>owner:class[name=value]</c>),
/// so a save, a log and the checksum name them with it; the startup values are part of the mod set's identity.
/// <code><![CDATA[
/// [SlotImplementation(Setting = "richFisheries")]
/// [StartupSetting("richFisheries", Default = false, Description = "Fisheries give more")]
/// public sealed class RichFisheries(IProductAmountRule below) : ProductAmountLayer(below)
/// {
///     [StartupSetting("fishFactor", Default = 2, Min = 1, Max = 5)] public int Factor { get; set; }
///     public override int Amount(in ProductAmountQuery q) => base.Amount(q) * Factor;
/// }
/// ]]></code>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class StartupSettingAttribute(string name) : ModSettingAttribute(name)
{
    public override SettingScope Scope => SettingScope.Startup;
}

/// <summary>
/// A match setting (<see cref="SettingScope.Match"/>; a name without a dot is the mod's own), declared here when the attribute
/// has a <see cref="ModSettingAttribute.Default"/> (<see cref="ModSettingAttribute"/>). On a property of a game rule, a named
/// implementation (<see cref="SlotImplementationAttribute"/>), a system or a component's state it gives the property the value
/// of each match: the world sets it when it is made (<see cref="RuleSet.ForMatch"/>, <see cref="NamedImplementations.ForMatch"/>:
/// a layer or piece reading a match setting is made for each world; a system is made for each world anyway; a component state
/// gets it when its type makes it), and it stays for the match;
/// the property is public, settable and of the setting's type. Its value is part of the layer or piece as the match's checksum
/// and record name it (<c>owner:class[name=value]</c>), as a startup setting's is; a system's is in the match's settings,
/// which its saves, logs and checksum hold. Simulation code reads a match setting this way, never by its name.
/// <code><![CDATA[
/// [SlotImplementation(Setting = "shortStreets")]          // a bool match setting: in or out of each match's rules
/// [MatchSetting("shortStreets", Default = false, Description = "Short water streets")]
/// public sealed class ShortWaterStreets(IWaterStreetRule below) : WaterStreetLayer(below)
/// {
///     [MatchSetting("streetLength", Default = 6, Min = 1, Max = 12)] public int MaxWaterCells { get; set; }
///     ...
/// }
///
/// [SimSystem("toll.coins", After = "core.game.transport")]
/// public sealed class TollCoins : SimSystem
/// {
///     [MatchSetting("tollCoins")] public int Coins { get; set; }       // declared on another class
///     ...
/// }
/// ]]></code>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class MatchSettingAttribute(string name) : ModSettingAttribute(name)
{
    public override SettingScope Scope => SettingScope.Match;
}

/// <summary>
/// A slot setting (<see cref="SettingScope.Slot"/>, mod-surface.md P18; a name without a dot is the mod's own): a value per player
/// slot of a match, declared here when the attribute has a <see cref="ModSettingAttribute.Default"/>
/// (<see cref="ModSettingAttribute"/>; the default's type is the setting's, as for any setting). The values are the match
/// set-up's (<see cref="MatchSlot.Values"/>): saved with it, sent with it to a room's guests, the declared default in every slot
/// that has no value of its own; nothing changes them while the match runs. On a property of a game rule, a named implementation
/// (<see cref="SlotImplementationAttribute"/>), a system or a component's state it gives the property every slot's value, by slot
/// index (<see cref="MatchSetup.SlotCount"/> of them), when the world makes it: the property is public, settable and an
/// <c>IReadOnlyList&lt;T&gt;</c> of the setting's type. A slot setting is no switch and stands in no options section; the values
/// enter the match's checksum and identity only where a slot holds one that is not the default
/// (<see cref="MatchSettings.SlotRecord"/>).
/// <code><![CDATA[
/// [SimSystem("handicap.production", After = "core.game.village")]
/// public sealed class Handicap : SimSystem
/// {
///     [SlotSetting("factor", Default = 100, Min = 25, Max = 200, Description = "Production in percent")]
///     public IReadOnlyList<int> Factor { get; set; } = Array.Empty<int>();    // Factor[slot]
///
///     // a key of the registry's tribes, offered by the set-ups from the data; only a computer's row shows it
///     [SlotSetting("rival", Default = "", Entries = BaseKinds.Tribe, ComputerOnly = true, Description = "Rival tribe")]
///     public IReadOnlyList<string> Rival { get; set; } = Array.Empty<string>();
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SlotSettingAttribute(string name) : ModSettingAttribute(name)
{
    public override SettingScope Scope => SettingScope.Slot;

    /// <summary>
    /// The registry kind whose entries are the setting's values (<c>BaseKinds.AiProfile</c>): a value is an entry's key, the
    /// default (a string, empty for "none of them") stands for none. The choices come from the data, not from the declaration:
    /// the set-ups' slot column offers the kind's entries (<see cref="Sadk.Engine.Registry.SetupChoices"/>), the host refuses a key the
    /// kind lacks, and a world's build gives a slot whose key names no entry the default, with a warning
    /// (<see cref="SettingDescriptor.Entries"/>). Null: a setting of its declared choices, range or free text.
    /// </summary>
    [ModApi(Since = "0.4")]
    public string? Entries { get; set; }

    /// <summary>
    /// A computer player's setting: the set-ups' slot column shows it only in a computer's row, the host refuses it from a
    /// player for the player's own slot, and a slot that is no computer's holds no value of it
    /// (<see cref="SettingDescriptor.AppliesTo"/>, <see cref="MatchSlot.Applicable"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool ComputerOnly { get; set; }
}

/// <summary>
/// A setting property of a game rule's or a named implementation's class: the property, the name its attribute gives (the
/// record's label), the setting's full name, its scope and, for a startup setting, its value as the set was resolved.
/// </summary>
sealed record RuleParameter(PropertyInfo Property, string Label, string Setting, SettingScope Scope, object? StartupValue)
{
    /// <summary>
    /// The value the property takes in a match with <paramref name="settings"/>: a match setting's value there, a slot setting's
    /// values by slot (<see cref="MatchSettings.SlotValues"/>), else the startup value.
    /// </summary>
    public object Value(MatchSettings settings) => Scope switch
    {
        SettingScope.Match => settings.Value(Setting),
        SettingScope.Slot => settings.SlotValues(Setting),
        _ => StartupValue!,
    };

    /// <summary>
    /// Whether the match decides the value: a match or a slot setting.
    /// </summary>
    public bool MatchBound => Scope is SettingScope.Match or SettingScope.Slot;

    /// <summary>
    /// The record's suffix of <paramref name="parameters"/> with their values in a match with <paramref name="settings"/>:
    /// <c>[name=value,…]</c> in property name order, empty without any. A slot setting's values are not in it: the match records
    /// them once, where a slot holds one that is not the default (<see cref="MatchSettings.SlotRecord"/>).
    /// </summary>
    public static string Suffix(IReadOnlyList<RuleParameter> parameters, MatchSettings settings)
    {
        var shown = parameters.Where(p => p.Scope != SettingScope.Slot).ToList();
        return shown.Count == 0 ? "" : $"[{string.Join(",", shown.Select(p => $"{p.Label}={SettingValue.Format(p.Value(settings))}"))}]";
    }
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
    /// The setting properties of a game rule's, a named implementation's, a system's or a component state's class
    /// (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>, <see cref="SlotSettingAttribute"/>) in property
    /// name order, a startup setting's with its value. A property that is not public and settable, a setting that is not declared
    /// in the attribute's scope or one of another type (a slot setting's property: an <c>IReadOnlyList&lt;T&gt;</c> of its type) is
    /// an error; false then.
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
                : p.GetCustomAttribute<SlotSettingAttribute>(false) is { } l ? (l.Name, SettingScope.Slot)
                : (null, SettingScope.User);
            if (name is null) continue;
            var full = FullName(name, owner);
            var kind = scope.ToString().ToLowerInvariant();
            if (p.SetMethod is not { IsPublic: true })
            {
                diagnostics.Error(owner, $"its [{scope}Setting] property {p.Name} needs a public setter", where);
                ok = false;
            }
            else if (settings?.Find(full) is not { } declaration || declaration.Scope != scope)
            {
                diagnostics.Error(owner, $"its property {p.Name} reads {full}, which is no declared {kind} setting", where);
                ok = false;
            }
            else if (PropertyTypeOf(declaration) is var wanted && wanted != p.PropertyType)
            {
                diagnostics.Error(owner, $"its property {p.Name} is a {Name(p.PropertyType)}; the setting {full} is a {Name(wanted)}", where);
                ok = false;
            }
            else list.Add(new RuleParameter(p, name, full, scope, scope == SettingScope.Startup ? settings.Value(full) : null));
        }
        return ok;
    }

    /// <summary>
    /// The type of a property that takes a setting's value: the setting's type, for a slot setting an <c>IReadOnlyList&lt;T&gt;</c>
    /// of it (a value per slot).
    /// </summary>
    public static Type PropertyTypeOf(SettingDescriptor setting) =>
        setting.Scope == SettingScope.Slot ? typeof(IReadOnlyList<>).MakeGenericType(setting.Type) : setting.Type;

    static string Name(Type t) => t.IsGenericType ? $"{t.Name[..t.Name.IndexOf('`')]}<{string.Join(",", t.GetGenericArguments().Select(Name))}>" : t.Name;
}
