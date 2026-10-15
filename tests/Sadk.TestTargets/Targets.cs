using System.Runtime.CompilerServices;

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
