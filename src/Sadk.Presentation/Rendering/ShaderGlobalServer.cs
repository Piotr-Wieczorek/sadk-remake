using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A declaration of a global shader parameter (docs/remake/renderer.md §7.3): the entry of <see cref="RenderGlobals.Registry"/>
/// under the global's name, with its type and the value it has until a renderer sets it
/// (<see cref="RenderGlobals.Set(string, Variant)"/>). A mod declares its own in its <c>OnLoad</c>; the entry goes with the mod,
/// and the global with its last declaration.
/// <code><![CDATA[
/// ctx.Register(RenderGlobals.Registry, "mymod_tint", new ShaderGlobal(RenderingServer.GlobalShaderParameterType.Color, Colors.White));
/// ]]></code>
/// </summary>
/// <param name="Type">the global's type, as the shaders that read it declare it (<c>global uniform vec4 mymod_tint;</c>)</param>
/// <param name="Default">its value until a renderer sets it: neutral (no light, unit scales), never a value of the original's data</param>
[ModApi(Since = "0.4")]
public sealed record ShaderGlobal(GlobalType Type, Variant Default);

/// <summary>
/// What a rendering server holds of the declared global shader parameters (docs/remake/renderer.md §7.3). It follows the
/// declarations of the scopes a host hands it (<see cref="Follow"/>: each scope's <see cref="RenderGlobals.Registry"/>, the
/// process's with the engine's globals and the loaded mod set's) and keeps the server equal to them as they change: a global is
/// added with its first declaration and taken away when no followed scope declares it any more, unless the globals are held
/// (<see cref="Hold"/>: between two mod sets, while the old set's materials are still being freed).
/// <para>
/// A name has one type. Within a scope the registry refuses a declaration of another type than the one in effect
/// (<see cref="RegistryKey{T}.Conflict"/>); across scopes the first scope's stands and the other is left out. Each is a line of
/// <see cref="Problems"/> naming both owners; the server reports one of its own once.
/// </para>
/// </summary>
public sealed class ShaderGlobalServer
{
    /// <summary>
    /// Where the declarations go: Godot's rendering server in the game (<see cref="RenderGlobals.Server"/>), a list in a test.
    /// </summary>
    public interface ITarget
    {
        /// <summary>Declares a global with its first value.</summary>
        void Add(string name, GlobalType type, Variant value);

        /// <summary>Takes a global away.</summary>
        void Remove(string name);
    }

    readonly ITarget target;
    readonly Action<string>? report;
    readonly object gate = new();
    readonly List<Registry<ShaderGlobal>> followed = new();
    // what the server holds: per name its type and the owner of the declaration in effect
    readonly SortedDictionary<string, (GlobalType Type, string Owner)> held = new(StringComparer.Ordinal);
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    IReadOnlyList<string> problems = Array.Empty<string>();
    int holds;

    /// <param name="target">where the declarations go</param>
    /// <param name="report">told each conflict between two scopes once (the game prints it)</param>
    public ShaderGlobalServer(ITarget target, Action<string>? report = null)
    {
        this.target = target;
        this.report = report;
    }

    /// <summary>
    /// Follows the declarations of a scope from now on, after those of the scopes followed before; the result stops following
    /// it (its globals then go unless another scope declares them or they are held).
    /// </summary>
    public IDisposable Follow(RegistrySet scope)
    {
        var registry = scope.Get(RenderGlobals.Registry);
        lock (gate) followed.Add(registry);
        registry.Changed += Update;
        Update();
        return new Undo(() =>
        {
            registry.Changed -= Update;
            lock (gate) followed.Remove(registry);
            Update();
        });
    }

    /// <summary>
    /// Keeps every global the server holds until the result is disposed, declared or not (a global whose type a declaration
    /// changes is declared again at once): for the time between two mod sets, since the old set's materials are freed by the
    /// garbage collector after its declarations went and a global taken away under them is an engine warning per material.
    /// </summary>
    public IDisposable Hold()
    {
        lock (gate) holds++;
        return new Undo(() =>
        {
            lock (gate) holds--;
            Update();
        });
    }

    /// <summary>
    /// The globals the server holds: name, type and the owner of the declaration in effect (the last one's while a global is held
    /// without a declaration), by name.
    /// </summary>
    public IReadOnlyList<(string Name, GlobalType Type, string Owner)> Declared
    {
        get
        {
            lock (gate) return held.Select(h => (h.Key, h.Value.Type, h.Value.Owner)).ToList();
        }
    }

    /// <summary>
    /// The declarations left out, each naming both owners: those the followed registries refused (<see cref="Registry{T}.Problems"/>)
    /// and those of a name another scope declared first with another type.
    /// </summary>
    public IReadOnlyList<string> Problems
    {
        get
        {
            lock (gate) return problems;
        }
    }

    void Update()
    {
        lock (gate)
        {
            var wanted = new Dictionary<string, (ShaderGlobal Global, string Owner)>(StringComparer.Ordinal);
            var found = new List<string>();
            var across = new List<string>();
            foreach (var registry in followed)
            {
                found.AddRange(registry.Problems);
                foreach (var e in registry.Entries)
                {
                    if (!wanted.TryGetValue(e.Name, out var first)) wanted[e.Name] = (e.Value, e.Owner);
                    else if (first.Global.Type != e.Value.Type)
                        across.Add($"{e.Name}: {e.Owner}'s declaration is left out, {first.Owner}'s stands (a {e.Value.Type}, not a {first.Global.Type})");
                }
            }
            // gone: a name no scope declares (unless held), or one declared with another type now (then declared again below)
            foreach (var (name, (type, _)) in held.ToList())
            {
                if (wanted.TryGetValue(name, out var w) ? w.Global.Type == type : holds > 0) continue;
                target.Remove(name);
                held.Remove(name);
            }
            foreach (var (name, (global, owner)) in wanted.OrderBy(w => w.Key, StringComparer.Ordinal))
            {
                if (!held.ContainsKey(name)) target.Add(name, global.Type, global.Default);
                held[name] = (global.Type, owner);
            }
            found.AddRange(across);
            problems = found;
            foreach (var p in across)
                if (reported.Add(p)) report?.Invoke(p);
        }
    }

    sealed class Undo(Action undo) : IDisposable
    {
        Action? undo = undo;

        public void Dispose() => Interlocked.Exchange(ref undo, null)?.Invoke();
    }
}
