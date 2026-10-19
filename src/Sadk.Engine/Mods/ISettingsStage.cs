using System.Globalization;

namespace Sadk.Engine.Mods;

/// <summary>
/// Who a setting belongs to (docs/remake/mods.md §6.2, after Factorio).
/// </summary>
public enum SettingScope
{
    /// <summary>
    /// Read during the data stage; changes the registry; part of the mod set's identity; the host's values win.
    /// </summary>
    Startup,
    /// <summary>
    /// Read by simulation code at run time; stored in the match and its saves; set by the host.
    /// </summary>
    Match,
    /// <summary>
    /// Presentation and input only; local; never read by simulation code.
    /// </summary>
    User,
}

public sealed record SettingDeclaration(string ModId, string Name, SettingScope Scope, object Default, string Description);

/// <summary>
/// A mod's settings declarations (mods.md §6.2), made in the settings stage, before the data stage.
/// </summary>
public interface ISettingsStage
{
    void Declare(ModSettings settings);
}

/// <summary>
/// The settings of a mod set: declarations and current values (from the profile; defaults otherwise). A name is
/// <c>&lt;mod id&gt;.&lt;name&gt;</c>.
/// </summary>
public sealed class ModSettings
{
    readonly Dictionary<string, SettingDeclaration> declarations = new(StringComparer.Ordinal);
    readonly Dictionary<string, object> values = new(StringComparer.Ordinal);
    internal string CurrentMod { get; set; } = "";

    public IReadOnlyCollection<SettingDeclaration> Declarations => declarations.Values;

    /// <summary>
    /// Runs a mod's settings stage: its declarations of names without a dot become <c>&lt;mod id&gt;.&lt;name&gt;</c>.
    /// </summary>
    public void Declare(string modId, ISettingsStage stage)
    {
        CurrentMod = modId;
        try { stage.Declare(this); }
        finally { CurrentMod = ""; }
    }

    public void Bool(string name, bool @default, SettingScope scope, string description = "") => Declare(name, @default, scope, description);
    public void Int(string name, int @default, SettingScope scope, string description = "") => Declare(name, @default, scope, description);
    public void Float(string name, float @default, SettingScope scope, string description = "") => Declare(name, @default, scope, description);
    public void String(string name, string @default, SettingScope scope, string description = "") => Declare(name, @default, scope, description);

    void Declare(string name, object @default, SettingScope scope, string description)
    {
        var full = name.Contains('.') ? name : $"{CurrentMod}.{name}";
        if (!declarations.TryAdd(full, new SettingDeclaration(CurrentMod, full, scope, @default, description)))
            throw new InvalidOperationException($"setting {full} declared twice");
    }

    /// <summary>
    /// Values from the profile, as text; ones that do not parse to the declared type keep the default.
    /// </summary>
    public void SetValues(IEnumerable<(string Name, string Value)> stored)
    {
        foreach (var (name, text) in stored)
        {
            if (!declarations.TryGetValue(name, out var d)) continue;
            if (Parse(d, text) is { } v) values[name] = v;
        }
    }

    /// <summary>
    /// A value as the profile keeps it, parsed to the declaration's type; null when it is not one.
    /// </summary>
    public static object? Parse(SettingDeclaration d, string text) => d.Default switch
    {
        bool => bool.TryParse(text, out var b) ? b : null,
        int => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null,
        float => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : null,
        _ => text,
    };

    /// <summary>
    /// A value as the profile keeps it: invariant numbers, <c>true</c>/<c>false</c>.
    /// </summary>
    public static string Format(object value) => value switch
    {
        bool b => b ? "true" : "false",
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    public T Get<T>(string name) where T : notnull =>
        values.TryGetValue(name, out var v) ? (T)v
        : declarations.TryGetValue(name, out var d) ? (T)d.Default
        : throw new KeyNotFoundException($"no setting {name}");

    /// <summary>
    /// A setting's current value (its default when none was stored).
    /// </summary>
    public object Value(string name) =>
        values.TryGetValue(name, out var v) ? v
        : declarations.TryGetValue(name, out var d) ? d.Default
        : throw new KeyNotFoundException($"no setting {name}");

    /// <summary>
    /// The declarations of one scope, in name order.
    /// </summary>
    public IEnumerable<SettingDeclaration> OfScope(SettingScope scope) =>
        declarations.Values.Where(d => d.Scope == scope).OrderBy(d => d.Name, StringComparer.Ordinal);

    /// <summary>
    /// Changes a <see cref="SettingScope.User"/> setting while the mods run (the options screen); the game keeps it in the
    /// profile. A startup or match setting cannot change here: the first needs the data stage again, the second belongs to
    /// the match.
    /// </summary>
    public void Set(string name, object value)
    {
        if (!declarations.TryGetValue(name, out var d)) throw new KeyNotFoundException($"no setting {name}");
        if (d.Scope != SettingScope.User) throw new InvalidOperationException($"{name} is a {d.Scope.ToString().ToLowerInvariant()} setting; only user settings change while the mods run");
        if (value.GetType() != d.Default.GetType()) throw new ArgumentException($"{name} takes a {d.Default.GetType().Name}, not a {value.GetType().Name}");
        values[name] = value;
        Changed?.Invoke(name);
    }

    /// <summary>
    /// Raised with a setting's name after <see cref="Set"/>. A mod that subscribes unsubscribes in <c>OnUnload</c>.
    /// </summary>
    public event Action<string>? Changed;

    /// <summary>
    /// The startup settings and their values, in name order: part of a mod set's identity in multiplayer (mods.md §9.1).
    /// </summary>
    public IEnumerable<(string Name, string Value)> Startup() =>
        declarations.Values.Where(d => d.Scope == SettingScope.Startup).OrderBy(d => d.Name, StringComparer.Ordinal)
            .Select(d => (d.Name, Convert.ToString(values.GetValueOrDefault(d.Name, d.Default), CultureInfo.InvariantCulture) ?? ""));
}
