using System.Globalization;
using System.Reflection;

namespace Sadk.Engine.Intents;

/// <summary>
/// A declared parameter: <c>string</c>, <c>int</c>, <c>float</c> or <c>bool</c>.
/// </summary>
public sealed record ParamDeclaration(string Name, string Type, bool Required, object? Default);

/// <summary>
/// Parameter records (docs/remake/mods.md §11a): a record's constructor parameters are an intent's declared
/// parameters (names in lower case, compared without regard to case); a value without a default that is not nullable
/// is required.
/// </summary>
public static class IntentParams
{
    public static readonly string[] Types = { "string", "int", "float", "bool" };

    public static string? TypeName(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t == typeof(string)) return "string";
        if (t == typeof(int)) return "int";
        if (t == typeof(float)) return "float";
        if (t == typeof(bool)) return "bool";
        return null;
    }

    /// <summary>
    /// The record's constructor: the public one with the most parameters.
    /// </summary>
    public static ConstructorInfo? Constructor(Type record) =>
        record.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();

    /// <summary>
    /// The declarations of a record's parameters; a parameter of another type is an error.
    /// </summary>
    public static List<ParamDeclaration> Declare(Type record)
    {
        var ctor = Constructor(record) ?? throw new InvalidDataException($"{record.FullName} has no public constructor");
        var nullability = new NullabilityInfoContext();
        var list = new List<ParamDeclaration>();
        foreach (var p in ctor.GetParameters())
        {
            var type = TypeName(p.ParameterType)
                       ?? throw new InvalidDataException($"{record.FullName}: parameter {p.Name} is a {p.ParameterType.Name}; intents carry string, int, float and bool");
            bool nullable = Nullable.GetUnderlyingType(p.ParameterType) is not null
                            || (!p.ParameterType.IsValueType && nullability.Create(p).WriteState == NullabilityState.Nullable);
            object? def = p.HasDefaultValue ? p.DefaultValue : null;
            list.Add(new ParamDeclaration(p.Name!.ToLowerInvariant(), type, !p.HasDefaultValue && !nullable, def));
        }
        return list;
    }

    /// <summary>
    /// The record built from an intent whose parameters were already checked and converted.
    /// </summary>
    public static object Create(Type record, Intent intent)
    {
        var ctor = Constructor(record)!;
        var ps = ctor.GetParameters();
        var args = new object?[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            if (intent.Params.TryGetValue(ps[i].Name!, out var v) && Convert(TypeName(ps[i].ParameterType)!, v, out var c)) args[i] = c;
            else args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : null;
        }
        return ctor.Invoke(args);
    }

    public static T Create<T>(Intent intent) where T : class => (T)Create(typeof(T), intent);

    /// <summary>
    /// An event record's values as parameters (its constructor's parameters, read from the properties of the same name).
    /// </summary>
    public static Dictionary<string, object> From(object record)
    {
        var t = record.GetType();
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Constructor(t)?.GetParameters() ?? Array.Empty<ParameterInfo>())
            if (t.GetProperty(p.Name!, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)?.GetValue(record) is { } v)
                result[p.Name!.ToLowerInvariant()] = v;
        return result;
    }

    /// <summary>
    /// A value as a declared type; text is parsed (invariant culture), numbers widen from int to float.
    /// </summary>
    public static bool Convert(string type, object? value, out object? result)
    {
        result = null;
        if (value is null) return false;
        var text = Intent.Text(value);
        switch (type)
        {
            case "string": result = value as string ?? text; return true;
            case "int":
                if (value is int i) { result = i; return true; }
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pi)) { result = pi; return true; }
                return false;
            case "float":
                if (value is float f) { result = f; return true; }
                if (value is int fi) { result = (float)fi; return true; }
                if (value is double d) { result = (float)d; return true; }
                if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var pf)) { result = pf; return true; }
                return false;
            case "bool":
                if (value is bool b) { result = b; return true; }
                if (bool.TryParse(text, out var pb)) { result = pb; return true; }
                return false;
        }
        return false;
    }
}
