using System.Reflection;
using Sadk.Engine.Data;
using Sadk.Engine.Intents;

namespace Sadk.Engine.Mods;

/// <summary>
/// A loaded mod's objects for its modes, overlays, handlers, listeners and registry entries (docs/remake/mods.md §11a, §7.2): one
/// shared object per class (the entry point when it is that class) and new objects whose constructor parameters are filled, the
/// constructor with the most parameters that can all be filled first:
/// <list type="bullet">
/// <item><description>the mod's own <see cref="ModContext"/>, <see cref="IntentEmitter"/> and <see cref="ModLog"/>;</description></item>
/// <item><description>a service of the set (<see cref="ModContext.Services"/>): what the engine offers (the settings, the registry,
/// the file system, the asset cache, the texts, the catalogs) and what any mod offered, by the type it was offered as;</description></item>
/// <item><description>an entry point of the mod, or another class of the mod (its shared object).</description></item>
/// </list>
/// Dropped when the mod set unloads.
/// <code><![CDATA[
/// // in OnLoad of a mod that offers a service: ctx.Services.Provide<IWeatherForecast>(new Forecast());
/// public sealed class ForecastOverlay(ModContext ctx, IWeatherForecast forecast, ModSettings settings) { ... }
/// ]]></code>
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
        throw new InvalidOperationException($"{type.FullName}: no constructor whose parameters the mod can fill (its ModContext, IntentEmitter or ModLog, a service of the set, an entry point or another class of the mod)");
    }

    bool TryResolve(Type p, Type forType, out object? value)
    {
        var ctx = mod.Context;
        value = p == typeof(ModContext) ? ctx
            : p == typeof(IntentEmitter) ? ctx.Intents
            : p == typeof(ModLog) ? ctx.Log
            : ctx.Services.Get(p)
              ?? mod.Entries.Cast<object>().Concat(mod.ClientEntries).FirstOrDefault(p.IsInstanceOfType);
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
