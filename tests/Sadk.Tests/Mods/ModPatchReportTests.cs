using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// The patch report's lines and the per-mod summary the mods screen shows (mod-surface.md §3.2 P7, §7 decision 6): one line
/// per patch, a warning for two transpilers on one method, and a client-only mod that patches simulation code marked as a
/// simulation mod. A loaded set's report is in <c>PatchBlameTests</c>.
/// </summary>
public class ModPatchReportTests
{
    static readonly ModPatch[] Patches =
    {
        new("Game.A.Finish()", "promo", PatchKind.Prefix, ApiSurfaceKind.NonPublic, true),
        new("Game.B.Pick(int)", "left", PatchKind.Transpiler, ApiSurfaceKind.Unmarked, true),
        new("Game.B.Pick(int)", "right", PatchKind.Transpiler, ApiSurfaceKind.Unmarked, true),
        new("Game.C.Count()", "hud", PatchKind.Postfix, ApiSurfaceKind.Marked, true),
        new("Ui.Panel.Show()", "hud", PatchKind.Postfix, ApiSurfaceKind.Marked, false),
        new("Ui.Panel.Show()", "skin", PatchKind.Prefix, ApiSurfaceKind.Marked, false),
    };

    // "hud" and "skin" have client code only
    static bool HasSimulationCode(string mod) => mod is not ("hud" or "skin");

    [Fact]
    public void TheReportHasOneLinePerPatchTheWarningsAndTheSimulationModLines()
    {
        Assert.Equal(new[]
        {
            "harmony promo: prefix Game.A.Finish() [non-public, simulation]",
            "harmony left: transpiler Game.B.Pick(int) [unmarked, simulation]",
            "harmony right: transpiler Game.B.Pick(int) [unmarked, simulation]",
            "harmony warning: 2 transpilers on Game.B.Pick(int) (left, right)",
            "harmony hud: postfix Game.C.Count() [marked, simulation]",
            "harmony hud: postfix Ui.Panel.Show() [marked, presentation]",
            "harmony skin: prefix Ui.Panel.Show() [marked, presentation]",
            "harmony hud: patches simulation code without a simulation assembly, so it counts as a simulation mod",
        }, ModPatchReport.Lines(Patches, HasSimulationCode));
        Assert.Equal(new[] { "harmony warning: 2 transpilers on Game.B.Pick(int) (left, right)" }, ModPatchReport.Warnings(Patches));
        Assert.Empty(ModPatchReport.Lines(Array.Empty<ModPatch>(), HasSimulationCode));
    }

    [Fact]
    public void EachPatchingModHasItsSummary()
    {
        var summaries = ModPatchReport.PerMod(Patches, HasSimulationCode);
        Assert.Equal(new[] { "hud", "left", "promo", "right", "skin" }, summaries.Select(s => s.Mod));
        var hud = summaries[0];
        Assert.Equal((2, 1, true), (hud.Patches.Count, hud.SimulationCount, hud.CountsAsSimulationMod));
        Assert.Equal(new[] { "Game.C.Count()", "Ui.Panel.Show()" }, hud.Patches.Select(p => p.Target));
        // a client-only mod that patches only presentation code is no simulation mod; one with simulation code is one anyway
        var skin = summaries[4];
        Assert.Equal((1, 0, false), (skin.Patches.Count, skin.SimulationCount, skin.CountsAsSimulationMod));
        Assert.False(summaries[2].CountsAsSimulationMod);
    }
}
