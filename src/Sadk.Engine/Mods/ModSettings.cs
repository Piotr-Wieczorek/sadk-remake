using System.Reflection;
using Sadk.Engine.Settings;

namespace Sadk.Engine.Mods;

/// <summary>
/// The settings of a mod set: declarations and current values (from the profile; defaults otherwise). A name is
/// <c>&lt;mod id&gt;.&lt;name&gt;</c>.
/// </summary>
public sealed class ModSettings
{
    readonly Dictionary<string, SettingDescriptor> declarations = new(StringComparer.Ordinal);
    readonly Dictionary<string, object> values = new(StringComparer.Ordinal);
    // the settings declared while unlisted (Unlisted, ModSettingAttribute.Unlisted): stored, but in no options section and no
    // set-up's slot column
    readonly HashSet<string> unlistedNames = new(StringComparer.Ordinal);
    internal string CurrentMod { get; set; } = "";

    public IReadOnlyCollection<SettingDescriptor> Declarations => declarations.Values;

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
    [ModApi]
    public void Tab(string id, string titleKey)
    {
        if (id.Length == 0) throw new ArgumentException("a tab needs an id");
        if (tabs.Any(t => t.Id == id)) throw new InvalidOperationException($"options tab {id} added twice");
        tabs.Add(new ModOptionsTab(CurrentMod, id, titleKey));
    }

    /// <summary>
    /// Opens a section of the current mod's own: the settings it declares next, up to the end of its settings stage or the next
    /// <see cref="Section"/> or <see cref="Unlisted"/>, stand in it. <paramref name="tab"/> names the tab it is inserted into (an
    /// engine tab: <c>display</c>, <c>graphics</c>, <c>audio</c>, <c>keys</c>, <c>game</c>; or any mod's); null, or a tab no loaded
    /// mod adds, puts it on a tab of the mod's own under its title. <paramref name="titleKey"/> null titles it by the mod's title.
    /// </summary>
    [ModApi]
    public void Section(string id, string? titleKey = null, string? tab = null)
    {
        if (id.Length == 0) throw new ArgumentException("a section needs an id");
        unlisted = false;
        currentSection = sections.FirstOrDefault(s => s.ModId == CurrentMod && s.Id == id);
        if (currentSection is not null) return;
        currentSection = new ModOptionsSection(CurrentMod, id, titleKey, tab);
        sections.Add(currentSection);
    }

    /// <summary>
    /// The settings the current mod declares next, up to the end of its settings stage or the next <see cref="Section"/>, are
    /// stored and read as any but shown in no section of the options, and a slot setting in no set-up's slot column
    /// (<see cref="IsListed"/>).
    /// </summary>
    [ModApi]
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
            if (currentSection is null) sections.Add(currentSection = new ModOptionsSection(modId, id, null, null));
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
    [ModApi]
    public bool Has(string name) => declarations.ContainsKey(name);

    /// <summary>
    /// A setting's declaration, or null.
    /// </summary>
    public SettingDescriptor? Find(string name) => declarations.GetValueOrDefault(name);

    /// <summary>
    /// Whether a declared setting is shown where its scope is chosen: a user, startup or match setting in an options section, a
    /// slot setting in the match set-ups' slot column (the free game's and a room's rows). False for one declared
    /// <see cref="Unlisted"/> (<see cref="ModSettingAttribute.Unlisted"/>), which the mod's own screens set, and for a name no mod
    /// declares.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool IsListed(string name) => declarations.ContainsKey(name) && !unlistedNames.Contains(name);

    /// <summary>
    /// A mod's settings stage as the mod set runs it (mods.md §6.2, step 4 of §6.1): the stages the mod added in <c>OnLoad</c>
    /// (<see cref="ModContext.AddSettingsStage"/>), in their order, then what its code declares by attribute
    /// (<see cref="DeclareAttributes"/>).
    /// </summary>
    public void DeclareMod(string modId, IEnumerable<Assembly> code, IEnumerable<ISettingsStage>? stages = null) =>
        DeclareMod(modId, code.SelectMany(a => AssemblyTypes.LoadableTypes(a)), stages);

    // the classes whose attributes were declared, by the mod they were declared for: a class's attributes are its settings'
    // one declaration, so a second pass over the same class (a simulation catalog built from the set's code,
    // SimulationCatalog.Build) finds them declared and declares nothing again. By name, not by type: the settings outlive an
    // unloaded set, and a type held here would keep its mod's code loaded
    readonly HashSet<(string Mod, string Type)> declaredTypes = new();

    static string KeyOf(Type t) => t.AssemblyQualifiedName ?? t.FullName ?? t.Name;

    /// <summary>
    /// <see cref="DeclareMod(string, IEnumerable{Assembly}, IEnumerable{ISettingsStage})"/> over the classes given (a tool's or a
    /// test's selection of a mod's code). A class whose attributes this object declared for the mod before is the same
    /// declaration and is passed over (<c>SimulationCatalog.Build</c> declares the attribute settings of its sources this way, which
    /// a mod set's settings hold already); a class that declares nothing is passed over too.
    /// </summary>
    public void DeclareMod(string modId, IEnumerable<Type> types, IEnumerable<ISettingsStage>? stages = null)
    {
        foreach (var stage in stages ?? Array.Empty<ISettingsStage>()) Declare(modId, stage);
        Named(modId);
        var fresh = types.Distinct().Where(t => !declaredTypes.Contains((modId, KeyOf(t))) && DeclaresAny(t)).ToList();
        if (fresh.Count == 0) return;
        foreach (var t in fresh) declaredTypes.Add((modId, KeyOf(t)));
        Declare(modId, new AttributeStage(fresh));
    }

    // a class with a tab, a section or a setting with a default (its own or a property's)
    static bool DeclaresAny(Type t) =>
        t.IsDefined(typeof(OptionsTabAttribute), false) || t.IsDefined(typeof(OptionsSectionAttribute), false)
        || t.GetCustomAttributes<ModSettingAttribute>(false).Any(a => a.Default is not null)
        || t.GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Any(p => p.GetCustomAttributes<ModSettingAttribute>(false).Any(a => a.Default is not null));

    /// <summary>
    /// The stage the engine writes from a mod's attributes.
    /// </summary>
    sealed class AttributeStage(IReadOnlyList<Type> types) : ISettingsStage
    {
        public void Declare(ModSettings settings) => settings.DeclareAttributes(types);
    }

    /// <summary>
    /// Declares what a mod's code declares by attribute (<see cref="ModSettingAttribute"/> with a default,
    /// <see cref="OptionsTabAttribute"/>, <see cref="OptionsSectionAttribute"/>), for the mod whose stage runs: first the tabs of
    /// every class, then their sections, then the settings, the classes in the order of their full names, a class's own
    /// attributes before its properties' (in their order in the source), stably by <see cref="ModSettingAttribute.Order"/>. A
    /// property's default must have the property's type; an <see cref="ModSettingAttribute.Unlisted"/> setting stands in no
    /// section.
    /// </summary>
    /// <exception cref="ArgumentException">a default of another type than its property's, or of no setting type</exception>
    void DeclareAttributes(IReadOnlyList<Type> code)
    {
        var types = code.Distinct().OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        foreach (var t in types)
            foreach (var tab in t.GetCustomAttributes<OptionsTabAttribute>(false))
                Tab(tab.Id, tab.Title ?? TitleOf(CurrentMod));
        foreach (var t in types)
            foreach (var place in t.GetCustomAttributes<OptionsSectionAttribute>(false))
                Section(place.Id, place.Title, place.Tab);
        var found = new List<(ModSettingAttribute Attribute, string Where)>();
        foreach (var t in types)
        {
            foreach (var a in t.GetCustomAttributes<ModSettingAttribute>(false))
                if (a.Default is not null) found.Add((a, t.FullName!));
            foreach (var p in t.GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                         .OrderBy(p => p.MetadataToken))
                foreach (var a in p.GetCustomAttributes<ModSettingAttribute>(false))
                {
                    if (a.Default is null) continue;
                    // a slot setting's property takes a value per slot: an IReadOnlyList of the default's type
                    var takes = a.Scope == SettingScope.Slot ? typeof(IReadOnlyList<>).MakeGenericType(a.Default.GetType()) : a.Default.GetType();
                    if (takes != p.PropertyType)
                        throw new ArgumentException(a.Scope == SettingScope.Slot
                            ? $"{t.FullName}.{p.Name}: the slot setting {a.Name}'s property takes an IReadOnlyList<{a.Default.GetType().Name}>, not a {p.PropertyType.Name}"
                            : $"{t.FullName}.{p.Name}: the default of the setting {a.Name} is a {a.Default.GetType().Name}, the property a {p.PropertyType.Name}");
                    found.Add((a, $"{t.FullName}.{p.Name}"));
                }
        }
        foreach (var (a, where) in found.OrderBy(f => f.Attribute.Order))
        {
            var type = a.Default!.GetType();
            if (!SettingValue.IsSettingType(type)) throw new ArgumentException($"{where}: the setting {a.Name}'s default is a {type.Name}, which is no setting type");
            var choices = type.IsEnum ? System.Enum.GetNames(type) : a.Choices;
            if (choices is { Length: > 0 } && !choices.Contains(SettingValue.Format(a.Default)))
                throw new ArgumentException($"{where}: the setting {a.Name}'s default {SettingValue.Format(a.Default)} is none of its choices");
            // the section it names, or the mod's own (Place), or none
            unlisted = false;
            currentSection = null;
            if (a.Unlisted) unlisted = true;
            else if (a.Section is { } section) Section(section);
            var slot = a as Simulation.SlotSettingAttribute;
            if (slot?.Entries is { Length: > 0 } && type != typeof(string))
                throw new ArgumentException($"{where}: the slot setting {a.Name} names the entries of {slot.Entries}, so its default is a string (none of them: empty)");
            Declare(a.Name, a.Default, a.Scope, a.Description, choices, a.Min, a.Max, slot?.Entries is { Length: > 0 } kind ? kind : null,
                slot?.ComputerOnly ?? false);
        }
    }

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

    [ModApi]
    public void Bool(string name, bool @default, SettingScope scope, string description = "") => Declare(name, @default, scope, description);
    [ModApi]
    public void Int(string name, int @default, SettingScope scope, string description = "") => Declare(name, @default, scope, description);
    [ModApi]
    public void Float(string name, float @default, SettingScope scope, string description = "") => Declare(name, @default, scope, description);
    [ModApi]
    public void Double(string name, double @default, SettingScope scope, string description = "") => Declare(name, @default, scope, description);
    [ModApi]
    public void String(string name, string @default, SettingScope scope, string description = "") => Declare(name, @default, scope, description);

    /// <summary>
    /// A whole number within <paramref name="min"/> .. <paramref name="max"/> (a slider in the options panel).
    /// </summary>
    [ModApi]
    public void Int(string name, int @default, int min, int max, SettingScope scope, string description = "") =>
        Declare(name, @default, scope, description, min: min, max: max);

    /// <summary>
    /// A number within <paramref name="min"/> .. <paramref name="max"/> (a slider in the options panel).
    /// </summary>
    [ModApi]
    public void Float(string name, float @default, float min, float max, SettingScope scope, string description = "") =>
        Declare(name, @default, scope, description, min: min, max: max);

    /// <summary>
    /// A number within <paramref name="min"/> .. <paramref name="max"/> (a slider in the options panel).
    /// </summary>
    [ModApi]
    public void Double(string name, double @default, double min, double max, SettingScope scope, string description = "") =>
        Declare(name, @default, scope, description, min: min, max: max);

    /// <summary>
    /// A value of an enum, kept in the profile by its name (a combo box in the options panel of the enum's defined values;
    /// each value's label is the text key <c>!&lt;full name&gt;.&lt;value&gt;</c> where a table has it, as a
    /// <see cref="Choice"/>'s).
    /// </summary>
    [ModApi]
    public void Enum<T>(string name, T @default, SettingScope scope, string description = "") where T : struct, System.Enum =>
        Declare(name, @default, scope, description, System.Enum.GetNames<T>());

    /// <summary>
    /// A text that is one of <paramref name="choices"/> (a combo box in the options panel; each choice's label is the text key
    /// <c>!&lt;full name&gt;.&lt;choice&gt;</c> where a table has it).
    /// </summary>
    [ModApi]
    public void Choice(string name, string @default, IReadOnlyList<string> choices, SettingScope scope, string description = "")
    {
        if (!choices.Contains(@default)) throw new ArgumentException($"setting {name}: the default {@default} is none of its choices");
        Declare(name, @default, scope, description, choices.ToArray());
    }

    void Declare(string name, object @default, SettingScope scope, string description, IReadOnlyList<string>? choices = null,
                 double min = double.NaN, double max = double.NaN, string? entries = null, bool computerOnly = false)
    {
        var full = name.Contains('.') ? name : $"{CurrentMod}.{name}";
        // a mod declares in its own namespace only: a dotted name of another mod's id would take that mod's setting
        if (CurrentMod.Length > 0 && !full.StartsWith(CurrentMod + ".", StringComparison.Ordinal))
            throw new ArgumentException($"setting {full}: a setting of mod {CurrentMod} is named {CurrentMod}.<name>");
        var d = new SettingDescriptor(CurrentMod, full, scope, @default, description, choices, min, max)
        {
            TextKey = "!" + full, Entries = entries, ComputerOnly = computerOnly,
        };
        if (!d.Accepts(@default)) throw new ArgumentException($"setting {full}: the default is outside its range");
        if (!declarations.TryAdd(full, d)) throw new InvalidOperationException($"setting {full} declared twice");
        if (unlisted) unlistedNames.Add(full);
        // a slot setting is chosen slot by slot in the match set-up, not in the options
        if (scope != SettingScope.Slot) Place(CurrentMod, full);
    }

    /// <summary>
    /// Values from the profile, as text; ones that do not parse to the declared type keep the default. A slot setting has no value
    /// here (its values are each match set-up's): a stored one is left out.
    /// </summary>
    public void SetValues(IEnumerable<(string Name, string Value)> stored)
    {
        foreach (var (name, text) in stored)
        {
            if (!declarations.TryGetValue(name, out var d) || d.Scope == SettingScope.Slot) continue;
            if (d.Parse(text) is { } v && d.Accepts(v)) values[name] = v;
        }
    }

    /// <summary>
    /// A <see cref="SettingScope.Startup"/> or <see cref="SettingScope.User"/> setting's current value (its default when none
    /// was stored). A <see cref="SettingScope.Match"/> setting is refused: a running match reads its own values
    /// (<c>World.MatchSettings</c>, the same on every machine), and the value the next match starts with is
    /// <see cref="GetMatchDefault{T}"/>; the profile's value read in the simulation would differ between peers. A
    /// <see cref="SettingScope.Slot"/> setting is refused too: its values are each match set-up's.
    /// </summary>
    /// <exception cref="KeyNotFoundException">no setting of that name is declared</exception>
    /// <exception cref="InvalidOperationException">the setting is a match or a slot setting</exception>
    [ModApi]
    public T Get<T>(string name) where T : notnull => (T)Value(name);

    /// <summary>
    /// A <see cref="SettingScope.Startup"/> or <see cref="SettingScope.User"/> setting's current value (its default when none
    /// was stored); a <see cref="SettingScope.Match"/> setting is refused, as by <see cref="Get{T}"/>, and so is a
    /// <see cref="SettingScope.Slot"/> setting, whose values are each match set-up's (<c>World.MatchSettings.SlotValue</c>).
    /// </summary>
    /// <exception cref="KeyNotFoundException">no setting of that name is declared</exception>
    /// <exception cref="InvalidOperationException">the setting is a match or a slot setting</exception>
    [ModApi]
    public object Value(string name)
    {
        var d = Declaration(name);
        if (d.Scope == SettingScope.Match)
            throw new InvalidOperationException($"{name} is a match setting: a match reads World.MatchSettings, the next match's value is GetMatchDefault");
        if (d.Scope == SettingScope.Slot)
            throw new InvalidOperationException($"{name} is a slot setting: its values are the match set-up's (MatchSlot.Values), a match reads World.MatchSettings.SlotValue");
        return Stored(d);
    }

    /// <summary>
    /// The value a <see cref="SettingScope.Match"/> setting has for the next match (the profile's, its default when none was
    /// stored): what the match setup offers and a new match starts with. A running match reads <c>World.MatchSettings</c>.
    /// </summary>
    /// <exception cref="KeyNotFoundException">no setting of that name is declared</exception>
    /// <exception cref="InvalidOperationException">the setting is no match setting</exception>
    [ModApi(Since = "0.3")]
    public T GetMatchDefault<T>(string name) where T : notnull => (T)MatchDefault(name);

    /// <summary>
    /// The value a <see cref="SettingScope.Match"/> setting has for the next match, as <see cref="GetMatchDefault{T}"/>.
    /// </summary>
    /// <exception cref="KeyNotFoundException">no setting of that name is declared</exception>
    /// <exception cref="InvalidOperationException">the setting is no match setting</exception>
    [ModApi(Since = "0.3")]
    public object MatchDefault(string name)
    {
        var d = Declaration(name);
        if (d.Scope != SettingScope.Match) throw new InvalidOperationException($"{name} is a {d.Scope.ToString().ToLowerInvariant()} setting, not a match setting");
        return Stored(d);
    }

    SettingDescriptor Declaration(string name) =>
        declarations.TryGetValue(name, out var d) ? d : throw new KeyNotFoundException($"no setting {name}");

    object Stored(SettingDescriptor d) => values.TryGetValue(d.Name, out var v) ? v : d.Default;

    /// <summary>
    /// The declarations of one scope, in name order.
    /// </summary>
    public IEnumerable<SettingDescriptor> OfScope(SettingScope scope) =>
        declarations.Values.Where(d => d.Scope == scope).OrderBy(d => d.Name, StringComparer.Ordinal);

    /// <summary>
    /// Changes a <see cref="SettingScope.User"/> setting while the mods run (the options screen), or the value of a
    /// <see cref="SettingScope.Match"/> setting that the next match starts with (a running match keeps its own,
    /// <c>World.MatchSettings</c>, which only its command changes); the game keeps it in the profile. A startup setting cannot
    /// change here: it needs the data stage again (<see cref="SetPending"/>); nor can a slot setting, whose values are each match
    /// set-up's (<c>MatchSlot.Values</c>).
    /// </summary>
    [ModApi]
    public void Set(string name, object value)
    {
        if (!declarations.TryGetValue(name, out var d)) throw new KeyNotFoundException($"no setting {name}");
        if (d.Scope == SettingScope.Startup) throw new InvalidOperationException($"{name} is a startup setting; it changes for the next load of the mods (SetPending)");
        if (d.Scope == SettingScope.Slot) throw new InvalidOperationException($"{name} is a slot setting; its values are the match set-up's (MatchSlot.Values)");
        if (value.GetType() != d.Default.GetType()) throw new ArgumentException($"{name} takes a {d.Default.GetType().Name}, not a {value.GetType().Name}");
        if (!d.Accepts(value)) throw new ArgumentException($"{name}: {SettingValue.Format(value)} is outside its choices or range");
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
        if (!d.Accepts(value)) throw new ArgumentException($"{name}: {SettingValue.Format(value)} is outside its choices or range");
        pending[name] = value;
        Changed?.Invoke(name);
    }

    /// <summary>
    /// The value a setting has from the next load on, of any scope: a startup setting's kept new value
    /// (<see cref="SetPending"/>), else its stored value (a match setting's: the one the next match starts with).
    /// </summary>
    public object NextValue(string name) => pending.TryGetValue(name, out var v) ? v : Stored(Declaration(name));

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
    [ModApi]
    public event Action<string>? Changed;

    /// <summary>
    /// The startup settings and their values, in name order: part of a mod set's identity in multiplayer (mods.md §9.1).
    /// </summary>
    public IEnumerable<(string Name, string Value)> Startup() =>
        declarations.Values.Where(d => d.Scope == SettingScope.Startup).OrderBy(d => d.Name, StringComparer.Ordinal)
            .Select(d => (d.Name, SettingValue.Format(values.GetValueOrDefault(d.Name, d.Default))));
}
