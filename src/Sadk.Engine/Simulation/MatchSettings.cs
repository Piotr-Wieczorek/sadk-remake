using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The values of the mod set's <see cref="SettingScope.Match"/> settings that one match runs with (docs/remake/mods.md §6.2,
/// §10): simulation state. A match takes them from the settings when it is set up (the profile's values, which the options
/// set outside a match), a loaded save and a replayed command log from what they recorded (<see cref="MatchIdentity.MatchSettings"/>;
/// a file of before match settings starts with each setting's default). They are fixed for the match: nothing changes them
/// while it runs (the maintainer, 2026-11-20: the rules need no switch in a running match); a change in the options applies
/// from the next match.
/// <para>
/// Simulation code reads a value through <see cref="Get{T}"/>, or declares it on a game rule: a bool match setting as the
/// rule's switch (<see cref="RuleAttribute.Setting"/>: the layer is in the match's rule chain or left out) or a parameter
/// (<see cref="MatchSettingAttribute"/>), both decided when the world is made (<see cref="RuleSet.ForMatch"/>). The values enter the world's checksum: those of the rules' switches and parameters through the
/// rule set's fingerprint of the layers that run (<see cref="RuleSet.WriteChecksum"/>), every other one by its value
/// (<see cref="WriteChecksum"/>); a mod set without match settings adds nothing.
/// </para>
/// </summary>
[ModApi]
public sealed class MatchSettings
{
    readonly SortedDictionary<string, SettingDescriptor> declarations = new(StringComparer.Ordinal);
    readonly Dictionary<string, object> values = new(StringComparer.Ordinal);
    readonly SortedDictionary<string, SettingDescriptor> slotDeclarations = new(StringComparer.Ordinal);
    // a slot setting's values by slot (MatchSetup.SlotCount of them), present once a slot holds one of its own
    readonly Dictionary<string, object[]> slotValues = new(StringComparer.Ordinal);

    MatchSettings(IEnumerable<SettingDescriptor> declared, IEnumerable<SettingDescriptor> slots)
    {
        foreach (var d in declared) declarations[d.Name] = d;
        foreach (var d in slots) slotDeclarations[d.Name] = d;
    }

    /// <summary>
    /// The match settings of a mod set with the settings' current values (<see cref="ModSettings.MatchDefault"/>: the profile's, which
    /// a new match starts with), or with their declared defaults (<paramref name="defaults"/>: a save or a log that records none).
    /// The slot settings (<see cref="SettingScope.Slot"/>) start at their defaults in every slot: their values are the set-up's
    /// (<see cref="TakeSlots"/>). None without <paramref name="settings"/>.
    /// </summary>
    public static MatchSettings From(ModSettings? settings, bool defaults = false)
    {
        var declared = settings?.OfScope(SettingScope.Match).ToList() ?? new List<SettingDescriptor>();
        var m = new MatchSettings(declared, settings?.OfScope(SettingScope.Slot) ?? Array.Empty<SettingDescriptor>());
        if (!defaults)
            foreach (var d in declared) m.values[d.Name] = settings!.MatchDefault(d.Name);
        return m;
    }

    /// <summary>
    /// The declarations, in name order (ordinal).
    /// </summary>
    public IEnumerable<SettingDescriptor> Declarations => declarations.Values;

    public int Count => declarations.Count;

    public bool Has(string name) => declarations.ContainsKey(name);

    public SettingDescriptor? Find(string name) => declarations.GetValueOrDefault(name);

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

    void Set(string name, object value) => values[name] = value;

    // ── the slot settings (mod-surface.md P18) ──

    /// <summary>
    /// The declarations of the mod set's slot settings (<see cref="SettingScope.Slot"/>), in name order (ordinal).
    /// </summary>
    [ModApi(Since = "0.4")]
    public IEnumerable<SettingDescriptor> SlotDeclarations => slotDeclarations.Values;

    /// <summary>
    /// The declaration of the slot setting <paramref name="name"/> (its full name), or null when the mod set declares none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public SettingDescriptor? SlotDeclaration(string name) => slotDeclarations.GetValueOrDefault(name);

    /// <summary>
    /// A slot setting's value in slot <paramref name="slot"/> of this match: the set-up's (<see cref="MatchSlot.Values"/>), else
    /// the declared default; a <c>KeyNotFoundException</c> for a name no mod of the set declares as a slot setting.
    /// </summary>
    [ModApi(Since = "0.4")]
    public object SlotValue(string name, int slot) =>
        slotValues.TryGetValue(name, out var v) && (uint)slot < (uint)v.Length ? v[slot]
        : slotDeclarations.TryGetValue(name, out var d) ? d.Default
        : throw new KeyNotFoundException($"no slot setting {name}");

    /// <summary>
    /// A slot setting's values in this match by slot index, <see cref="MatchSetup.SlotCount"/> of them, as an
    /// <c>IReadOnlyList&lt;T&gt;</c> of the setting's type (what a <see cref="SlotSettingAttribute"/> property takes; a new list on
    /// every call); a <c>KeyNotFoundException</c> for a name no mod of the set declares as a slot setting.
    /// </summary>
    [ModApi(Since = "0.4")]
    public System.Collections.IList SlotValues(string name)
    {
        var d = slotDeclarations.TryGetValue(name, out var found) ? found : throw new KeyNotFoundException($"no slot setting {name}");
        var list = Array.CreateInstance(d.Type, MatchSetup.SlotCount);
        for (int i = 0; i < list.Length; i++) list.SetValue(SlotValue(name, i), i);
        return list;
    }

    /// <summary>
    /// A slot setting's values in this match by slot index, as <see cref="SlotValues(string)"/>, typed.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<T> SlotValues<T>(string name) where T : notnull => (T[])SlotValues(name);

    /// <summary>
    /// Takes the slot settings' values of a set-up (<see cref="MatchSlot.Values"/>, slot by slot); returns what did not apply (a
    /// setting this mod set does not declare as a slot setting, a value that does not parse or fit, for a setting of a registry
    /// kind's entries a key <paramref name="registry"/> has no entry of (<see cref="SettingDescriptor.Entries"/>), a slot beyond
    /// <see cref="MatchSetup.SlotCount"/>), each as a message: those slots keep the default.
    /// </summary>
    internal IReadOnlyList<string> TakeSlots(IReadOnlyList<MatchSlot> slots, Registry.Registry? registry = null)
    {
        var problems = new List<string>();
        slotValues.Clear();
        for (int slot = 0; slot < slots.Count; slot++)
            foreach (var (name, text) in slots[slot].Values.OrderBy(v => v.Key, StringComparer.Ordinal))
            {
                if (!slotDeclarations.TryGetValue(name, out var d))
                {
                    problems.Add($"the slot setting {name}={text} of slot {slot} is declared by no mod of this set: ignored");
                    continue;
                }
                if (slot >= MatchSetup.SlotCount)
                {
                    problems.Add($"the slot setting {name}={text} of slot {slot} is beyond the match's {MatchSetup.SlotCount} slots: ignored");
                    continue;
                }
                if (d.Parse(text) is not { } v || !d.Accepts(v)
                    || d.Entries is { } kind && registry is not null && !Registry.SetupChoices.Accepts(registry, kind, d.Format(d.Default), text))
                {
                    problems.Add($"the slot setting {name}={text} of slot {slot} is no value of it here: the slot keeps {SettingValue.Format(d.Default)}");
                    continue;
                }
                if (!slotValues.TryGetValue(name, out var values))
                {
                    values = new object[MatchSetup.SlotCount];
                    Array.Fill(values, d.Default);
                    slotValues[name] = values;
                }
                values[slot] = v;
            }
        var record = new List<(int, string, string)>();
        for (int slot = 0; slot < MatchSetup.SlotCount; slot++)
            foreach (var (name, d) in slotDeclarations)
                if (SettingValue.Format(SlotValue(name, slot)) is var text && text != SettingValue.Format(d.Default))
                    record.Add((slot, name, text));
        slotRecord = record;
        return problems;
    }

    IReadOnlyList<(int Slot, string Name, string Value)> slotRecord = Array.Empty<(int, string, string)>();

    /// <summary>
    /// The slot settings' values that are not the declared default, as slot, name and value (<see cref="SettingValue.Format"/>), by
    /// slot, then name: what the match identity and the checksum record of them (<see cref="MatchIdentity.SlotSettings"/>); empty
    /// when every slot holds the default, so a match without slot values records nothing.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<(int Slot, string Name, string Value)> SlotRecord => slotRecord;

    /// <summary>
    /// The slot settings' values that are not the default (<see cref="SlotRecord"/>) as slot, name and value; nothing when there are
    /// none, so a match without slot values keeps its checksum.
    /// </summary>
    internal void WriteSlotChecksum(ChecksumWriter w)
    {
        for (int i = 0; i < slotRecord.Count; i++)
        {
            var (slot, name, value) = slotRecord[i];
            w.Int32(slot);
            w.String(name);
            w.String(value);
        }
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
