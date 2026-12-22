using Mono.Cecil;
using Mono.Cecil.Cil;

/// <summary>
/// The static scan (<c>AllocBench scan</c>): every IL site of the client assemblies that makes managed garbage, or may, with
/// the method, the IL offset and the source line of the nearest sequence point before it.
/// </summary>
static class Scan
{
    static readonly string[] DefaultAssemblies = { "Sadk.Client", "Sadk.Presentation", "Sadk.Game", "Sadk.MainMenu", "Sadk.MapEditor" };

    // Variant's heap-backed contents (docs/remake/performance.md §3.4): a Variant of one of these keeps a disposer
    static readonly HashSet<string> HeapVariantTypes = new(StringComparer.Ordinal)
    {
        "System.String", "Godot.StringName", "Godot.NodePath", "Godot.Callable", "Godot.Signal", "Godot.Rid",
        "Godot.Transform2D", "Godot.Transform3D", "Godot.Basis", "Godot.Projection", "Godot.Aabb",
        "Godot.Collections.Array", "Godot.Collections.Dictionary",
    };

    /// <summary>
    /// The types of a folder's assemblies that have a finalizer, declared or inherited (not <c>System.Object</c>'s): an object
    /// of one costs the finalizer queue as well as its bytes.
    /// </summary>
    public static int Finalizable(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: AllocBench finalizable <assembly folder> <out.txt>");
            return 2;
        }
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(args[0]);
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var memo = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool Has(TypeDefinition? t)
        {
            if (t is null || t.FullName == "System.Object") return false;
            if (memo.TryGetValue(t.FullName, out bool known)) return known;
            bool own = t.Methods.Any(m => m.Name == "Finalize" && m.IsVirtual && !m.HasParameters && !m.IsNewSlot);
            bool r = own || Has(TryResolve(t.BaseType));
            memo[t.FullName] = r;
            return r;
        }
        foreach (var path in Directory.GetFiles(args[0], "*.dll"))
        {
            ModuleDefinition module;
            try { module = ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = resolver }); }
            catch (BadImageFormatException) { continue; }
            using (module)
                foreach (var t in module.GetTypes())
                    if (!t.IsValueType && !t.IsInterface && Has(t)) found.Add(t.FullName.Replace('/', '+'));
        }
        File.WriteAllLines(args[1], found);
        Console.WriteLine($"finalizable: {found.Count} types into {args[1]}");
        return 0;
    }

    public static int Run(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: AllocBench scan <assembly folder> <out.csv> [assembly ...]");
            return 2;
        }
        string folder = Path.GetFullPath(args[0]), output = args[1];
        var names = args.Length > 2 ? args[2..] : DefaultAssemblies;
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(folder);
        var rows = new List<string>();
        var counts = new SortedDictionary<(string Assembly, string Kind), int>();
        foreach (var name in names)
        {
            var path = Path.Combine(folder, name + ".dll");
            if (!File.Exists(path))
            {
                Console.Error.WriteLine($"scan: {path} is not there");
                continue;
            }
            bool symbols = File.Exists(Path.ChangeExtension(path, ".pdb"));
            using var module = ModuleDefinition.ReadModule(path, new ReaderParameters
            {
                AssemblyResolver = resolver,
                ReadSymbols = symbols,
                SymbolReaderProvider = symbols ? new PortablePdbReaderProvider() : null,
                ThrowIfSymbolsAreNotMatching = false,
            });
            Console.WriteLine($"scan: {name} ({(symbols ? "with" : "without")} its PDB)");
            foreach (var type in module.GetTypes())
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    var points = symbols && method.DebugInformation.HasSequencePoints ? method.DebugInformation.SequencePoints : null;
                    foreach (var ins in method.Body.Instructions)
                    {
                        // a site can be two things: what the instruction makes, and the native copy a Godot call's arguments cost
                        foreach (var site in new[] { Classify(ins), InteropIn(ins) })
                        {
                            if (site is not { } found) continue;
                            var (file, line) = LineOf(points, ins.Offset);
                            rows.Add(Csv.Row(name, found.Kind, found.Detail, type.FullName, method.Name, MethodSignature(method), ins.Offset, file, line));
                            counts[(name, found.Kind)] = counts.GetValueOrDefault((name, found.Kind)) + 1;
                        }
                    }
                }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        rows.Insert(0, "assembly,kind,detail,type,method,signature,il_offset,file,line");
        File.WriteAllLines(output, rows);
        Console.WriteLine($"scan: {rows.Count - 1} sites into {output}");
        foreach (var ((assembly, kind), n) in counts) Console.WriteLine($"  {assembly,-18} {kind,-22} {n,7}");
        return 0;
    }

    static string MethodSignature(MethodDefinition m) => $"{m.Name}({string.Join(", ", m.Parameters.Select(p => p.ParameterType.Name))})";

    // the source line of the nearest visible sequence point at or before the offset; before the method's first one (a closure
    // made where its scope begins), the first one after it
    static (string File, int Line) LineOf(IList<SequencePoint>? points, int offset)
    {
        if (points is null) return ("", 0);
        SequencePoint? best = null, after = null;
        foreach (var p in points)
        {
            if (p.IsHidden) continue;
            if (p.Offset > offset)
            {
                after ??= p;
                break;
            }
            best = p;
        }
        best ??= after;
        return best is null ? ("", 0) : (Csv.RepoPath(best.Document.Url), best.StartLine);
    }

    static (string Kind, string Detail)? Classify(Instruction ins)
    {
        switch (ins.OpCode.Code)
        {
            case Code.Newobj when ins.Operand is MethodReference ctor:
                {
                    var t = ctor.DeclaringType;
                    var def = TryResolve(t);
                    if (def?.IsValueType ?? t.IsValueType) return null;
                    string full = t.FullName;
                    if (full.StartsWith("Godot.Collections.", StringComparison.Ordinal)) return ("godot-collection-ctor", full);
                    if (IsDelegate(def)) return ("newobj-delegate", full);
                    if (t.Name.Contains("<>c__DisplayClass", StringComparison.Ordinal) || (t.DeclaringType?.Name.Contains("<>c__DisplayClass", StringComparison.Ordinal) ?? false))
                        return ("newobj-closure", full);
                    if (t.Name.Contains(">d__", StringComparison.Ordinal)) return ("newobj-iterator", full);
                    return ("newobj", full);
                }
            case Code.Newarr when ins.Operand is TypeReference element:
                return ("newarr", element.FullName + "[]");
            case Code.Box when ins.Operand is TypeReference boxed:
                return ("box", boxed.FullName);
            case Code.Call or Code.Callvirt when ins.Operand is MethodReference m:
                return ClassifyCall(m);
        }
        return null;
    }

    static (string Kind, string Detail)? ClassifyCall(MethodReference m)
    {
        var declaring = m.DeclaringType;
        string ns = declaring.Namespace.Length > 0 ? declaring.Namespace : declaring.DeclaringType?.Namespace ?? "";
        if (!(ns == "Godot" || ns.StartsWith("Godot.", StringComparison.Ordinal))) return null;
        string owner = declaring.FullName;
        if (m.Name == "op_Implicit" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.String")
        {
            if (owner == "Godot.StringName") return ("string->StringName", owner + "." + m.Name);
            if (owner == "Godot.NodePath") return ("string->NodePath", owner + "." + m.Name);
        }
        if (owner == "Godot.Callable" && m.Name.StartsWith("From", StringComparison.Ordinal)) return ("Callable.From", owner + "." + m.Name);
        var def = TryResolve(m);
        if (def is not null && def.Parameters.Any(p => p.ParameterType is ArrayType { ElementType.FullName: "Godot.Variant" }
                                                      && p.CustomAttributes.Any(a => a.AttributeType.FullName == "System.ParamArrayAttribute")))
            return ("params Variant[]", owner + "." + m.Name);
        // a Variant from a value it keeps on the heap (beside the brief's list)
        if (owner == "Godot.Variant" && (m.Name == "op_Implicit" || m.Name.StartsWith("From", StringComparison.Ordinal) || m.Name.StartsWith("CreateFrom", StringComparison.Ordinal))
            && m.Parameters.Count == 1 && HeapVariant(m.Parameters[0].ParameterType))
            return ("extra:heap-variant", owner + "." + m.Name + "(" + m.Parameters[0].ParameterType.FullName + ")");
        var ret = m.ReturnType;
        if (ret.FullName == "System.Void") return null;
        if (ret is ArrayType) return ("godot-returns-array", owner + "." + m.Name + " -> " + ret.FullName);
        string rf = ret.GetElementType().FullName;
        if (rf.StartsWith("Godot.Collections.", StringComparison.Ordinal)) return ("godot-returns-collection", owner + "." + m.Name + " -> " + ret.FullName);
        if (rf == "System.String") return ("godot-returns-string", owner + "." + m.Name);
        if (rf is "Godot.StringName" or "Godot.NodePath") return ("godot-returns-wrapper", owner + "." + m.Name + " -> " + rf);
        if (IsGodotObject(TryResolve(ret))) return ("godot-returns-object", owner + "." + m.Name + " -> " + ret.FullName);
        return null;
    }

    // a call into Godot whose arguments are copied to native memory: a managed array (to a packed array) or a string (to a
    // godot_string). Not managed garbage: the interop's native copies, listed apart
    static (string Kind, string Detail)? InteropIn(Instruction ins)
    {
        if (ins.OpCode.Code is not (Code.Call or Code.Callvirt) || ins.Operand is not MethodReference m) return null;
        string ns = m.DeclaringType.Namespace.Length > 0 ? m.DeclaringType.Namespace : m.DeclaringType.DeclaringType?.Namespace ?? "";
        if (!(ns == "Godot" || ns.StartsWith("Godot.", StringComparison.Ordinal))) return null;
        // the wrappers' own conversions are their kinds above
        if (m.DeclaringType.FullName is "Godot.StringName" or "Godot.NodePath" or "Godot.Variant") return null;
        foreach (var p in m.Parameters)
        {
            if (p.ParameterType is ArrayType { ElementType.FullName: not "Godot.Variant" } a)
                return ("interop-in-array", m.DeclaringType.FullName + "." + m.Name + "(" + a.FullName + ")");
            if (p.ParameterType.FullName == "System.String") return ("interop-in-string", m.DeclaringType.FullName + "." + m.Name);
        }
        return null;
    }

    static bool HeapVariant(TypeReference t) =>
        t is ArrayType || HeapVariantTypes.Contains(t.GetElementType().FullName) || IsGodotObject(TryResolve(t));

    static bool IsDelegate(TypeDefinition? t) => t?.BaseType?.FullName is "System.MulticastDelegate" or "System.Delegate";

    static bool IsGodotObject(TypeDefinition? t)
    {
        for (int depth = 0; t is not null && depth < 32; depth++)
        {
            if (t.FullName == "Godot.GodotObject") return true;
            t = TryResolve(t.BaseType);
        }
        return false;
    }

    static TypeDefinition? TryResolve(TypeReference? t)
    {
        if (t is null) return null;
        try { return t.Resolve(); }
        catch (AssemblyResolutionException) { return null; }
    }

    static MethodDefinition? TryResolve(MethodReference m)
    {
        try { return m.Resolve(); }
        catch (AssemblyResolutionException) { return null; }
    }
}
