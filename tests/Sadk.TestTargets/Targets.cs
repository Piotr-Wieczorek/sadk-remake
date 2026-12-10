using System.Runtime.CompilerServices;
using Sadk.Engine.Mods;

namespace Sadk.TestTargets;

public static class PatchTarget
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Value() => 1;
}

/// <summary>
/// The method whose prefix throws in <c>BlameMod</c>: a simulation failure through patched code, which the failure's report
/// names (mod-surface.md §3.2 P10, <c>PatchBlameTests</c>).
/// </summary>
public static class FailTarget
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Run(int value) => value + 1;

    /// <summary>
    /// Throws in its own body for 0; <c>BlameMod</c> patches it with a prefix that does not throw, so only Harmony's
    /// replacement of the method is on the failure's stack.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Share(int parts) => 100 / parts;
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
