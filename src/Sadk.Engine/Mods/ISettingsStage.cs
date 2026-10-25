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
/// A mod's settings declarations (mods.md §6.2), made in the settings stage, before the data stage, and where the options show
/// them: a section of the mod's own (<see cref="ModSettings.Section"/>) in a tab it names, an engine's or any mod's, or a tab of
/// its own (<see cref="ModSettings.Tab"/>); without either, its settings get a tab of its own under its title.
/// <code><![CDATA[
/// public void Declare(ModSettings s)
/// {
///     s.Section("vikings", "!vikings.options", tab: "game");   // into core.game's GAME tab
///     s.Bool("richFisheries", true, SettingScope.Startup);
///     s.Section("vikingsCamera", "!vikings.camera", tab: "keys");
///     s.Float("shakeOnRaid", 0.5f, 0f, 1f, SettingScope.User);
/// }
/// ]]></code>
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

    // ── where the settings show (mods.md §6.2) ──

    readonly List<string> mods = new();
    readonly List<ModOptionsTab> tabs = new();
    readonly List<ModOptionsSection> sections = new();
    ModOptionsSection? currentSection;
    bool unlisted;

    /// <summary>
    /// The mods in the order they declared their settings or were named (<see cref="SetTitle"/>): the load order.
    /// </summary>
    public IReadOnlyList<string> Mods => mods;

    /// <summary>
    /// The options tabs the mods add (<see cref="Tab"/>), in the order they were added.
    /// </summary>
    public IReadOnlyList<ModOptionsTab> Tabs => tabs;

    /// <summary>
    /// The options sections the mods' settings stand in (<see cref="Section"/>), in the order they were opened; each lists its
    /// settings in their declaration order.
    /// </summary>
    public IReadOnlyList<ModOptionsSection> Sections => sections;

    /// <summary>
    /// Adds a tab of the current mod's own to the options, after the engine's tabs and those of the mods loaded before
    /// (<paramref name="titleKey"/> a text key, or a title as it is shown). Any mod may put a section into it by its id.
    /// </summary>
    public void Tab(string id, string titleKey)
    {
        if (id.Length == 0) throw new ArgumentException("a tab needs an id");
        if (tabs.Any(t => t.Id == id)) throw new InvalidOperationException($"options tab {id} added twice");
        tabs.Add(new ModOptionsTab(CurrentMod, id, titleKey));
    }

    /// <summary>
    /// Opens a section of the current mod's own: the settings it declares next, up to the end of its settings stage or the next
    /// <see cref="Section"/> or <see cref="Unlisted"/>, stand in it. <paramref name="tab"/> names the tab it is inserted into (an
    /// engine tab such as <c>graphics</c>, <c>keys</c>, <c>interface</c>, or any mod's); null, or a tab no loaded mod adds, puts it
    /// on a tab of the mod's own under its title. <paramref name="titleKey"/> null titles it by the mod's title.
    /// <paramref name="advanced"/>: shown only while the advanced graphics are switched on (for graphics settings beside the
    /// engine's).
    /// </summary>
    public void Section(string id, string? titleKey = null, string? tab = null, bool advanced = false)
    {
        if (id.Length == 0) throw new ArgumentException("a section needs an id");
        unlisted = false;
        currentSection = sections.FirstOrDefault(s => s.ModId == CurrentMod && s.Id == id);
        if (currentSection is not null) return;
        currentSection = new ModOptionsSection(CurrentMod, id, titleKey, tab, advanced);
        sections.Add(currentSection);
    }

    /// <summary>
    /// The settings the current mod declares next, up to the end of its settings stage or the next <see cref="Section"/>, are
    /// stored and read as any but shown in no section of the options.
    /// </summary>
    public void Unlisted()
    {
        unlisted = true;
        currentSection = null;
    }

    // a declared setting into the open section, or the mod's default one (its id, on a tab of its own)
    void Place(string modId, string name)
    {
        if (unlisted) return;
        if (currentSection is null)
        {
            var id = modId.Length > 0 ? modId : "settings";
            currentSection = sections.FirstOrDefault(s => s.ModId == modId && s.Id == id);
            if (currentSection is null) sections.Add(currentSection = new ModOptionsSection(modId, id, null, null, false));
        }
        currentSection.Add(name);
    }

    void Named(string modId)
    {
        if (modId.Length > 0 && !mods.Contains(modId)) mods.Add(modId);
    }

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
        Named(modId);
        currentSection = null;
        unlisted = false;
        try { stage.Declare(this); }
        finally
        {
            CurrentMod = "";
            currentSection = null;
            unlisted = false;
        }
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
        Place(CurrentMod, full);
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
    public void SetTitle(string modId, string title)
    {
        titles[modId] = title;
        Named(modId);
    }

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

/// <summary>
/// A tab a mod adds to the options (<see cref="ModSettings.Tab"/>): its id, by which any mod puts a section into it, and its
/// title (a text key, or a title as it is shown).
/// </summary>
public sealed record ModOptionsTab(string ModId, string Id, string TitleKey);

/// <summary>
/// A section of a mod's settings in the options (<see cref="ModSettings.Section"/>): its id, its title (null: the mod's title),
/// the tab it is inserted into (null: a tab of the mod's own), whether it shows only with the advanced graphics, and its
/// settings' full names in their declaration order.
/// </summary>
public sealed class ModOptionsSection
{
    readonly List<string> settings = new();

    internal ModOptionsSection(string modId, string id, string? titleKey, string? tab, bool advanced)
    {
        ModId = modId;
        Id = id;
        TitleKey = titleKey;
        Tab = tab;
        Advanced = advanced;
    }

    public string ModId { get; }
    public string Id { get; }
    public string? TitleKey { get; }
    public string? Tab { get; }
    public bool Advanced { get; }
    public IReadOnlyList<string> Settings => settings;

    internal void Add(string name) => settings.Add(name);
}
