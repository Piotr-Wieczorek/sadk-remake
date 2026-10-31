using System.Globalization;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Engine.Content;

/// <summary>
/// One parameter of a <see cref="SlotUse"/>: a name and its value as written.
/// </summary>
[ModApi]
public sealed record SlotParameter(string Name, string Value);

/// <summary>
/// A definition's use of code registered by name, with parameters (mods.md §14.1): a building's placement rule
/// (<c>&lt;Rule use="placement.nearWater" distance="6"/&gt;</c>), a work behaviour. <see cref="Use"/> names the
/// registration, <see cref="Parameters"/> are strings in their written order, and <see cref="Children"/> are nested uses in
/// their written order (the steps of <c>work.steps</c>: <c>&lt;Find shore="8"/&gt;</c>, each a name and its parameters, and
/// children of its own); the code reads and checks all of them itself (<see cref="Int"/>, the contract's
/// <see cref="ISlotUseCheck.CheckParameters"/>). The registry walks them, so a use enters the registry checksum; an
/// empty use (no name, no parameters, no children) behind an <see cref="OmitWhenEmptyAttribute"/> field, and a use without
/// children, leave a record's canonical form as it was.
/// <para>
/// In XML definitions any element mapped to a <c>SlotUse</c> reads its <c>use</c> attribute as the name, every other
/// attribute as a parameter and every child element as a child: the element's name is the child's name, its attributes the
/// child's parameters, its child elements the child's children.
/// </para>
/// </summary>
[ModApi]
public sealed class SlotUse : Freezable
{
    string use = "";

    public SlotUse() { }

    public SlotUse(string use, params (string Name, string Value)[] parameters)
    {
        this.use = use;
        foreach (var (name, value) in parameters) SetParameter(name, value);
    }

    /// <summary>
    /// The name the code is registered under.
    /// </summary>
    public string Use { get => use; set => Set(ref use, value); }

    /// <summary>
    /// The parameters in their written order; a name appears at most once (<see cref="SetParameter"/>).
    /// </summary>
    public DefList<SlotParameter> Parameters { get; } = new();

    /// <summary>
    /// The nested uses in their written order; <see cref="Use"/> of a child is its name (in XML the element's name).
    /// </summary>
    [OmitWhenEmpty]
    public DefList<SlotUse> Children { get; } = new();

    /// <summary>
    /// Where the use was written (<c>file:line</c>, as the XML loader names it), for the load's errors; null for a use made in
    /// code or copied from a parent definition. Not part of the definition: the registry does not walk it.
    /// </summary>
    [RegistryIgnore]
    public string? Source { get; init; }

    /// <summary>
    /// Sets a parameter: replaces the value of a name it has (names compare without case), else appends it.
    /// </summary>
    public void SetParameter(string name, string value)
    {
        for (int i = 0; i < Parameters.Count; i++)
            if (string.Equals(Parameters[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                Parameters[i] = new SlotParameter(Parameters[i].Name, value);
                return;
            }
        Parameters.Add(new SlotParameter(name, value));
    }

    /// <summary>
    /// The value of a parameter (names compare without case), or null.
    /// </summary>
    public string? Get(string name)
    {
        foreach (var p in Parameters)
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }

    /// <summary>
    /// A parameter as an integer (invariant culture); <c>fallback</c> when the use does not state it. A value that is no
    /// integer throws a <see cref="FormatException"/> naming the parameter; code that reads a use checks it once when the
    /// use is bound (a placement rule's <c>CheckParameters</c>).
    /// </summary>
    public int Int(string name, int fallback)
    {
        var v = Get(name);
        if (v is null) return fallback;
        return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)
            ? i
            : throw new FormatException($"{Use}: parameter {name}=\"{v}\" is not an integer");
    }

    public override string ToString() =>
        Parameters.Count == 0 ? Use : $"{Use}({string.Join(", ", Parameters.Select(p => $"{p.Name}={p.Value}"))})";

    /// <summary>
    /// The use as an XML element without its children (<c>&lt;Find shore="8"/&gt;</c>), as errors name a child.
    /// </summary>
    public string ToElement() =>
        $"<{Use}{string.Concat(Parameters.Select(p => $" {p.Name}=\"{p.Value}\""))}/>";
}

/// <summary>
/// A list of uses each named by its element in XML definitions, as a use's children are: <c>&lt;Rows&gt;&lt;Bar value="{Yeast}"/&gt;</c>
/// is the use <c>Bar</c> with the parameter <c>value</c> (a <c>use</c> attribute names it instead, and <c>&lt;Add use="…"&gt;</c>
/// appends). A plain <c>DefList&lt;SlotUse&gt;</c> (placement rules) wants the <c>use</c> attribute on every item.
/// </summary>
[ModApi]
public sealed class UseList : DefList<SlotUse>;
