using System.Diagnostics;
using System.Reflection;
using HarmonyLib;

namespace Sadk.Engine.Mods;

/// <summary>
/// A mod whose patch is on the stack of a failure (<see cref="PatchBlame"/>): the mod and the patched methods of its own found
/// there, in stack order. No target means only the mod's own code was found (a helper its patch calls).
/// </summary>
/// <param name="Mod">The mod's id.</param>
/// <param name="Targets">The patched methods (<see cref="ModPatches.TargetName"/>) on the stack that the mod patches.</param>
public sealed record PatcherOnStack(string Mod, IReadOnlyList<string> Targets);

/// <summary>
/// The patchers of a simulation failure (mod-surface.md §3.2 P10): the mods whose patched methods or patch code are on the
/// exception's stack, and every patch of the set on simulation code, for the log and the match's error screen. Only names:
/// it holds nothing of a mod's code.
/// </summary>
/// <param name="OnStack">The patchers on the stack, from the throw outwards, each mod once.</param>
/// <param name="SimulationPatches">Every patch of the set on simulation code, in the survey's order.</param>
public sealed record PatchBlame(IReadOnlyList<PatcherOnStack> OnStack, IReadOnlyList<ModPatch> SimulationPatches)
{
    /// <summary>
    /// Nothing to name: a set without patches, as the base game alone.
    /// </summary>
    public static readonly PatchBlame None = new(Array.Empty<PatcherOnStack>(), Array.Empty<ModPatch>());

    /// <summary>
    /// The blame's lines: the patchers on the stack (or that none is), then the set's simulation patches, one line each
    /// (<see cref="ModPatchReport.Line"/>). Empty when there is nothing to name.
    /// </summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            var lines = new List<string>();
            if (OnStack.Count == 0 && SimulationPatches.Count == 0) return lines;
            lines.Add(OnStack.Count == 0
                ? "patched code on the failure's stack: none found"
                : "patched code on the failure's stack: " + string.Join("; ", OnStack.Select(p =>
                    p.Targets.Count == 0 ? $"{p.Mod} (its own code)" : $"{p.Mod} ({string.Join(", ", p.Targets)})")));
            lines.Add(SimulationPatches.Count == 0
                ? "the mod set patches no simulation code"
                : $"the mod set's patches on simulation code ({SimulationPatches.Count}):");
            lines.AddRange(SimulationPatches.Select(p => "  " + ModPatchReport.Line(p)));
            return lines;
        }
    }

    /// <summary>
    /// The patchers of <paramref name="failure"/> among <paramref name="patches"/>: the frames of the exception and of its inner
    /// exceptions (an aggregate's each), the innermost first, each from its throw outwards. A frame names a mod when it is a
    /// patched method (Harmony's replacement, <see cref="Harmony.GetOriginalMethodFromStackframe"/>): every mod that patches it;
    /// a patch method (a prefix, postfix or finalizer): its mod; or other code of a mod that holds a patch
    /// (<paramref name="ownerOf"/>): that mod. <see cref="None"/> for a set without patches.
    /// </summary>
    /// <param name="failure">what the simulation threw</param>
    /// <param name="patches">the set's patches (<see cref="ModSet.Patches"/>)</param>
    /// <param name="ownerOf">the mod whose code an assembly is; null for none of the set</param>
    public static PatchBlame Find(Exception failure, IReadOnlyList<ModPatch> patches, Func<Assembly, string?> ownerOf)
    {
        if (patches.Count == 0) return None;
        var ownersOf = patches.GroupBy(p => p.Target).ToDictionary(g => g.Key, g => g.Select(p => p.Owner).Distinct().ToList(), StringComparer.Ordinal);
        var patchers = patches.Select(p => p.Owner).ToHashSet(StringComparer.Ordinal);
        var patchMethods = PatchMethods(ownersOf, patchers, ownerOf);
        var found = new List<(string Mod, List<string> Targets)>();
        void Note(string mod, string? target)
        {
            var i = found.FindIndex(f => f.Mod == mod);
            if (i < 0)
            {
                found.Add((mod, new List<string>()));
                i = found.Count - 1;
            }
            if (target is not null && !found[i].Targets.Contains(target)) found[i].Targets.Add(target);
        }
        foreach (var frame in Frames(failure))
        {
            if (Original(frame) is { } original && ownersOf.TryGetValue(ModPatches.TargetName(original), out var owners))
            {
                var target = ModPatches.TargetName(original);
                foreach (var owner in owners) Note(owner, target);
                continue;
            }
            if (frame.GetMethod() is not { } method) continue;
            if (patchMethods.TryGetValue(Key(method), out var patch))
                Note(patch.Owner, patch.Target);
            else if (method.DeclaringType?.Assembly is { } asm && ownerOf(asm) is { } mod && patchers.Contains(mod))
                Note(mod, null);
        }
        return new PatchBlame(found.Select(f => new PatcherOnStack(f.Mod, f.Targets)).ToList(), patches.Where(p => p.Simulation).ToList());
    }

    /// <summary>
    /// The method a frame runs, the original when it is Harmony's replacement of a patched method; null when it cannot be told.
    /// </summary>
    static MethodBase? Original(StackFrame frame)
    {
        try { return Harmony.GetOriginalMethodFromStackframe(frame); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or NullReferenceException) { return null; }
    }

    /// <summary>
    /// Every patch method of the set's patched methods with its mod and target, by Harmony's state now; the mod as the survey
    /// names it (<see cref="ModPatches.Survey"/>): the one whose code holds the method, else the patch's Harmony id when that is
    /// a mod of the set.
    /// </summary>
    static Dictionary<(Module?, int), (string Owner, string Target)> PatchMethods(Dictionary<string, List<string>> ownersOf, HashSet<string> patchers,
                                                                              Func<Assembly, string?> ownerOf)
    {
        var methods = new Dictionary<(Module?, int), (string, string)>();
        foreach (var original in Harmony.GetAllPatchedMethods())
        {
            var target = ModPatches.TargetName(original);
            if (!ownersOf.ContainsKey(target) || Harmony.GetPatchInfo(original) is not { } info) continue;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers).Concat(info.Transpilers).Concat(info.ILManipulators))
            {
                if (p.PatchMethod is not { } method) continue;
                var owner = method.DeclaringType?.Assembly is { } asm ? ownerOf(asm) : null;
                owner ??= patchers.Contains(p.owner) ? p.owner : null;
                // a patch method made at run time has no token: its key would match every other dynamic frame
                if (owner is not null && Key(method) is { Item1: not null, Item2: not 0 } key) methods.TryAdd(key, (owner, target));
            }
        }
        return methods;
    }

    // a method by its module and token: a frame's method and Harmony's patch method compare equal whatever type reflected them
    // (a dynamic method has no token: (null, 0), which the patch methods never hold)
    static (Module?, int) Key(MethodBase method)
    {
        try { return (method.Module, method.MetadataToken); }
        catch (InvalidOperationException) { return (null, 0); }
    }

    /// <summary>
    /// The frames of an exception and its inner exceptions: the innermost first (the throw), each exception's frames from its
    /// throw outwards; an aggregate's inner exceptions in their order.
    /// </summary>
    static IEnumerable<StackFrame> Frames(Exception failure)
    {
        var frames = new List<StackFrame>();
        void Visit(Exception e, int depth)
        {
            if (depth > 32) return;
            if (e is AggregateException aggregate)
                foreach (var inner in aggregate.InnerExceptions) Visit(inner, depth + 1);
            else if (e.InnerException is { } inner)
                Visit(inner, depth + 1);
            frames.AddRange(new StackTrace(e, false).GetFrames());
        }
        Visit(failure, 0);
        return frames;
    }
}
