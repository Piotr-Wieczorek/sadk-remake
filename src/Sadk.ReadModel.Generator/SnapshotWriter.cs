using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Sadk.ReadModel.Generator;

/// <summary>
/// Reads one <c>[Published]</c> interface and writes its snapshot and publisher (<see cref="ReadModelGenerator"/>).
/// </summary>
static class SnapshotWriter
{
    static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    const string ViewList = "global::" + ReadModelGenerator.Namespace + ".ViewList";

    enum Shape { Value, List, Nested }

    sealed class Copied
    {
        public Shape Shape;
        public string Field = "";
        public string Type = "";        // the member's type as declared
        public string Element = "";     // a list's element type
        public string Snapshot = "";    // a nested view's snapshot class
        public bool ListIsViewList;
        public bool NonNullReference;
    }

    public static GeneratorOutput Write(INamedTypeSymbol view, AttributeData attribute, Compilation compilation, CancellationToken ct)
    {
        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        string hint = view.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "").Replace('<', '_').Replace('>', '_') + ".ReadModel.g.cs";
        if (view.TypeKind != TypeKind.Interface || view.IsGenericType || view.ContainingType is not null || view.ContainingNamespace.IsGlobalNamespace)
        {
            diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.NotAView, view.Locations.FirstOrDefault(), view.Name));
            return new GeneratorOutput(hint, null, diagnostics.ToImmutable());
        }
        string ns = view.ContainingNamespace.ToDisplayString();
        string name = SnapshotName(view);
        string baseName = name.Substring(0, name.Length - "Snapshot".Length);
        string viewType = view.ToDisplayString(Full);
        string access = view.DeclaredAccessibility == Accessibility.Public ? "public" : "internal";
        var kinds = attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Array
            ? attribute.ConstructorArguments[0].Values.Select(v => v.Value as string).Where(v => v is not null).ToList()
            : new List<string?>();
        bool publisher = !attribute.NamedArguments.Any(a => a.Key == "Publisher" && a.Value.Value is false);
        var handWritten = compilation.GetTypeByMetadataName(ns + "." + name);

        var fields = new StringBuilder();
        var members = new StringBuilder();
        var copy = new StringBuilder();
        var publicNames = new HashSet<string>();
        int n = 0;
        foreach (var iface in new[] { view }.Concat(view.AllInterfaces))
        {
            ct.ThrowIfCancellationRequested();
            string ifaceType = iface.ToDisplayString(Full);
            string live = iface.Equals(view, SymbolEqualityComparer.Default) ? "live" : $"(({ifaceType})live)";
            foreach (var member in iface.GetMembers())
            {
                if (member.IsStatic || IsHandWritten(handWritten, member)) continue;
                var where = member.Locations.FirstOrDefault(l => l.IsInSource) ?? view.Locations.FirstOrDefault();
                switch (member)
                {
                    case IPropertySymbol p when p.IsIndexer:
                        diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.Parameterised, where, iface.Name, "this[]", name));
                        break;
                    case IPropertySymbol p when p.SetMethod is not null:
                        diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.Writable, where, iface.Name, p.Name, "settable", name));
                        break;
                    case IPropertySymbol p when p.GetMethod is not null:
                        if (Classify(p.Type, out var c, out var why))
                        {
                            c.Field = "_" + LowerFirst(p.Name) + "_" + ++n;
                            bool isPublic = publicNames.Add(p.Name);
                            WriteProperty(fields, members, copy, c, p, ifaceType, live, isPublic);
                            if (c.Shape == Shape.List && !c.ListIsViewList && !IsIndexed(p.Type))
                                diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.Enumerated, where, iface.Name, p.Name, p.Type.Name));
                        }
                        else diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.Uncopyable, where, iface.Name, p.Name, p.Type.ToDisplayString(), why, name));
                        break;
                    case IMethodSymbol m when m.MethodKind == MethodKind.Ordinary:
                        if (!m.IsAbstract)
                        {
                            diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.DefaultBody, where, iface.Name, m.Name));
                            break;
                        }
                        WriteMethod(view, iface, m, ifaceType, live, name, where, fields, members, copy, publicNames, diagnostics, ref n);
                        break;
                    case IEventSymbol e:
                        diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.Writable, where, iface.Name, e.Name, "an event", name));
                        break;
                }
            }
        }

        var s = new StringBuilder();
        s.AppendLine("// <auto-generated/> by Sadk.ReadModel.Generator (docs/remake/sim-boundary.md §4.4)");
        s.AppendLine("#nullable enable");
        s.AppendLine("#pragma warning disable CS1591");
        s.Append("namespace ").Append(ns).AppendLine();
        s.AppendLine("{");
        s.AppendLine("    /// <summary>");
        s.Append("    /// A published copy of <see cref=\"").Append(view.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).AppendLine("\"/>, written by the read model's");
        s.AppendLine("    /// generator: refilled in place by <c>CopyFrom</c> at a tick boundary, read by the main thread while its frame is shown.");
        s.AppendLine("    /// </summary>");
        s.AppendLine("    [global::System.CodeDom.Compiler.GeneratedCode(\"Sadk.ReadModel.Generator\", \"1.0\")]");
        s.Append("    ").Append(access).Append(" sealed partial class ").Append(name).Append(" : global::").Append(ReadModelGenerator.Namespace)
            .Append(".FrameSnapshot, ").Append(viewType).AppendLine();
        s.AppendLine("    {");
        s.Append(fields);
        s.Append(members);
        s.AppendLine("        /// <summary>");
        s.AppendLine("        /// Copies the live view into this snapshot, reusing its lists: on the thread that holds the world, at a tick boundary.");
        s.AppendLine("        /// </summary>");
        s.Append("        public void CopyFrom(").Append(viewType).AppendLine(" live)");
        s.AppendLine("        {");
        s.Append(copy);
        s.AppendLine("            CopyMore(live);");
        s.AppendLine("        }");
        s.AppendLine();
        s.AppendLine("        // what a hand-written part of the snapshot copies besides the generated members");
        s.Append("        partial void CopyMore(").Append(viewType).AppendLine(" live);");
        s.AppendLine("    }");
        if (publisher)
        {
            s.AppendLine();
            s.AppendLine("    /// <summary>");
            s.Append("    /// The read model's publisher of <see cref=\"").Append(view.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).AppendLine("\"/>, written by its generator.");
            s.AppendLine("    /// </summary>");
            s.Append("    [global::").Append(ReadModelGenerator.Namespace).AppendLine(".ViewPublisher]");
            s.AppendLine("    [global::System.CodeDom.Compiler.GeneratedCode(\"Sadk.ReadModel.Generator\", \"1.0\")]");
            s.Append("    ").Append(access).Append(" sealed class ").Append(baseName).Append("Publisher : global::").Append(ReadModelGenerator.Namespace)
                .Append(".ViewPublisher<").Append(viewType).Append(", global::").Append(ns).Append('.').Append(name).AppendLine(">");
            s.AppendLine("    {");
            s.Append("        public ").Append(baseName).Append("Publisher() : base(")
                .Append(string.Join(", ", kinds.Select(k => "\"" + k!.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""))).AppendLine(") { }");
            s.AppendLine();
            s.Append("        public override void Copy(").Append(viewType).Append(" live, global::").Append(ns).Append('.').Append(name)
                .AppendLine(" into) => into.CopyFrom(live);");
            s.AppendLine("    }");
        }
        s.AppendLine("}");
        return new GeneratorOutput(hint, s.ToString(), diagnostics.ToImmutable());
    }

    static void WriteProperty(StringBuilder fields, StringBuilder members, StringBuilder copy, Copied c, IPropertySymbol p, string ifaceType,
        string live, bool isPublic)
    {
        string get = $"{ifaceType}.{p.Name}";
        switch (c.Shape)
        {
            case Shape.Value:
                fields.Append("        private ").Append(c.Type).Append(' ').Append(c.Field).AppendLine(" = default!;");
                if (isPublic) members.Append("        /// <inheritdoc/>\n        public ").Append(c.Type).Append(' ').Append(p.Name);
                else members.Append("        ").Append(c.Type).Append(' ').Append(get);
                members.Append(" { get { CheckFrame(); return ").Append(c.Field).AppendLine("; } }");
                copy.Append("            ").Append(c.Field).Append(" = ").Append(live).Append('.').Append(p.Name).AppendLine(";");
                break;
            case Shape.List:
                string list = $"{ViewList}<{c.Element}>";
                fields.Append("        private readonly ").Append(list).Append(' ').Append(c.Field).AppendLine(" = new();");
                if (isPublic)
                {
                    members.Append("        /// <inheritdoc/>\n        public ").Append(list).Append(' ').Append(p.Name).Append(" { get { CheckFrame(); return ")
                        .Append(c.Field).AppendLine("; } }");
                    if (!c.ListIsViewList) members.Append("        ").Append(c.Type).Append(' ').Append(get).Append(" => ").Append(p.Name).AppendLine(";");
                }
                else members.Append("        ").Append(c.Type).Append(' ').Append(get).Append(" { get { CheckFrame(); return ").Append(c.Field).AppendLine("; } }");
                copy.Append("            ").Append(c.Field).Append(".CopyFrom(").Append(live).Append('.').Append(p.Name).AppendLine(");");
                break;
            case Shape.Nested:
                fields.Append("        private readonly ").Append(c.Snapshot).Append(' ').Append(c.Field).AppendLine("Store = new();");
                fields.Append("        private ").Append(c.Snapshot).Append("? ").Append(c.Field).AppendLine(";");
                if (isPublic) members.Append("        /// <inheritdoc/>\n        public ").Append(c.Type).Append(' ').Append(p.Name);
                else members.Append("        ").Append(c.Type).Append(' ').Append(get);
                members.Append(" { get { CheckFrame(); return ").Append(c.Field).Append(c.NonNullReference ? "!" : "").AppendLine("; } }");
                copy.Append("            { var v = ").Append(live).Append('.').Append(p.Name).Append("; if (v is null) ").Append(c.Field)
                    .Append(" = null; else { ").Append(c.Field).Append("Store.CopyFrom(v); ").Append(c.Field).Append(" = ").Append(c.Field).AppendLine("Store; } }");
                break;
        }
    }

    // a method whose every parameter is an int published over a count: its answers as a table
    static void WriteMethod(INamedTypeSymbol view, INamedTypeSymbol iface, IMethodSymbol m, string ifaceType, string live, string snapshot,
        Location? where, StringBuilder fields, StringBuilder members, StringBuilder copy, HashSet<string> publicNames,
        ImmutableArray<Diagnostic>.Builder diagnostics, ref int n)
    {
        var counts = new List<string>();
        foreach (var parameter in m.Parameters)
        {
            var over = parameter.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == ReadModelGenerator.PublishedOverAttribute);
            if (over is null || parameter.Type.SpecialType != SpecialType.System_Int32 || parameter.RefKind != RefKind.None || m.IsGenericMethod || m.ReturnsVoid || m.ReturnsByRef || m.ReturnsByRefReadonly)
            {
                diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.Parameterised, where, iface.Name, m.Name, snapshot));
                return;
            }
            string count = over.ConstructorArguments.Length > 0 ? over.ConstructorArguments[0].Value as string ?? "" : "";
            var countProperty = new[] { view }.Concat(view.AllInterfaces).SelectMany(i => i.GetMembers(count)).OfType<IPropertySymbol>()
                .FirstOrDefault(p => !p.IsIndexer && p.Type.SpecialType == SpecialType.System_Int32 && p.GetMethod is not null);
            if (countProperty is null)
            {
                diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.BadRange, where, iface.Name, m.Name, parameter.Name, count));
                return;
            }
            counts.Add($"(({countProperty.ContainingType.ToDisplayString(Full)})live).{count}");
        }
        if (m.Parameters.Length == 0)
        {
            diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.Parameterised, where, iface.Name, m.Name, snapshot));
            return;
        }
        bool copyable = Classify(m.ReturnType, out var c, out var why);
        if (!copyable || c.Shape != Shape.Value)
        {
            diagnostics.Add(Diagnostic.Create(ReadModelDiagnostics.Uncopyable, where, iface.Name, m.Name, m.ReturnType.ToDisplayString(),
                copyable ? "a table holds values or shared references, not lists or views" : why, snapshot));
            return;
        }
        string field = "_" + LowerFirst(m.Name) + "_" + ++n;
        int d = m.Parameters.Length;
        fields.Append("        private ").Append(c.Type).Append("[] ").Append(field).Append(" = global::System.Array.Empty<").Append(c.Type).AppendLine(">();");
        fields.Append("        private int ").Append(string.Join(", ", Enumerable.Range(0, d).Select(i => $"{field}_n{i}"))).AppendLine(";");
        string parameters = string.Join(", ", m.Parameters.Select(p => $"int {p.Name}"));
        string signature = $"{m.Name}({parameters})";
        if (publicNames.Add(m.Name + "/" + d)) members.Append("        /// <inheritdoc/>\n        public ").Append(c.Type).Append(' ').Append(signature);
        else members.Append("        ").Append(c.Type).Append(' ').Append(ifaceType).Append('.').Append(signature);
        members.AppendLine();
        members.AppendLine("        {");
        members.AppendLine("            CheckFrame();");
        for (int i = 0; i < d; i++)
        {
            string p = m.Parameters[i].Name;
            members.Append("            if ((uint)").Append(p).Append(" >= (uint)").Append(field).Append("_n").Append(i)
                .Append(") throw new global::System.ArgumentOutOfRangeException(nameof(").Append(p).Append("), ").Append(p)
                .Append(", \"the published table holds 0 to \" + (").Append(field).Append("_n").Append(i).AppendLine(" - 1));");
        }
        members.Append("            return ").Append(field).Append('[').Append(Index(m.Parameters.Select(p => p.Name).ToList(), field)).AppendLine("];");
        members.AppendLine("        }");
        copy.AppendLine("            {");
        for (int i = 0; i < d; i++)
            copy.Append("                int n").Append(i).Append(" = global::System.Math.Max(0, ").Append(counts[i]).AppendLine(");");
        copy.Append("                int size = ").Append(string.Join(" * ", Enumerable.Range(0, d).Select(i => "n" + i))).AppendLine(";");
        copy.Append("                if (").Append(field).Append(".Length < size) ").Append(field).Append(" = new ").Append(ElementArray(c.Type)).AppendLine(";");
        for (int i = 0; i < d; i++) copy.Append("                ").Append(field).Append("_n").Append(i).Append(" = n").Append(i).AppendLine(";");
        string indent = "                ";
        for (int i = 0; i < d; i++)
        {
            copy.Append(indent).Append("for (int i").Append(i).Append(" = 0; i").Append(i).Append(" < n").Append(i).Append("; i").Append(i).AppendLine("++)");
            indent += "    ";
        }
        var loops = Enumerable.Range(0, d).Select(i => "i" + i).ToList();
        copy.Append(indent).Append(field).Append('[').Append(Index(loops, field, local: true)).Append("] = ").Append(live).Append('.').Append(m.Name)
            .Append('(').Append(string.Join(", ", loops)).AppendLine(");");
        copy.AppendLine("            }");
    }

    // the flat index of a table cell: ((i0 * n1 + i1) * n2 + i2) ...
    static string Index(IReadOnlyList<string> names, string field, bool local = false)
    {
        string index = names[0];
        for (int i = 1; i < names.Count; i++) index = $"({index}) * {(local ? "n" + i : field + "_n" + i)} + {names[i]}";
        return index;
    }

    // "T[size]" for "new": an element type with its nullable mark ("global::X?[size]") is valid as it is
    static string ElementArray(string type) => $"{type}[size]";

    static bool IsHandWritten(INamedTypeSymbol? handWritten, ISymbol member)
    {
        if (handWritten is null) return false;
        foreach (var existing in handWritten.GetMembers())
        {
            if (existing.IsImplicitlyDeclared) continue;
            bool explicitly = existing switch
            {
                IPropertySymbol p => p.ExplicitInterfaceImplementations.Any(x => SymbolEqualityComparer.Default.Equals(x, member)),
                IMethodSymbol m => m.ExplicitInterfaceImplementations.Any(x => SymbolEqualityComparer.Default.Equals(x, member)),
                IEventSymbol e => e.ExplicitInterfaceImplementations.Any(x => SymbolEqualityComparer.Default.Equals(x, member)),
                _ => false,
            };
            if (explicitly) return true;
            if (existing.Name != member.Name) continue;
            if (member is IPropertySymbol && existing is IPropertySymbol) return true;
            if (member is IEventSymbol && existing is IEventSymbol) return true;
            if (member is IMethodSymbol target && existing is IMethodSymbol method && method.Parameters.Length == target.Parameters.Length
                && method.Parameters.Zip(target.Parameters, (a, b) => SymbolEqualityComparer.Default.Equals(a.Type, b.Type)).All(x => x))
                return true;
        }
        return false;
    }

    static bool Classify(ITypeSymbol type, out Copied copied, out string why)
    {
        copied = new Copied { Type = type.ToDisplayString(Full), NonNullReference = type.IsReferenceType && type.NullableAnnotation != NullableAnnotation.Annotated };
        why = "";
        if (type is INamedTypeSymbol named && named.IsGenericType && IsListType(named, out bool isViewList))
        {
            var element = named.TypeArguments[0];
            if (!Shareable(element, 0, out why))
            {
                why = "its elements are not copied: " + why;
                return false;
            }
            copied.Shape = Shape.List;
            copied.Element = element.ToDisplayString(Full);
            copied.ListIsViewList = isViewList;
            return true;
        }
        if (type.TypeKind == TypeKind.Interface && HasAttribute(type, ReadModelGenerator.PublishedAttribute))
        {
            copied.Shape = Shape.Nested;
            var t = (INamedTypeSymbol)type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
            copied.Snapshot = "global::" + t.ContainingNamespace.ToDisplayString() + "." + SnapshotName(t);
            return true;
        }
        if (Shareable(type, 0, out why))
        {
            copied.Shape = Shape.Value;
            return true;
        }
        return false;
    }

    static bool IsListType(INamedTypeSymbol type, out bool isViewList)
    {
        string definition = type.OriginalDefinition.ToDisplayString();
        isViewList = definition == ReadModelGenerator.Namespace + ".ViewList<T>";
        return isViewList || definition is "System.Collections.Generic.IEnumerable<T>" or "System.Collections.Generic.IReadOnlyList<T>"
            or "System.Collections.Generic.IReadOnlyCollection<T>";
    }

    static bool IsIndexed(ITypeSymbol type) => type.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IReadOnlyList<T>";

    // whether a frame may hold a value of the type: a value of plain data, a string, or a reference never changed
    static bool Shareable(ITypeSymbol type, int depth, out string why)
    {
        why = "";
        if (type is ITypeParameterSymbol) { why = "a type parameter"; return false; }
        if (type is IArrayTypeSymbol) { why = "an array is changed in place: declare ViewList<T> or IReadOnlyList<T>"; return false; }
        if (type.IsRefLikeType) { why = "a span cannot be kept: publish the grid as a PublishedGrid or the values as a ViewList<T>"; return false; }
        if (type.SpecialType == SpecialType.System_String || type.TypeKind == TypeKind.Enum) return true;
        if (HasAttribute(type, ReadModelGenerator.SharedAttribute)) return true;
        if (type.ToDisplayString() == "System.Type") return true;
        if (type.IsValueType)
        {
            if (type.SpecialType != SpecialType.None) return true;
            if (type is INamedTypeSymbol n && n.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T) return Shareable(n.TypeArguments[0], depth, out why);
            if (depth > 4) return true;
            foreach (var member in type.GetMembers())
            {
                if (member.IsStatic) continue;
                ITypeSymbol? inner = member switch
                {
                    IFieldSymbol f => f.Type,
                    IPropertySymbol p when !p.IsIndexer && p.DeclaredAccessibility == Accessibility.Public => p.Type,
                    _ => null,
                };
                if (inner is null || SymbolEqualityComparer.Default.Equals(inner, type)) continue;
                if (!Shareable(inner, depth + 1, out var innerWhy))
                {
                    why = $"its member {member.Name} is of type {inner.ToDisplayString()} ({innerWhy})";
                    return false;
                }
            }
            return true;
        }
        why = "a frame would share a live object; publish its interface, mark the type [SharedWithFrames] if its instances never change";
        return false;
    }

    static bool HasAttribute(ITypeSymbol type, string attribute)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (t.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == attribute)) return true;
        return type.AllInterfaces.Any(i => i.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == attribute));
    }

    static string SnapshotName(INamedTypeSymbol view)
    {
        string name = view.Name;
        if (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1])) name = name.Substring(1);
        return name + "Snapshot";
    }

    static string LowerFirst(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
}
