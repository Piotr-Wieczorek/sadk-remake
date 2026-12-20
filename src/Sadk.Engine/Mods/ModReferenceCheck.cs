using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;

namespace Sadk.Engine.Mods;

/// <summary>
/// The reference check at a mod's load (docs/remake/mod-surface.md §3.1 P6): a built assembly of a mod is read with
/// Mono.Cecil (HarmonyX's dependency) before any of its code runs, and every type and member it references in the game's
/// own assemblies (<c>Sadk.*</c>: the engine and the built-in mods) and in the assemblies of the mods it depends on is looked
/// up in the files this run loaded. A reference the running game does not have is a load error that names the member and the
/// game's version, where the runtime would throw a <c>MissingMethodException</c> or <c>TypeLoadException</c> later, possibly
/// in the middle of a match. A reference that is there but not on the supported surface (<see cref="ModApiSurface.IsMarked"/>)
/// is counted for the log: it may change between versions without a note in <c>sdk/api/breaking.md</c>.
/// <para>
/// A source part the game compiles itself needs no check: the compiler refused what is missing.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ModReferenceCheck : IDisposable
{
    readonly Resolver resolver;

    /// <param name="dependencyImage">the image of an assembly of a mod the checked mod depends on, by assembly name, or null</param>
    public ModReferenceCheck(Func<string, byte[]?>? dependencyImage = null) => resolver = new Resolver(dependencyImage);

    /// <summary>
    /// What the check of one assembly found: the references the running game does not have, as
    /// <c>Namespace.Type.Member (Assembly)</c>, and the resolved ones off the supported surface, as <c>Namespace.Type.Member</c>.
    /// </summary>
    public sealed record Result(IReadOnlyList<string> Missing, IReadOnlyList<string> Unmarked);

    /// <summary>
    /// The load error for a missing reference of <paramref name="assembly"/> (a mod's file).
    /// </summary>
    public static string Message(string assembly, string missing) =>
        $"{assembly} uses {missing}, which the game {EngineInfo.Version} does not have: the mod was built for another version " +
        "(sdk/api/breaking.md names what changed); build it again for this one";

    /// <summary>
    /// Checks the assembly <paramref name="image"/>.
    /// </summary>
    public Result Check(byte[] image)
    {
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var unmarked = new SortedSet<string>(StringComparer.Ordinal);
        using var module = ModuleDefinition.ReadModule(new MemoryStream(image), new ReaderParameters { AssemblyResolver = resolver });
        string? Scope(TypeReference t) => t.Scope is AssemblyNameReference a ? a.Name : t.DeclaringType is { } outer ? Scope(outer) : null;
        foreach (var t in module.GetTypeReferences())
        {
            if (Scope(t) is not { } scope || resolver.Loaded(scope) is not { } owner) continue;
            var def = Resolve(() => t.Resolve());
            if (def is null) missing.Add($"the type {Name(t)} ({scope})");
            else if (owner.Assembly is { } asm && Reflect(() => asm.ManifestModule.ResolveType(def.MetadataToken.ToInt32())) is { } type
                     && !ModApiSurface.IsMarked(type) && !type.GetMembers(All).Any(ModApiSurface.IsMarked))
                unmarked.Add(Name(def));
        }
        foreach (var m in module.GetMemberReferences())
        {
            if (m.DeclaringType is null or ArrayType) continue;
            var declaring = m.DeclaringType.GetElementType();
            if (Scope(declaring) is not { } scope || resolver.Loaded(scope) is not { } owner) continue;
            // a missing type is named once, by the type
            if (Resolve(() => declaring.Resolve()) is null) continue;
            var def = Resolve(() => m.Resolve());
            if (def is null) missing.Add($"{Name(declaring)}.{m.Name}{(m is MethodReference method ? Signature(method) : "")} ({scope})");
            else if (owner.Assembly is { } asm && Reflect(() => asm.ManifestModule.ResolveMember(def.MetadataToken.ToInt32())) is { } member
                     && !ModApiSurface.IsMarked(member))
                unmarked.Add($"{Name(def.DeclaringType)}.{def.Name}");
        }
        return new Result(missing.ToList(), unmarked.ToList());
    }

    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static string Name(TypeReference t) => t.FullName.Replace('/', '+');

    static string Signature(MethodReference m) => $"({string.Join(", ", m.Parameters.Select(p => p.ParameterType.Name))})";

    static T? Resolve<T>(Func<T?> resolve) where T : class
    {
        try { return resolve(); }
        catch (Exception e) when (e is AssemblyResolutionException or InvalidOperationException or NotSupportedException) { return null; }
    }

    static T? Reflect<T>(Func<T?> resolve) where T : class
    {
        try { return resolve(); }
        catch (Exception e) when (e is ArgumentException or BadImageFormatException or TypeLoadException or FileNotFoundException) { return null; }
    }

    public void Dispose() => resolver.Dispose();

    /// <summary>
    /// An assembly the check looks references up in: its Cecil definition, and the loaded assembly when it is the game's.
    /// </summary>
    internal sealed record Target(AssemblyDefinition Definition, Assembly? Assembly);

    sealed class Resolver(Func<string, byte[]?>? dependencyImage) : IAssemblyResolver
    {
        readonly AssemblyLoadContext host = AssemblyLoadContext.GetLoadContext(typeof(ModReferenceCheck).Assembly) ?? AssemblyLoadContext.Default;
        readonly Dictionary<string, Target?> targets = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The assembly of a name when references into it are checked: one of the game's own (<c>Sadk.*</c>) that this run
        /// loaded from a file, or one of a mod the checked mod depends on; null for every other (the runtime's, Godot's).
        /// </summary>
        public Target? Loaded(string name)
        {
            if (targets.TryGetValue(name, out var known)) return known;
            Target? target = null;
            try
            {
                if (name.StartsWith("Sadk.", StringComparison.Ordinal))
                {
                    var asm = host.Assemblies.Concat(AssemblyLoadContext.Default.Assemblies).FirstOrDefault(a => a.GetName().Name == name);
                    if (asm is { Location.Length: > 0 } && File.Exists(asm.Location))
                        target = new Target(AssemblyDefinition.ReadAssembly(asm.Location, new ReaderParameters { AssemblyResolver = this }), asm);
                }
                else if (dependencyImage?.Invoke(name) is { } image)
                    target = new Target(AssemblyDefinition.ReadAssembly(new MemoryStream(image), new ReaderParameters { AssemblyResolver = this }), null);
            }
            catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException) { }
            return targets[name] = target;
        }

        // a type forwarded on (the [ModApi] mark, forwarded from Sadk.Engine to Sadk.Formats) resolves through here too; an
        // assembly outside the checked ones is found among the loaded ones, or not at all
        public AssemblyDefinition Resolve(AssemblyNameReference name) => Resolve(name, new ReaderParameters { AssemblyResolver = this });

        public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
        {
            if (Loaded(name.Name) is { } target) return target.Definition;
            if (!others.TryGetValue(name.Name, out var other))
            {
                var asm = host.Assemblies.Concat(AssemblyLoadContext.Default.Assemblies).FirstOrDefault(a => a.GetName().Name == name.Name);
                others[name.Name] = other = asm is { Location.Length: > 0 } && File.Exists(asm.Location) ? AssemblyDefinition.ReadAssembly(asm.Location, parameters) : null;
            }
            return other ?? throw new AssemblyResolutionException(name);
        }

        readonly Dictionary<string, AssemblyDefinition?> others = new(StringComparer.OrdinalIgnoreCase);

        public void Dispose()
        {
            foreach (var t in targets.Values) t?.Definition.Dispose();
            foreach (var o in others.Values) o?.Dispose();
        }
    }
}
