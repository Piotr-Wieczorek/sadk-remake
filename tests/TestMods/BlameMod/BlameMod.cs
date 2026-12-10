using System.Runtime.CompilerServices;
using HarmonyLib;
using Sadk.Engine.Mods;
using Sadk.TestTargets;

namespace BlameMod;

/// <summary>
/// Prefixes FailTarget.Run with a check that throws for a negative value, through a helper of its own, and FailTarget.Share
/// with a count that never throws: simulation failures in patched code, in the patch and in the patched method's own body,
/// whose report names this mod and the patched method (mod-surface.md §3.2 P10).
/// </summary>
public sealed class Entry : IMod
{
    public void OnLoad(ModContext ctx)
    {
        ctx.Harmony.Patch(AccessTools.Method(typeof(FailTarget), nameof(FailTarget.Run)),
                          prefix: new HarmonyMethod(typeof(Entry), nameof(Prefix)));
        ctx.Harmony.Patch(AccessTools.Method(typeof(FailTarget), nameof(FailTarget.Share)),
                          prefix: new HarmonyMethod(typeof(Entry), nameof(Count)));
    }

    public static int Shares { get; private set; }

    public static void Count() => Shares++;

    public static void Prefix(int value)
    {
        if (value < 0) Refuse(value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Refuse(int value) => throw new InvalidOperationException($"blamemod refuses {value}");
}
