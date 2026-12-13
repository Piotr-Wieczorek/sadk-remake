using System.Reflection.Emit;
using HarmonyLib;
using Core.Game.Settlers;
using Sadk.Engine.Mods;

namespace BalancePatch;

public sealed class BalancePatchMod : IMod
{
    public void OnLoad(ModContext ctx)
    {
        ctx.Harmony.PatchAll(typeof(BalancePatchMod).Assembly);
    }
}

[HarmonyPatch(typeof(SearchScholarDiggingPosition), nameof(SearchScholarDiggingPosition.Start))]
static class ScholarDigRadius
{
    const int NewRadius = 8;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1859", Justification = "the transpiler signature Harmony looks for")]
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        var getter = AccessTools.PropertyGetter(typeof(SearchScholarDiggingPosition),
                                                nameof(SearchScholarDiggingPosition.Radius));
        var result = new List<CodeInstruction>();
        int replaced = 0;
        foreach (var ins in code)
        {
            if (ins.Calls(getter))
            {
                result.Add(new CodeInstruction(OpCodes.Ldc_I4, NewRadius).WithLabels(ins.labels));
                replaced++;
            }
            else result.Add(ins);
        }
        if (replaced != 1)
            throw new InvalidOperationException($"balance-patch: expected 1 use of Radius, found {replaced}");
        return result;
    }
}
