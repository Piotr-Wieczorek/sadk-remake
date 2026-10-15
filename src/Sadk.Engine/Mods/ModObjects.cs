using System.Reflection;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;

namespace Sadk.Engine.Mods;

/// <summary>
/// A loaded mod's objects for its modes, overlays, handlers and listeners (docs/remake/mods.md §11a): one shared object
/// per class (the entry point when it is that class) and new objects whose constructor parameters are filled from the
/// mod: its <c>ModContext</c>, <c>IntentEmitter</c>, <c>VirtualFileSystem</c>, <c>AssetCache</c>, an entry point, or another class of the
/// mod (its shared object). Dropped when the mod set unloads.
/// </summary>
public sealed class ModObjects
{
    readonly LoadedMod mod;
    readonly Dictionary<Type, object> shared = new();

    internal ModObjects(LoadedMod mod) => this.mod = mod;

    public object Shared(Type type)
    {
        if (shared.TryGetValue(type, out var o)) return o;
        o = mod.Entries.Cast<object>().Concat(mod.ClientEntries).FirstOrDefault(e => e.GetType() == type) ?? Create(type);
        shared[type] = o;
        return o;
    }

    public object Create(Type type)
    {
        if (type.IsAbstract) throw new InvalidOperationException($"{type.FullName} is abstract");
        var ctors = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length);
        foreach (var ctor in ctors)
        {
            var ps = ctor.GetParameters();
            var args = new object?[ps.Length];
            bool ok = true;
            for (int i = 0; i < ps.Length && ok; i++)
                ok = TryResolve(ps[i].ParameterType, type, out args[i]);
            if (ok) return ctor.Invoke(args);
        }
        throw new InvalidOperationException($"{type.FullName}: no constructor whose parameters the mod can fill (ModContext, IntentEmitter, VirtualFileSystem, AssetCache, the entry point or another class of the mod)");
    }

    bool TryResolve(Type p, Type forType, out object? value)
    {
        var ctx = mod.Context;
        value = p == typeof(ModContext) ? ctx
            : p == typeof(IntentEmitter) ? ctx.Intents
            : p == typeof(VirtualFileSystem) ? ctx.Vfs
            : p == typeof(AssetCache) ? ctx.Assets
            : mod.Entries.Cast<object>().Concat(mod.ClientEntries).FirstOrDefault(p.IsInstanceOfType);
        if (value is not null) return true;
        if (p.IsClass && !p.IsAbstract && p != forType && mod.Code.Contains(p.Assembly))
        {
            value = Shared(p);
            return true;
        }
        return false;
    }

    internal void Clear() => shared.Clear();
}
