using HarmonyLib;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.TestTargets;

namespace PatchMod;

/// <summary>
/// Patches PatchTarget.Value to return 42, declares a setting, registers an asset loader and overrides the entry "value"
/// of NamedTarget.Values with 42, handing that registration to its context.
/// </summary>
[StartupSetting("strength", Default = 3)]
public sealed class Entry : IMod
{
    public void OnLoad(ModContext ctx)
    {
        ctx.Harmony.Patch(AccessTools.Method(typeof(PatchTarget), nameof(PatchTarget.Value)),
                          postfix: new HarmonyMethod(typeof(Entry), nameof(Postfix)));
        ctx.AddAssetLoader(new AssetLoader<string>(AssetKinds.TextTable, ".txt", s => "from patchmod"));
        ctx.Own(NamedTarget.Values.Register("value", () => 42));
    }

    public static void Postfix(ref int __result) => __result = 42;
}
