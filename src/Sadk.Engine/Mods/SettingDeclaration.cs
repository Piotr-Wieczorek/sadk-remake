using Sadk.Engine.Settings;

namespace Sadk.Engine.Mods;

/// <summary>
/// A declared setting: its mod, its full name (<c>&lt;mod id&gt;.&lt;name&gt;</c>), scope, default (whose type is the setting's) and
/// description; a text setting may list its only valid values (<see cref="Choices"/>; an enum setting lists the names of its
/// values), a number its range (<see cref="Min"/>, <see cref="Max"/>, NaN for none), which the options panel shows as a combo
/// box or a slider. Its values are parsed, written and range-checked by the settings codec (<see cref="SettingValue"/>).
/// </summary>
public sealed record SettingDeclaration(string ModId, string Name, SettingScope Scope, object Default, string Description,
                                        IReadOnlyList<string>? Choices = null, double Min = double.NaN, double Max = double.NaN)
{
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
    /// Whether a value of the right type is valid: one of the choices, a finite number within the range.
    /// </summary>
    public bool Accepts(object value) =>
        SettingValue.CheckRange(value, Min, Max) is null
        && (Choices is not { Count: > 0 } c || c.Contains(SettingValue.Format(value)));

    /// <summary>
    /// A value as the profile keeps it, parsed to the setting's type (<see cref="SettingValue.TryParse"/>); null when it is
    /// not one of the type's.
    /// </summary>
    public object? Parse(string text) => SettingValue.TryParse(Type, text, out var v) ? v : null;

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
}
