using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.TestTargets;

namespace Sadk.Tests.Mods;

/// <summary>
/// The patch report of a loaded set and a simulation failure that names its patchers (mod-surface.md §3.2 P7, P10), with
/// real HarmonyX patches: <c>BlameMod</c> prefixes <see cref="FailTarget.Run"/> with a check that throws through a helper of
/// its own, <c>PatchMod</c> postfixes <see cref="PatchTarget.Value"/>. Every step that touches an exception runs in a frame
/// of its own and keeps only the blame's names: an exception's stack trace holds the mod's methods, which would keep its code
/// alive through the unload that follows.
/// </summary>
[Collection("harmony")]   // patches are process-wide
public sealed class PatchBlameTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    const string Run = "Sadk.TestTargets.FailTarget.Run(int)";
    const string Share = "Sadk.TestTargets.FailTarget.Share(int)";
    const string Value = "Sadk.TestTargets.PatchTarget.Value()";

    ModSet Load(params string[] enabled)
    {
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), enabled);
        Assert.Empty(errors);
        return ModSet.Load(kit.Host(new VirtualFileSystem(), loaders), order);
    }

    void LoadBoth()
    {
        kit.CodeMod("blamer", "BlameMod");
        kit.CodeMod("patcher", "PatchMod");
    }

    [Fact]
    public void TheLoadLogsOneLinePerPatch()
    {
        LoadBoth();
        var set = Load("blamer", "patcher");
        try
        {
            var lines = new[]
            {
                $"harmony blamer: prefix {Run} [unmarked, simulation]",
                $"harmony blamer: prefix {Share} [unmarked, simulation]",
                $"harmony patcher: postfix {Value} [unmarked, simulation]",
            };
            Assert.Equal(lines, set.PatchReport);
            foreach (var line in lines) Assert.Contains(line, kit.Log);
            var summaries = set.PatchSummaries();
            Assert.Equal(new[] { "blamer", "patcher" }, summaries.Select(s => s.Mod));
            Assert.Equal(new[] { (2, 2, false), (1, 1, false) }, summaries.Select(s => (s.Patches.Count, s.SimulationCount, s.CountsAsSimulationMod)));
        }
        finally
        {
            Assert.True(set.Unload().Clean);
        }
    }

    [Fact]
    public void APatchMadeAfterTheLoadIsLoggedWhenTheSetIsSurveyedAgain()
    {
        kit.CodeMod("patcher", "PatchMod");
        var set = Load("patcher");
        // a patch under the mod's Harmony id whose method is not the mod's code: the survey names the mod by the id
        var later = new Harmony("patcher");
        try
        {
            later.Patch(AccessTools.Method(typeof(FailTarget), nameof(FailTarget.Run)), postfix: new HarmonyMethod(typeof(PatchBlameTests), nameof(Later)));
            set.SurveyPatches();
            Assert.Contains($"harmony patcher: postfix {Run} [unmarked, simulation] (patched later)", kit.Log);
            later.Unpatch(AccessTools.Method(typeof(FailTarget), nameof(FailTarget.Run)), HarmonyPatchType.Postfix, "patcher");
            set.SurveyPatches();
            Assert.Contains($"harmony patcher: postfix {Run} [unmarked, simulation] (patch removed)", kit.Log);
        }
        finally
        {
            later.UnpatchSelf();
            Assert.True(set.Unload().Clean);
        }
    }

    public static void Later() { }

    [Fact]
    public void AFailureInPatchedCodeNamesItsPatcherAndTheSetsSimulationPatches()
    {
        LoadBoth();
        var set = Load("blamer", "patcher");
        try
        {
            var (blame, throughContext) = BlameOfPatchedFailure(set);
            var on = Assert.Single(blame.OnStack);
            Assert.Equal("blamer", on.Mod);
            Assert.Equal(new[] { Run }, on.Targets);
            Assert.Equal(new[] { Run, Share, Value }, blame.SimulationPatches.Select(p => p.Target));
            Assert.Equal(new[]
            {
                $"patched code on the failure's stack: blamer ({Run})",
                "the mod set's patches on simulation code (3):",
                $"  harmony blamer: prefix {Run} [unmarked, simulation]",
                $"  harmony blamer: prefix {Share} [unmarked, simulation]",
                $"  harmony patcher: postfix {Value} [unmarked, simulation]",
            }, blame.Lines);
            // a mod's context names the same (what core.game's match asks)
            Assert.Equal(blame.Lines, throughContext.Lines);
        }
        finally
        {
            Assert.True(set.Unload().Clean);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (PatchBlame Set, PatchBlame Context) BlameOfPatchedFailure(ModSet set)
    {
        var e = Assert.Throws<InvalidOperationException>(() => FailTarget.Run(-1));
        Assert.Equal(1, FailTarget.Run(0));   // the prefix lets the rest through
        return (set.Blame(e), set.Mods.Single(m => m.Id == "patcher").Context.PatchersOf(e));
    }

    [Fact]
    public void AFailureWithoutPatchedCodeOnItsStackStillListsEverySimulationPatch()
    {
        LoadBoth();
        var set = Load("blamer", "patcher");
        try
        {
            var blame = BlameOfUnpatchedFailure(set);
            Assert.Empty(blame.OnStack);
            Assert.Equal(new[] { Run, Share, Value }, blame.SimulationPatches.Select(p => p.Target));
            Assert.Equal("patched code on the failure's stack: none found", blame.Lines[0]);
            Assert.Equal(5, blame.Lines.Count);
        }
        finally
        {
            Assert.True(set.Unload().Clean);
        }
    }

    /// <summary>
    /// The patched method's own body throws, after a prefix that returned: only Harmony's replacement of the method is on the
    /// stack (<c>Harmony.GetOriginalMethodFromStackframe</c> tells it).
    /// </summary>
    [Fact]
    public void AFailureInThePatchedMethodsOwnBodyNamesItsPatcher()
    {
        LoadBoth();
        var set = Load("blamer", "patcher");
        try
        {
            var blame = BlameOfFailureInPatchedBody(set);
            var on = Assert.Single(blame.OnStack);
            Assert.Equal("blamer", on.Mod);
            Assert.Equal(new[] { Share }, on.Targets);
        }
        finally
        {
            Assert.True(set.Unload().Clean);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static PatchBlame BlameOfFailureInPatchedBody(ModSet set)
    {
        Assert.Equal(50, FailTarget.Share(2));
        var e = Assert.Throws<DivideByZeroException>(() => FailTarget.Share(0));
        return set.Blame(e);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static PatchBlame BlameOfUnpatchedFailure(ModSet set)
    {
        try { throw new InvalidDataException("a failure outside patched code"); }
        catch (InvalidDataException e) { return set.Blame(e); }
    }

    /// <summary>
    /// The failure as the simulation's thread hands it to the main thread (<c>SimHost.AdvanceThreaded</c> rethrows it with its
    /// stack), in a task's aggregate, and wrapped by a reflected call: each names the patcher.
    /// </summary>
    [Fact]
    public void AWrappedOrRethrownFailureNamesItsPatcher()
    {
        LoadBoth();
        var set = Load("blamer", "patcher");
        try
        {
            foreach (var blame in BlameOfWrappedFailures(set))
                Assert.Equal(new[] { new PatcherOnStack("blamer", new[] { Run }) }.Select(p => (p.Mod, string.Join(";", p.Targets))),
                             blame.OnStack.Select(p => (p.Mod, string.Join(";", p.Targets))));
        }
        finally
        {
            Assert.True(set.Unload().Clean);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<PatchBlame> BlameOfWrappedFailures(ModSet set)
    {
        var blames = new List<PatchBlame>();
        Exception? onThread = null;
        var thread = new Thread(() =>
        {
            try { FailTarget.Run(-1); }
            catch (Exception e) { onThread = e; }
        });
        thread.Start();
        thread.Join();
        try { ExceptionDispatchInfo.Capture(onThread!).Throw(); }
        catch (InvalidOperationException e) { blames.Add(set.Blame(e)); }
        var aggregate = Assert.Throws<AggregateException>(() => Task.Run(() => FailTarget.Run(-1)).Wait());
        blames.Add(set.Blame(aggregate));
        var invoked = Assert.Throws<TargetInvocationException>(() => typeof(FailTarget).GetMethod(nameof(FailTarget.Run))!.Invoke(null, new object[] { -1 }));
        blames.Add(set.Blame(invoked));
        return blames;
    }

    [Fact]
    public void ASetWithoutPatchesNamesNothing()
    {
        var blame = PatchBlame.Find(new InvalidOperationException("base game"), Array.Empty<ModPatch>(), _ => null);
        Assert.Same(PatchBlame.None, blame);
        Assert.Empty(blame.Lines);
    }
}
