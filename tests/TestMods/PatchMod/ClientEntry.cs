using HarmonyLib;
using Sadk.Engine.Mods;
using Sadk.TestTargets;

namespace PatchMod;

/// <summary>
/// The client side of the same assembly: loaded as a mod's client assembly (<c>&lt;Client&gt;bin/PatchMod.dll&lt;/Client&gt;</c>),
/// it patches PatchTarget.Value, which is simulation code (outside the presentation's assemblies): a client-only mod that patches
/// the simulation (mod-surface.md §7 decision 6). Loaded as a simulation assembly, only <see cref="Entry"/> runs.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx) =>
        ctx.Harmony.Patch(AccessTools.Method(typeof(PatchTarget), nameof(PatchTarget.Value)),
                          postfix: new HarmonyMethod(typeof(ClientEntry), nameof(Postfix)));

    public static void Postfix(ref int __result) => __result = 7;
}
