using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The values of the mod set's <see cref="SettingScope.Match"/> settings that one match runs with (docs/remake/mods.md §6.2,
/// §10): simulation state. A match takes them from the settings when it is set up (the profile's values, which the options
/// set outside a match), a loaded save and a replayed command log from what they recorded (<see cref="MatchIdentity.MatchSettings"/>;
/// a file of before match settings starts with each setting's default). During the match only the command
/// <see cref="SetMatchSetting"/> changes one, at its tick on every machine (<see cref="World.SetMatchSetting"/>, which emits
/// <see cref="MatchSettingChanged"/>).
/// <para>
/// Simulation code reads a value through <see cref="Get{T}"/> when it needs it, or declares it on a game rule: a bool match
/// setting as the rule's switch (<see cref="RuleAttribute.Setting"/>) or a parameter (<see cref="MatchSettingAttribute"/>), which
/// the rule set keeps current. The values enter the world's checksum: those of the rules' switches and parameters through the
/// rule set's fingerprint of the layers that run (<see cref="RuleSet.WriteChecksum"/>), every other one by its value
/// (<see cref="WriteChecksum"/>); a mod set without match settings adds nothing.
/// </para>
/// </summary>
[ModApi]
public sealed class MatchSettings
{
    readonly SortedDictionary<string, SettingDeclaration> declarations = new(StringComparer.Ordinal);
    readonly Dictionary<string, object> values = new(StringComparer.Ordinal);

    MatchSettings(IEnumerable<SettingDeclaration> declared)
    {
        foreach (var d in declared) declarations[d.Name] = d;
    }

    /// <summary>
    /// The match settings of a mod set with the settings' current values (<see cref="ModSettings.Value"/>: the profile's, which
    /// a new match starts with), or with their declared defaults (<paramref name="defaults"/>: a save or a log that records none).
    /// None without <paramref name="settings"/>.
    /// </summary>
    public static MatchSettings From(ModSettings? settings, bool defaults = false)
    {
        var declared = settings?.OfScope(SettingScope.Match).ToList() ?? new List<SettingDeclaration>();
        var m = new MatchSettings(declared);
        if (!defaults)
            foreach (var d in declared) m.values[d.Name] = settings!.Value(d.Name);
        return m;
    }

    /// <summary>
    /// The declarations, in name order (ordinal).
    /// </summary>
    public IEnumerable<SettingDeclaration> Declarations => declarations.Values;

    public int Count => declarations.Count;

    public bool Has(string name) => declarations.ContainsKey(name);

    public SettingDeclaration? Find(string name) => declarations.GetValueOrDefault(name);

    /// <summary>
    /// A setting's value in this match (its full name, <c>&lt;mod id&gt;.&lt;name&gt;</c>); a <c>KeyNotFoundException</c> for
    /// a name no mod of the set declares as a match setting.
    /// </summary>
    public T Get<T>(string name) where T : notnull => (T)Value(name);

    public object Value(string name) =>
        values.TryGetValue(name, out var v) ? v
        : declarations.TryGetValue(name, out var d) ? d.Default
        : throw new KeyNotFoundException($"no match setting {name}");

    /// <summary>
    /// Every setting with its value as text (<see cref="SettingValue.Format"/>), in name order: what a save and a command log record.
    /// </summary>
    public IReadOnlyList<(string Name, string Value)> Record =>
        declarations.Keys.Select(n => (n, SettingValue.Format(Value(n)))).ToList();

    /// <summary>
    /// Whether <paramref name="text"/> is a value of the match setting <paramref name="name"/>: null and the value when it is,
    /// else the reason (<c>unknown-setting</c>, <c>bad-value</c>, <c>out-of-range</c>).
    /// </summary>
    public string? Check(string name, string text, out object? value)
    {
        value = null;
        if (!declarations.TryGetValue(name, out var d)) return "unknown-setting";
        if (d.Parse(text) is not { } v) return "bad-value";
        if (!d.Accepts(v)) return "out-of-range";
        value = v;
        return null;
    }

    /// <summary>
    /// Takes the values a save or a log recorded; returns what did not apply (a setting this mod set does not declare, a
    /// value that does not parse or fit), each as a message: those keep their current value.
    /// </summary>
    public IReadOnlyList<string> Apply(IEnumerable<(string Name, string Value)> record)
    {
        var problems = new List<string>();
        foreach (var (name, text) in record)
        {
            if (Check(name, text, out var v) is { } why)
                problems.Add(why == "unknown-setting"
                    ? $"the match setting {name}={text} is declared by no mod of this set: ignored"
                    : $"the match setting {name}={text} is no value of it here ({why}): it keeps {SettingValue.Format(Value(name))}");
            else Set(name, v!);
        }
        return problems;
    }

    /// <summary>
    /// Raised with a setting's name after its value changed (the rule set of a world updates its switches and parameters).
    /// </summary>
    internal event Action<string>? ValueChanged;

    internal void Set(string name, object value)
    {
        if (values.TryGetValue(name, out var old) && old.Equals(value)) return;
        values[name] = value;
        ValueChanged?.Invoke(name);
    }

    /// <summary>
    /// The values that no game rule reads as its switch or parameter (<paramref name="readByRules"/>: those enter through the
    /// rule set's fingerprint), as name and value in name order; nothing when there are none, so a mod set without match
    /// settings keeps the original's checksum.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w, IReadOnlySet<string> readByRules)
    {
        foreach (var name in declarations.Keys)
        {
            if (readByRules.Contains(name)) continue;
            w.String(name);
            w.String(SettingValue.Format(Value(name)));
        }
    }
}

/// <summary>
/// A match setting changed during the match (<see cref="World.SetMatchSetting"/>), at the tick of its command on every machine:
/// <paramref name="Name"/> is the setting's full name, <paramref name="Value"/> the new value as text
/// (<see cref="SettingValue.Format"/>). The presentation and the mods react to it (<c>MatchContext.Events</c>).
/// </summary>
[ModApi]
public sealed record MatchSettingChanged(string Name, string Value) : SimEvent;

/// <summary>
/// Changes a match setting of the running match (<see cref="MatchSettings"/>; docs/remake/mods.md §6.2: "set by the host"):
/// the setting's full name and its new value as text. Like every command it runs at a tick boundary on every machine, is
/// logged and replayed, so a switch of the refined mode or any mod's match setting takes effect at the same tick everywhere.
/// <para>
/// Who may send it: the session itself (sender −1: what a network host's transport queues, as the net tick length) and, in a
/// match without network (<see cref="MatchSetup.Network"/> false), the local player. [TODO] a network match's host seat:
/// the setup names none yet, so a player's change is refused there.
/// </para>
/// </summary>
[GameCommand("engine.matchsetting")]
public sealed record SetMatchSetting(string Name, string Value) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (ctx.Sender >= 0 && ctx.World.Setup.Network) return CommandResult.Refused("not-the-host");
        return ctx.World.MatchSettings.Check(Name, Value, out _) is { } why ? CommandResult.Refused(why) : CommandResult.Ok;
    }

    public void Execute(CommandContext ctx)
    {
        ctx.World.MatchSettings.Check(Name, Value, out var value);
        ctx.World.SetMatchSetting(Name, value!);
    }
}
