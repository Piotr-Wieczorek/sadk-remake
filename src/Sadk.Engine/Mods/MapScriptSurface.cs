namespace Sadk.Engine.Mods;

/// <summary>
/// What a map's C# script is compiled with (docs/remake/map-editor.md §6.2), as the mods of a set register it through
/// <see cref="ModContext.MapScripts"/>; <see cref="MapScriptRules"/> checks a script against it. The engine knows no base game
/// here: core.game registers its namespaces and its <c>MapScript</c> class as any mod registers its own.
/// <list type="bullet">
/// <item><description>the <b>usings</b>: the namespaces every file of a script sees without a <c>using</c>, besides the SDK's
/// implicit ones (the project file the map editor writes beside the files names them too);</description></item>
/// <item><description>the <b>base classes</b> a script's class derives from, each with its <b>triggers</b>: the methods that take
/// a method of the script by its name, never a lambda, since a save names it;</description></item>
/// <item><description>the <b>mods' own</b>: types a script may not declare, derive from or carry, since a match fixes them
/// before it starts (systems, game commands, slots and their implementations, entry points, Lua tables; the engine's own are in
/// every surface, a mod adds its own).</description></item>
/// </list>
/// A surface belongs to its mod set and goes with it; what is registered twice is kept once.
/// <code><![CDATA[
/// // OnLoad of a mod that offers maps a base class of its own
/// ctx.MapScripts.AddUsing("Vikings.Scripting");
/// ctx.MapScripts.AddBaseClass(typeof(VikingMapScript), "AfterRaid", "EveryRaid");
/// ctx.MapScripts.AddModsOwn(typeof(RaidPlanAttribute), "a raid plan");
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MapScriptSurface
{
    readonly List<string> usings = new();
    readonly List<(string Type, IReadOnlyList<string> Triggers)> baseClasses = new();
    readonly List<(string Type, string What)> modsOwn = new()
    {
        // the engine's own: what a match fixes before it starts
        ("Sadk.Engine.Simulation.SimSystemAttribute", "a system of the tick"),
        ("Sadk.Engine.Simulation.SimSystem", "a system of the tick"),
        ("Sadk.Engine.Simulation.GameCommandAttribute", "a game command"),
        ("Sadk.Engine.Simulation.IGameCommand", "a game command"),
        ("Sadk.Engine.Simulation.SlotAttribute", "a slot"),
        ("Sadk.Engine.Simulation.SlotImplementationAttribute", "a slot's implementation"),
        ("Sadk.Engine.Simulation.GameRuleAttribute", "a game rule"),
        ("Sadk.Engine.Simulation.RuleAttribute", "a game rule's layer"),
        ("Sadk.Engine.Simulation.NamedAttribute", "a named implementation"),
        ("Sadk.Engine.Simulation.ComponentTypeAttribute", "a component type"),
        ("Sadk.Engine.Simulation.PlacementRuleAttribute", "a placement rule"),
        (typeof(IMod).FullName!, "a mod's entry point"),
        (typeof(IClientMod).FullName!, "a mod's entry point"),
        (typeof(Lua.LuaLibrary).FullName!, "a table of Lua functions"),
    };

    /// <summary>
    /// The namespaces every file of a script sees, in the order they were added.
    /// </summary>
    public IReadOnlyList<string> Usings => usings;

    /// <summary>
    /// The classes a script derives from, by full name, each with its triggers, in the order they were added.
    /// </summary>
    public IReadOnlyList<(string Type, IReadOnlyList<string> Triggers)> BaseClasses => baseClasses;

    /// <summary>
    /// The types a script may not declare, derive from or carry as an attribute, by full name, with what each declares.
    /// </summary>
    public IReadOnlyList<(string Type, string What)> ModsOwn => modsOwn;

    /// <summary>
    /// A namespace every file of a script sees without a <c>using</c>.
    /// </summary>
    public void AddUsing(string space)
    {
        if (string.IsNullOrWhiteSpace(space)) throw new ArgumentException("a using names a namespace");
        if (!usings.Contains(space)) usings.Add(space);
    }

    /// <summary>
    /// A class a script's class may derive from: a class that implements <see cref="Simulation.IMapScript"/>, with the names of
    /// its methods that take a method of the script (a timer, a wait, a handler), which a script must pass by name.
    /// </summary>
    public void AddBaseClass(Type type, params string[] triggers)
    {
        if (!type.IsClass || !typeof(Simulation.IMapScript).IsAssignableFrom(type))
            throw new ArgumentException($"{type.FullName} is no class that implements IMapScript");
        var name = type.FullName!;
        int i = baseClasses.FindIndex(b => b.Type == name);
        var all = (i < 0 ? Array.Empty<string>() : baseClasses[i].Triggers).Concat(triggers).Distinct(StringComparer.Ordinal).ToList();
        if (i < 0) baseClasses.Add((name, all));
        else baseClasses[i] = (name, all);
    }

    /// <summary>
    /// A type a script may not declare, derive from or carry as an attribute (<paramref name="what"/> says what it declares, as in
    /// "a raid plan"): a mod's own extension point that a match fixes before it starts.
    /// </summary>
    public void AddModsOwn(Type type, string what)
    {
        var name = type.FullName!;
        if (!modsOwn.Exists(m => m.Type == name)) modsOwn.Add((name, what));
    }

    /// <summary>
    /// The triggers of the base class of that full name, or null when it is none.
    /// </summary>
    public IReadOnlyList<string>? TriggersOf(string type) => baseClasses.Find(b => b.Type == type).Triggers;

    /// <summary>
    /// What the surface is, as one line: a compiled script depends on it, so the build cache keys on it.
    /// </summary>
    public string Fingerprint =>
        $"usings {string.Join(",", usings)}; bases {string.Join(",", baseClasses.Select(b => $"{b.Type}({string.Join(" ", b.Triggers)})"))}; "
        + $"mods' own {string.Join(",", modsOwn.Select(m => m.Type))}";
}
