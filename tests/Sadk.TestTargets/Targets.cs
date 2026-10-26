using System.Runtime.CompilerServices;
using Sadk.Engine.Mods;

namespace Sadk.TestTargets;

public static class PatchTarget
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Value() => 1;
}

/// <summary>
/// A static event a badly written mod subscribes to and never leaves: the unload check must name that mod.
/// </summary>
public static class EngineEvents
{
    public static event Action? Tick;
    public static int Subscribers => Tick?.GetInvocationList().Length ?? 0;
    public static void Reset() => Tick = null;
}

/// <summary>
/// A name-keyed registry a test mod overrides an entry of: unloading the mod must give the earlier entry back.
/// </summary>
public static class NamedTarget
{
    public static readonly NamedRegistry<Func<int>> Values = new();
}
