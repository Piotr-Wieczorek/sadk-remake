using System.Reflection;
using HarmonyLib;

namespace Sadk.Engine.Mods;

/// <summary>
/// The kind of a Harmony patch (HarmonyX's <c>Patches</c> lists).
/// </summary>
public enum PatchKind
{
    Prefix,
    Postfix,
    Transpiler,
    Finalizer,
    ILManipulator,
}

/// <summary>
/// One patch of one method by one mod of a set (mod-surface.md §3.2 P7): the patched method (<see cref="ModPatches.TargetName"/>),
/// the mod whose code holds the patch method, the kind, where the method stands on the supported surface, and whether it is
/// simulation code. Only names: a patch list holds nothing of a mod's code, so it outlives the mod's unload without pinning it.
/// </summary>
/// <param name="Target">The patched method, <see cref="ModPatches.TargetName"/>.</param>
/// <param name="Owner">The mod's id.</param>
/// <param name="Kind">The kind of patch.</param>
/// <param name="Surface">Where the patched method stands on the supported surface (<see cref="ModApiSurface.Classify"/>).</param>
/// <param name="Simulation">
/// The patched method is simulation code: every method outside the presentation's assemblies (Godot, the assemblies that
/// reference it, the client assemblies of the set's mods). The engine's own non-simulation code, the BCL and libraries count as
/// simulation: a wrong "simulation" costs only a line in the match identity (two sets that differ only there cannot play
/// together), a wrong "presentation" a desync.
/// </param>
public sealed record ModPatch(string Target, string Owner, PatchKind Kind, ApiSurfaceKind Surface, bool Simulation)
{
    /// <summary>
    /// <c>owner: kind Target [surface, side]</c>, the one line of a patch in the log, <c>validate-mods</c> and the mods screen.
    /// </summary>
    public override string ToString() => $"{Owner}: {KindName(Kind)} {Target} [{SurfaceName(Surface)}, {(Simulation ? "simulation" : "presentation")}]";

    public static string KindName(PatchKind kind) => kind switch
    {
        PatchKind.Prefix => "prefix",
        PatchKind.Postfix => "postfix",
        PatchKind.Transpiler => "transpiler",
        PatchKind.Finalizer => "finalizer",
        _ => "il-manipulator",
    };

    public static string SurfaceName(ApiSurfaceKind surface) => surface switch
    {
        ApiSurfaceKind.Marked => "marked",
        ApiSurfaceKind.Unmarked => "unmarked",
        _ => "non-public",
    };
}

/// <summary>
/// The Harmony patches a mod set holds (mod-surface.md §3.2 P7), read from Harmony's global state: the patches whose patch
/// method is in a mod's code, or (a patch method made at run time) whose Harmony id is a mod's id.
/// </summary>
public static class ModPatches
{
    /// <summary>
    /// The patches the given mods hold now, in the order of target, owner and kind (ordinal): the same list on every machine
    /// that loads the same mods and runs them to the same point. <paramref name="ownerOf"/> names the mod whose code an
    /// assembly is (null: none of the set); <paramref name="isMod"/> whether a Harmony id is a mod's of the set;
    /// <paramref name="isPresentation"/> whether an assembly is presentation code.
    /// </summary>
    public static IReadOnlyList<ModPatch> Survey(Func<Assembly, string?> ownerOf, Func<string, bool> isMod, Func<Assembly, bool> isPresentation)
    {
        var patches = new List<ModPatch>();
        foreach (var method in Harmony.GetAllPatchedMethods())
        {
            if (Harmony.GetPatchInfo(method) is not { } info) continue;
            string? target = null;
            ApiSurfaceKind surface = default;
            bool simulation = false;
            void Add(IEnumerable<Patch> list, PatchKind kind)
            {
                foreach (var p in list)
                {
                    var owner = p.PatchMethod?.DeclaringType?.Assembly is { } asm ? ownerOf(asm) : null;
                    owner ??= isMod(p.owner) ? p.owner : null;
                    if (owner is null) continue;
                    if (target is null)
                    {
                        target = TargetName(method);
                        surface = ModApiSurface.Classify(method);
                        simulation = method.DeclaringType?.Assembly is not { } declaring || !IsPresentation(declaring, isPresentation);
                    }
                    patches.Add(new ModPatch(target, owner, kind, surface, simulation));
                }
            }
            Add(info.Prefixes, PatchKind.Prefix);
            Add(info.Postfixes, PatchKind.Postfix);
            Add(info.Transpilers, PatchKind.Transpiler);
            Add(info.Finalizers, PatchKind.Finalizer);
            Add(info.ILManipulators, PatchKind.ILManipulator);
        }
        return patches.Distinct()
            .OrderBy(p => p.Target, StringComparer.Ordinal).ThenBy(p => p.Owner, StringComparer.Ordinal).ThenBy(p => p.Kind)
            .ToList();
    }

    static bool IsPresentation(Assembly asm, Func<Assembly, bool> isPresentation) =>
        isPresentation(asm) || asm.GetName().Name is "GodotSharp"
        || asm.GetReferencedAssemblies().Any(r => r.Name is "GodotSharp");

    /// <summary>
    /// A method's name in a patch list, the same on every machine: the declaring type's full name (nested types joined by
    /// <c>.</c>, generic arguments in angle brackets), the method's name and its parameter types, as
    /// <c>Sadk.Simulation.Military.SoldierUpgrade.Finish(Sadk.Simulation.Village.Building, int)</c>.
    /// </summary>
    public static string TargetName(MethodBase method)
    {
        var type = method.DeclaringType is { } t ? TypeName(t) + "." : "";
        var name = method.Name;
        if (method is MethodInfo { IsGenericMethod: true } generic)
            name += "<" + string.Join(", ", generic.GetGenericArguments().Select(TypeName)) + ">";
        return $"{type}{name}({string.Join(", ", method.GetParameters().Select(p => TypeName(p.ParameterType)))})";
    }

    static string TypeName(Type t)
    {
        if (t.IsByRef) return TypeName(t.GetElementType()!) + "&";
        if (t.IsPointer) return TypeName(t.GetElementType()!) + "*";
        if (t.IsArray) return TypeName(t.GetElementType()!) + (t.IsSZArray ? "[]" : t.GetArrayRank() == 1 ? "[*]" : "[" + new string(',', t.GetArrayRank() - 1) + "]");
        if (t.IsGenericParameter) return t.Name;
        var keyword = Type.GetTypeCode(t) switch
        {
            TypeCode.Boolean => "bool", TypeCode.Byte => "byte", TypeCode.SByte => "sbyte", TypeCode.Int16 => "short",
            TypeCode.UInt16 => "ushort", TypeCode.Int32 => "int", TypeCode.UInt32 => "uint", TypeCode.Int64 => "long",
            TypeCode.UInt64 => "ulong", TypeCode.Single => "float", TypeCode.Double => "double", TypeCode.Decimal => "decimal",
            TypeCode.Char => "char", TypeCode.String => "string",
            _ => t == typeof(object) ? "object" : t == typeof(void) ? "void" : null,
        };
        if (keyword is not null && !t.IsEnum) return keyword;
        var name = t.Name;
        int tick = name.IndexOf('`');
        if (tick >= 0) name = name[..tick];
        // a type nested in a generic type carries its declaring types' arguments first (Outer<int>.Inner is Inner`1 [int]):
        // the declaring type is named with them, the nested type with its own only
        var args = t.IsGenericType ? t.GetGenericArguments() : Type.EmptyTypes;
        int inherited = 0;
        string outer;
        if (t.IsNested)
        {
            var declaring = t.DeclaringType!;
            if (declaring.IsGenericTypeDefinition)
            {
                inherited = declaring.GetGenericArguments().Length;
                if (!t.IsGenericTypeDefinition && args.Length >= inherited) declaring = declaring.MakeGenericType(args[..inherited]);
            }
            outer = TypeName(declaring) + ".";
        }
        else outer = string.IsNullOrEmpty(t.Namespace) ? "" : t.Namespace + ".";
        var own = args.Skip(inherited).ToArray();
        return own.Length == 0 ? outer + name : outer + name + "<" + string.Join(", ", own.Select(TypeName)) + ">";
    }
}
