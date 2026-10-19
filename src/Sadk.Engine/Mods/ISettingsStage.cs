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

/// <summary>
/// A declared setting: its mod, its full name (<c>&lt;mod id&gt;.&lt;name&gt;</c>), scope, default (whose type is the setting's) and
/// description; a text setting may list its only valid values (<see cref="Choices"/>), a number its range (<see cref="Min"/>,
/// <see cref="Max"/>, NaN for none), which the options panel shows as a combo box or a slider.
/// </summary>
public sealed record SettingDeclaration(string ModId, string Name, SettingScope Scope, object Default, string Description,
                                        IReadOnlyList<string>? Choices = null, double Min = double.NaN, double Max = double.NaN)
{
    /// <summary>
    /// A number with both ends of its range.
    /// </summary>
    public bool HasRange => !double.IsNaN(Min) && !double.IsNaN(Max);

    /// <summary>
    /// Whether a value of the right type is valid: one of the choices, within the range.
    /// </summary>
    public bool Accepts(object value) => value switch
    {
        string t => Choices is not { Count: > 0 } c || c.Contains(t),
        int i => (double.IsNaN(Min) || i >= Min) && (double.IsNaN(Max) || i <= Max),
        float f => (double.IsNaN(Min) || f >= (float)Min) && (double.IsNaN(Max) || f <= (float)Max),
        _ => true,
    };
}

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
    /// Whether a setting of that full name is declared.
    /// </summary>
    public bool Has(string name) => declarations.ContainsKey(name);

    /// <summary>
    /// A setting's declaration, or null.
    /// </summary>
    public SettingDeclaration? Find(string name) => declarations.GetValueOrDefault(name);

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

    /// <summary>
    /// A whole number within <paramref name="min"/> .. <paramref name="max"/> (a slider in the options panel).
    /// </summary>
    public void Int(string name, int @default, int min, int max, SettingScope scope, string description = "") =>
        Declare(name, @default, scope, description, min: min, max: max);

    /// <summary>
    /// A number within <paramref name="min"/> .. <paramref name="max"/> (a slider in the options panel).
    /// </summary>
    public void Float(string name, float @default, float min, float max, SettingScope scope, string description = "") =>
        Declare(name, @default, scope, description, min: min, max: max);

    /// <summary>
    /// A text that is one of <paramref name="choices"/> (a combo box in the options panel; each choice's label is the text key
    /// <c>!&lt;full name&gt;.&lt;choice&gt;</c> where a table has it).
    /// </summary>
    public void Choice(string name, string @default, IReadOnlyList<string> choices, SettingScope scope, string description = "")
    {
        if (!choices.Contains(@default)) throw new ArgumentException($"setting {name}: the default {@default} is none of its choices");
        Declare(name, @default, scope, description, choices.ToArray());
    }

    void Declare(string name, object @default, SettingScope scope, string description, IReadOnlyList<string>? choices = null,
                 double min = double.NaN, double max = double.NaN)
    {
        var full = name.Contains('.') ? name : $"{CurrentMod}.{name}";
        var d = new SettingDeclaration(CurrentMod, full, scope, @default, description, choices, min, max);
        if (!d.Accepts(@default)) throw new ArgumentException($"setting {full}: the default is outside its range");
        if (!declarations.TryAdd(full, d)) throw new InvalidOperationException($"setting {full} declared twice");
    }

    /// <summary>
    /// Values from the profile, as text; ones that do not parse to the declared type keep the default.
    /// </summary>
    public void SetValues(IEnumerable<(string Name, string Value)> stored)
    {
        foreach (var (name, text) in stored)
        {
            if (!declarations.TryGetValue(name, out var d)) continue;
            if (Parse(d, text) is { } v && d.Accepts(v)) values[name] = v;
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
        if (!d.Accepts(value)) throw new ArgumentException($"{name}: {Format(value)} is outside its choices or range");
        values[name] = value;
        Changed?.Invoke(name);
    }

    readonly Dictionary<string, object> pending = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> titles = new(StringComparer.Ordinal);

    /// <summary>
    /// Keeps a new value of a <see cref="SettingScope.Startup"/> setting for the next load of the mods (the options' mods group):
    /// the running value stays, since the data stage and the rules were made from it; the game keeps the value in the profile
    /// (it is raised as <see cref="Changed"/>). <see cref="NextValue"/> shows it.
    /// </summary>
    public void SetPending(string name, object value)
    {
        if (!declarations.TryGetValue(name, out var d)) throw new KeyNotFoundException($"no setting {name}");
        if (d.Scope != SettingScope.Startup) throw new InvalidOperationException($"{name} is a {d.Scope.ToString().ToLowerInvariant()} setting, not a startup setting");
        if (value.GetType() != d.Default.GetType()) throw new ArgumentException($"{name} takes a {d.Default.GetType().Name}, not a {value.GetType().Name}");
        if (!d.Accepts(value)) throw new ArgumentException($"{name}: {Format(value)} is outside its choices or range");
        pending[name] = value;
        Changed?.Invoke(name);
    }

    /// <summary>
    /// The value a setting has from the next load on: a startup setting's kept new value (<see cref="SetPending"/>), else its
    /// current value.
    /// </summary>
    public object NextValue(string name) => pending.TryGetValue(name, out var v) ? v : Value(name);

    /// <summary>
    /// A mod's title (its manifest's), for the options; its id when none was given.
    /// </summary>
    public string TitleOf(string modId) => titles.TryGetValue(modId, out var t) && t.Length > 0 ? t : modId;

    /// <summary>
    /// Records a mod's title (the mod set at its load).
    /// </summary>
    public void SetTitle(string modId, string title) => titles[modId] = title;

    /// <summary>
    /// Raised with a setting's name after <see cref="Set"/> or <see cref="SetPending"/>. A mod that subscribes unsubscribes in <c>OnUnload</c>.
    /// </summary>
    public event Action<string>? Changed;

    /// <summary>
    /// The startup settings and their values, in name order: part of a mod set's identity in multiplayer (mods.md §9.1).
    /// </summary>
    public IEnumerable<(string Name, string Value)> Startup() =>
        declarations.Values.Where(d => d.Scope == SettingScope.Startup).OrderBy(d => d.Name, StringComparer.Ordinal)
            .Select(d => (d.Name, Convert.ToString(values.GetValueOrDefault(d.Name, d.Default), CultureInfo.InvariantCulture) ?? ""));
}
