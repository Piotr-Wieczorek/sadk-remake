using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Repository;

/// <summary>
/// The API baseline (mod-surface.md §3.1 P4): <c>src/Sdk/api/modapi.txt</c> holds one line per signature of the marked
/// surface of the assemblies <see cref="ModApiSurfaceTests"/> lists: each marked type with its kind, modifiers, base types
/// and the attributes of the game's own it carries (rule and contract names), and each member a mod can see with its
/// modifiers, ref kinds, nullability, default-bodied interface members (<c>default</c>), constant values and enum numbers.
/// The test generates the lines and compares them with the file, so every change of the marked surface is seen in review: an
/// added line fails until the file is written again, and a removed or changed line fails unless
/// <c>src/Sdk/api/breaking.md</c> names it (its replacement and release note beside it); a line that only gained attributes
/// (a view's route, a rule's name) is no break. With the environment variable
/// <c>SADK_API_WRITE=1</c> the test writes the file instead, once every removed line is in <c>breaking.md</c>.
/// </summary>
public class ModApiBaselineTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    static readonly NullabilityInfoContext Nullability = new();

    static HashSet<Assembly> ours = [];

    /// <summary>
    /// A type as the baseline writes it: its full name (nested types with <c>+</c>), generic arguments in angle brackets, a
    /// nullable reference type or value type with <c>?</c>.
    /// </summary>
    static string Format(Type t, NullabilityInfo? n = null)
    {
        if (t.IsByRef) return Format(t.GetElementType()!, n);
        if (t.IsGenericParameter) return t.Name + (n?.ReadState == NullabilityState.Nullable && !t.IsValueType ? "?" : "");
        if (Nullable.GetUnderlyingType(t) is { } under) return Format(under) + "?";
        string name;
        if (t.IsArray)
            name = Format(t.GetElementType()!, n?.ElementType) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
        else if (t.IsPointer)
            name = Format(t.GetElementType()!) + "*";
        else if (t.IsGenericType)
        {
            var def = t.GetGenericTypeDefinition();
            var full = (def.FullName ?? def.Name);
            var bare = full.Contains('`') ? full[..full.IndexOf('`')] : full;
            var args = t.GetGenericArguments();
            name = $"{bare}<{string.Join(", ", args.Select((a, i) => t.IsGenericTypeDefinition ? a.Name : Format(a, n?.GenericTypeArguments.ElementAtOrDefault(i))))}>";
        }
        else name = t.FullName ?? t.Name;
        return name + (n is { ReadState: NullabilityState.Nullable } && !t.IsValueType ? "?" : "");
    }

    static string Value(object? v) => v switch
    {
        null => "null",
        // one line per signature: a constant's line breaks are written escaped
        string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\"",
        char c => $"'{c}'",
        bool b => b ? "true" : "false",
        // an attribute's type and array arguments: typeof(…) and a bracketed list
        Type t => $"typeof({Format(t)})",
        IReadOnlyCollection<CustomAttributeTypedArgument> list => "[" + string.Join(", ", list.Select(a => Value(a.Value))) + "]",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    static string Parameters(ParameterInfo[] ps) => string.Join(", ", ps.Select(p =>
    {
        var kind = p.ParameterType.IsByRef ? p.IsOut ? "out " : p.IsIn ? "in " : "ref " : "";
        var variadic = p.IsDefined(typeof(ParamArrayAttribute), false) ? "params " : "";
        var dflt = p.HasDefaultValue ? " = " + Value(p.RawDefaultValue is DBNull ? null : p.RawDefaultValue) : "";
        return $"{variadic}{kind}{Format(p.ParameterType, Nullability.Create(p))} {p.Name}{dflt}";
    }));

    /// <summary>
    /// The game's own attributes on a type or member (other than <see cref="ModApiAttribute"/>): they carry rule, contract
    /// and section names, which are part of the surface.
    /// </summary>
    static string Attributes(MemberInfo m)
    {
        var list = m.GetCustomAttributesData()
            .Where(a => ours.Contains(a.AttributeType.Assembly) && a.AttributeType != typeof(ModApiAttribute))
            .Select(a => a.AttributeType.Name[..^"Attribute".Length] + "(" + string.Join(", ",
                a.ConstructorArguments.Select(c => Value(c.Value)).Concat(a.NamedArguments.Select(x => $"{x.MemberName} = {Value(x.TypedValue.Value)}"))) + ")")
            .Order(StringComparer.Ordinal).ToList();
        return list.Count == 0 ? "" : " [" + string.Join(", ", list) + "]";
    }

    static string Access(MethodBase? m) => m is null ? "" : m.IsFamily || m.IsFamilyOrAssembly ? "protected " : "";

    static bool Visible(MethodBase? m) => m is not null && (m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly);

    static string Obsolete(MemberInfo m) =>
        m.GetCustomAttribute<ObsoleteAttribute>(false) is { } o ? $" [obsolete {o.DiagnosticId}]" : "";

    static string TypeLine(Type t)
    {
        string kind = t.IsEnum ? "enum" : t.IsInterface ? "interface" : typeof(Delegate).IsAssignableFrom(t.BaseType) ? "delegate"
            : t.IsValueType ? t.GetMethod("<Clone>$") is null && t.GetMethod("PrintMembers", Declared) is not null ? "record struct" : "struct"
            : t.GetMethod("<Clone>$") is not null ? "record" : "class";
        var mods = t.IsInterface || t.IsValueType || t.IsEnum ? "" : t.IsAbstract && t.IsSealed ? "static " : t.IsAbstract ? "abstract " : t.IsSealed && kind != "delegate" ? "sealed " : "";
        var bases = new List<string>();
        if (t.IsEnum) bases.Add(Format(Enum.GetUnderlyingType(t)));
        else if (t.BaseType is { } b && b != typeof(object) && b != typeof(ValueType) && kind != "delegate") bases.Add(Format(b));
        if (!t.IsEnum && kind != "delegate")
            bases.AddRange(t.GetInterfaces().Where(i => ours.Contains(i.Assembly) || i.IsPublic).Select(i => Format(i)).Order(StringComparer.Ordinal));
        if (kind == "delegate" && t.GetMethod("Invoke") is { } invoke)
            return $"type {mods}{kind} {Format(invoke.ReturnType, Nullability.Create(invoke.ReturnParameter))} {Format(t)}({Parameters(invoke.GetParameters())}){Attributes(t)}{Obsolete(t)}";
        return $"type {mods}{kind} {Format(t)}{(bases.Count > 0 ? " : " + string.Join(", ", bases) : "")}{Attributes(t)}{Obsolete(t)}";
    }

    static string? MemberLine(Type t, MemberInfo m)
    {
        var owner = Format(t);
        switch (m)
        {
            case ConstructorInfo c when Visible(c) && !c.IsStatic:
                return $"{Access(c)}{owner}.ctor({Parameters(c.GetParameters())}){Attributes(c)}{Obsolete(c)}";
            case MethodInfo mi when Visible(mi) && (!mi.IsSpecialName || mi.Name.StartsWith("op_", StringComparison.Ordinal))
                                    && !mi.Name.StartsWith('<') && !mi.IsDefined(typeof(CompilerGeneratedAttribute), false):
            {
                var how = mi.IsStatic ? "static " : t.IsInterface ? mi.IsAbstract ? "" : "default "
                    : mi.IsAbstract ? "abstract " : mi.GetBaseDefinition() != mi ? "override " : mi.IsVirtual && !mi.IsFinal ? "virtual " : "";
                var generic = mi.IsGenericMethodDefinition ? "<" + string.Join(", ", mi.GetGenericArguments().Select(a => a.Name)) + ">" : "";
                var ret = (mi.ReturnType.IsByRef ? "ref " : "") + Format(mi.ReturnType, Nullability.Create(mi.ReturnParameter));
                return $"{Access(mi)}{how}{ret} {owner}.{mi.Name}{generic}({Parameters(mi.GetParameters())}){Attributes(mi)}{Obsolete(mi)}";
            }
            case PropertyInfo p when Visible(p.GetMethod) || Visible(p.SetMethod):
            {
                var any = p.GetMethod ?? p.SetMethod!;
                var how = any.IsStatic ? "static " : t.IsInterface ? any.IsAbstract ? "" : "default "
                    : any.IsAbstract ? "abstract " : any.GetBaseDefinition() != any ? "override " : any.IsVirtual && !any.IsFinal ? "virtual " : "";
                var accessors = new List<string>();
                if (Visible(p.GetMethod)) accessors.Add(Access(p.GetMethod) + "get;");
                if (Visible(p.SetMethod))
                    accessors.Add(Access(p.SetMethod) + (p.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) ? "init;" : "set;"));
                var index = p.GetIndexParameters() is { Length: > 0 } ip ? "[" + Parameters(ip) + "]" : "";
                return $"{how}{Format(p.PropertyType, Nullability.Create(p))} {owner}.{p.Name}{index} {{ {string.Join(" ", accessors)} }}{Attributes(p)}{Obsolete(p)}";
            }
            case FieldInfo f when (f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly) && !f.IsSpecialName:
                if (t.IsEnum) return $"enum {owner}.{f.Name} = {Value(System.Convert.ChangeType(f.GetRawConstantValue(), Enum.GetUnderlyingType(t), CultureInfo.InvariantCulture))}";
                if (f.IsLiteral) return $"{(f.IsFamily || f.IsFamilyOrAssembly ? "protected " : "")}const {Format(f.FieldType)} {owner}.{f.Name} = {Value(f.GetRawConstantValue())}{Obsolete(f)}";
                return $"{(f.IsFamily || f.IsFamilyOrAssembly ? "protected " : "")}{(f.IsStatic ? "static " : "")}{(f.IsInitOnly ? "readonly " : "")}{Format(f.FieldType, Nullability.Create(f))} {owner}.{f.Name}{Attributes(f)}{Obsolete(f)}";
            case EventInfo e when Visible(e.AddMethod):
                return $"{Access(e.AddMethod)}{(e.AddMethod!.IsStatic ? "static " : "")}event {Format(e.EventHandlerType!, Nullability.Create(e))} {owner}.{e.Name}{Obsolete(e)}";
        }
        return null;
    }

    /// <summary>
    /// The baseline's lines: per type in ordinal order of its full name, the type's line (a marked type) or none (an unmarked
    /// type with marked members), then its members' lines in ordinal order.
    /// </summary>
    internal static List<string> Generate()
    {
        ours = ModApiSurfaceTests.Assemblies().ToHashSet();
        var lines = new List<string>();
        foreach (var t in ModApiSurfaceTests.Assemblies().SelectMany(a => a.GetTypes())
                     .Where(t => ModApiSurface.Classify(t) != ApiSurfaceKind.NonPublic).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            bool marked = ModApiSurface.IsMarked(t);
            var members = t.GetMembers(Declared).Where(m => m is not Type && (marked || ModApiSurface.IsMarked(m)))
                           .Select(m => MemberLine(t, m)).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToList();
            if (!marked && members.Count == 0) continue;
            if (marked) lines.Add(TypeLine(t));
            lines.AddRange(members);
        }
        return lines;
    }

    /// <summary>
    /// A line without its attribute block (the <c> [Name(…), …]</c> that <see cref="Attributes"/> writes; an obsolete mark
    /// stays), and the block's attributes.
    /// </summary>
    internal static (string Bare, HashSet<string> Attributes) Split(string line)
    {
        var obsolete = "";
        int o = line.LastIndexOf(" [obsolete ", StringComparison.Ordinal);
        if (o >= 0 && line.EndsWith(']')) { obsolete = line[o..]; line = line[..o]; }
        if (line.EndsWith(']'))
            for (int i = line.IndexOf(" [", StringComparison.Ordinal); i >= 0; i = line.IndexOf(" [", i + 1, StringComparison.Ordinal))
                if (i + 2 < line.Length && char.IsUpper(line[i + 2]) && TopLevel(line[(i + 2)..^1]) is { } parts)
                    return (line[..i] + obsolete, parts.ToHashSet(StringComparer.Ordinal));
        return (line + obsolete, []);
    }

    // an attribute list's entries split at the commas outside brackets and strings; null when it is no such list
    static List<string>? TopLevel(string s)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        bool quoted = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (quoted) { if (c == '\\') i++; else if (c == '"') quoted = false; continue; }
            if (c == '"') quoted = true;
            else if (c is '(' or '[' or '<') depth++;
            else if (c is ')' or ']' or '>' && --depth < 0) return null;
            else if (c == ',' && depth == 0 && i + 1 < s.Length && s[i + 1] == ' ') { parts.Add(s[start..i]); start = i + 2; }
        }
        if (depth != 0 || quoted) return null;
        parts.Add(s[start..]);
        return parts.All(p => p.Length > 0 && char.IsUpper(p[0]) && p.EndsWith(')') && p.IndexOf('(') > 0) ? parts : null;
    }

    /// <summary>
    /// <see cref="Split"/> takes the attribute block off a line and leaves brackets of other kinds and strings alone.
    /// </summary>
    [Fact]
    public void AnAddedAttributeKeepsTheLinesBareForm()
    {
        var (bare, attrs) = Split("type interface A.IView : A.IBase [Asked(), Streamed([typeof(A.Changed), typeof(A.Moved)])] [obsolete SADK0001]");
        Assert.Equal("type interface A.IView : A.IBase [obsolete SADK0001]", bare);
        Assert.Equal(["Asked()", "Streamed([typeof(A.Changed), typeof(A.Moved)])"], attrs.Order(StringComparer.Ordinal));
        // an indexer's and an array's brackets are no attribute block
        const string indexer = "System.Int32[] A.B.Item[System.Int32 i] { get; }";
        Assert.Equal((indexer, 0), (Split(indexer).Bare, Split(indexer).Attributes.Count));
        Assert.Equal("void A.B.C(System.String s = \"x, [Y(\")", Split("void A.B.C(System.String s = \"x, [Y(\") [Slot(\"a, b\")]").Bare);
    }

    [Fact]
    public void TheBaselineEqualsTheMarkedSurface()
    {
        var root = Repo();
        var path = Path.Combine(root, "src", "Sdk", "api", "modapi.txt");
        var breaking = File.ReadAllText(Path.Combine(root, "src", "Sdk", "api", "breaking.md"));
        var expected = Generate();
        var written = File.Exists(path) ? File.ReadAllLines(path).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList() : [];
        var now = expected.ToHashSet(StringComparer.Ordinal);
        var before = written.ToHashSet(StringComparer.Ordinal);
        var removed = written.Where(l => !now.Contains(l)).ToList();
        // a line that only gained attributes (a type's route, a rule's name added) stands for its old form: no break
        var gained = expected.Select(Split).ToLookup(x => x.Bare, x => x.Attributes, StringComparer.Ordinal);
        bool OnlyGained(string old) => Split(old) is var (bare, attrs) && gained[bare].Any(attrs.IsSubsetOf);
        var unlisted = removed.Where(l => !breaking.Contains(l, StringComparison.Ordinal) && !OnlyGained(l)).ToList();
        var added = expected.Where(l => !before.Contains(l)).ToList();
        if (Environment.GetEnvironmentVariable("SADK_API_WRITE") == "1" && unlisted.Count == 0)
        {
            var header = "# The marked surface (ModApiBaselineTests; written with SADK_API_WRITE=1): one line per signature.\n";
            File.WriteAllText(path, header + string.Join("\n", expected) + "\n", new UTF8Encoding(false));
            return;
        }
        var text = new StringBuilder();
        if (unlisted.Count > 0)
            text.Append($"removed or changed lines of the marked surface ({unlisted.Count}): a break, which src/Sdk/api/breaking.md names (the line, its replacement, the release note) before the baseline is written:\n")
                .AppendJoin('\n', unlisted).Append('\n');
        if (added.Count > 0 || removed.Count > 0)
            text.Append($"the baseline differs from the marked surface ({added.Count} added, {removed.Count} removed): review, then write it with SADK_API_WRITE=1.\n")
                .AppendJoin('\n', added.Take(40).Select(l => "+ " + l)).Append(added.Count > 40 ? $"\n… {added.Count - 40} more" : "");
        Assert.True(text.Length == 0, text.ToString());
    }
}
