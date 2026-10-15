using HarmonyLib;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.TestTargets;

namespace PatchMod;

/// <summary>
/// Patches PatchTarget.Value to return 42, declares a setting and registers an asset loader.
/// </summary>
public sealed class Entry : IMod
{
    public void OnLoad(ModContext ctx)
    {
        ctx.Harmony.Patch(AccessTools.Method(typeof(PatchTarget), nameof(PatchTarget.Value)),
                          postfix: new HarmonyMethod(typeof(Entry), nameof(Postfix)));
        ctx.AddSettingsStage(new Settings());
        ctx.AddAssetLoader(new AssetLoader<string>(AssetKinds.TextTable, ".txt", s => "from patchmod"));
    }

    public static void Postfix(ref int __result) => __result = 42;

    sealed class Settings : ISettingsStage
    {
        public void Declare(ModSettings s) => s.Int("strength", 3, SettingScope.Startup);
    }
}
