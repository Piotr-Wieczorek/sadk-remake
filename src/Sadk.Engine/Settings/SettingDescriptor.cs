using System.Globalization;
using Sadk.Engine.Mods;

namespace Sadk.Engine.Settings;

/// <summary>
/// What a setting is (docs/remake/mods.md §6.2): the one descriptor behind every store of settings, an engine section's in
/// <c>settings.xml</c> (<see cref="SettingInfo.Descriptor"/>) and a mod's in the profile (<see cref="ModSettings"/>), checked
/// and converted by one codec (<see cref="SettingValue"/>). Its owner (<see cref="OptionsRegistry.Engine"/> or a mod's id), its
/// full name (<c>&lt;mod id&gt;.&lt;name&gt;</c>, an engine setting's <c>&lt;section type&gt;.&lt;property&gt;</c>), scope, default
/// (whose type is the setting's) and description; a text setting may list its only valid values (<see cref="Choices"/>; an
/// enum setting of a mod lists the names of its values), a number its range (<see cref="Min"/>, <see cref="Max"/>, NaN for
/// none), the step of its slider and the numbers the options offer (<see cref="Offered"/>), which the options show as a combo
/// box or a slider.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record SettingDescriptor(string Owner, string Name, SettingScope Scope, object Default, string Description,
                                       IReadOnlyList<string>? Choices = null, double Min = double.NaN, double Max = double.NaN)
{
    /// <summary>
    /// The step a slider moves in (NaN: the options' own choice).
    /// </summary>
    public double Step { get; init; } = double.NaN;

    /// <summary>
    /// The numbers the options offer beside the range (an engine setting's <see cref="SettingAttribute.Choices"/>); null for
    /// none.
    /// </summary>
    public IReadOnlyList<double>? Offered { get; init; }

    /// <summary>
    /// The text key of its label: a mod setting's <c>!&lt;full name&gt;</c>, an engine setting's from its section's prefix.
    /// </summary>
    public string TextKey { get; init; } = "";

    /// <summary>
    /// A slot setting whose values are the keys of a registry kind's entries (<c>SlotSettingAttribute.Entries</c>): the kind;
    /// the default stands for none of them. The registry checks such a value (<see cref="Sadk.Engine.Registry.SetupChoices.Accepts"/>), not
    /// <see cref="Accepts"/>, which sees only its type. Null for any other setting.
    /// </summary>
    [ModApi(Since = "0.4")]
    public string? Entries { get; init; }

    /// <summary>
    /// A computer player's slot setting (<c>SlotSettingAttribute.ComputerOnly</c>): it applies to a computer's slot alone
    /// (<see cref="AppliesTo"/>), the set-ups show it only in a computer's row.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool ComputerOnly { get; init; }

    /// <summary>
    /// Whether a slot of <paramref name="kind"/> can hold a value of this setting: any slot, a setting for computers only
    /// (<see cref="ComputerOnly"/>) a computer's alone. A slot keeps only the values that apply to its kind
    /// (<see cref="Sadk.Engine.Simulation.MatchSlot.Applicable"/>): the set-ups drop the others where a slot's kind changes, and a
    /// world's set-up holds none (a stale one of an older room or save is left out, without a warning).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool AppliesTo(Sadk.Engine.Simulation.SlotKind kind) => !ComputerOnly || kind == Sadk.Engine.Simulation.SlotKind.Computer;

    /// <summary>
    /// The setting's type: its default's (<c>bool</c>, <c>int</c>, <c>float</c>, <c>double</c>, <c>string</c> or an enum).
    /// </summary>
    public Type Type => Default.GetType();

    /// <summary>
    /// A whole number or a fraction.
    /// </summary>
    public bool IsNumber => SettingValue.IsNumber(Type);

    /// <summary>
    /// A number with both ends of its range.
    /// </summary>
    public bool HasRange => !double.IsNaN(Min) && !double.IsNaN(Max);

    /// <summary>
    /// Why a value of the right type is not valid (a number outside the range, not one of the choices), or null.
    /// </summary>
    public string? Check(object value)
    {
        if (SettingValue.CheckRange(value, Min, Max) is { } why) return why;
        if (Choices is { Count: > 0 } c && !c.Contains(SettingValue.Format(value))) return $"not one of {string.Join(", ", c)}";
        return null;
    }

    /// <summary>
    /// Whether a value of the right type is valid: one of the choices, a finite number within the range.
    /// </summary>
    public bool Accepts(object value) => Check(value) is null;

    /// <summary>
    /// A value as a store keeps it, parsed to the setting's type (<see cref="SettingValue.TryParse"/>); null when it is not one
    /// of the type's.
    /// </summary>
    public object? Parse(string text) => SettingValue.TryParse(Type, text, out var v) ? v : null;

    /// <summary>
    /// A value as a store writes it (<see cref="SettingValue.Format"/>).
    /// </summary>
    public string Format(object value) => SettingValue.Format(value);

    /// <summary>
    /// A number as a value of the setting's type (an integer rounded), for a slider or a number field.
    /// </summary>
    public object FromNumber(double v) => SettingValue.FromNumber(Type, v);

    /// <summary>
    /// The value of the <paramref name="index"/>th of <see cref="Choices"/> (for a combo box): the text, or the enum value of
    /// that name.
    /// </summary>
    public object ChoiceValue(int index) => Choices![index] is var name && Type.IsEnum ? Enum.Parse(Type, name) : name;

    /// <summary>
    /// Which of <see cref="Choices"/> a value is; -1 for none.
    /// </summary>
    public int ChoiceIndex(object value) => Choices?.ToList().IndexOf(SettingValue.Format(value)) ?? -1;

    /// <summary>
    /// The descriptor of an engine section's setting (<see cref="SettingsSection"/>): owned by the engine, a user setting
    /// named <c>&lt;section type&gt;.&lt;property&gt;</c>. Its listed numbers are offered; without a range they are its only valid
    /// values.
    /// </summary>
    internal static SettingDescriptor OfSection(string section, string property, object @default, SettingAttribute a, double step, string textKey)
    {
        bool exclusive = a.Choices is { Length: > 0 } && double.IsNaN(a.Min) && double.IsNaN(a.Max);
        return new SettingDescriptor(OptionsRegistry.Engine, $"{section}.{property}", SettingScope.User, @default, "",
            exclusive ? a.Choices!.Select(c => c.ToString(CultureInfo.InvariantCulture)).ToList() : null, a.Min, a.Max)
        {
            Step = step,
            Offered = a.Choices?.Select(c => (double)c).ToList(),
            TextKey = textKey,
        };
    }
}
