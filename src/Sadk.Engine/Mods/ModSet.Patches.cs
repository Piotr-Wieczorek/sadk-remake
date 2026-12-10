using System.Reflection;

namespace Sadk.Engine.Mods;

public sealed partial class ModSet
{
    readonly object patchLock = new();

    /// <summary>
    /// The Harmony patches the set's mods hold (mod-surface.md §3.2 P7, <see cref="ModPatches.Survey"/>), as of the last
    /// survey: after the entry points ran, and again whenever a world is made (<see cref="SimulationPatches"/>).
    /// </summary>
    public IReadOnlyList<ModPatch> Patches { get; private set; } = Array.Empty<ModPatch>();

    /// <summary>
    /// The patch report (mods.md §7.3, mod-surface.md §3.2 P7, <see cref="ModPatchReport.Lines"/>): one line per patch,
    /// <c>harmony owner: kind Target [surface, side]</c>; a warning after a method that two or more transpilers rewrite; the
    /// line of each mod that counts as a simulation mod for its patches (decision 6). The load writes it to the log.
    /// </summary>
    public IReadOnlyList<string> PatchReport { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// The patches per mod that holds any (<see cref="ModPatchReport.PerMod"/>), as of the last survey: what the mods screen
    /// shows under each mod.
    /// </summary>
    public IReadOnlyList<ModPatchSummary> PatchSummaries()
    {
        lock (patchLock) return ModPatchReport.PerMod(Patches, HasSimulationCode);
    }

    /// <summary>
    /// The patchers of a simulation failure (mod-surface.md §3.2 P10, <see cref="PatchBlame.Find"/>): the mods whose patched
    /// methods or patch code are on the exception's stack, and every patch of the set on simulation code, as of a survey taken
    /// now. <see cref="PatchBlame.None"/> for a set without patches.
    /// </summary>
    public PatchBlame Blame(Exception failure) => PatchBlame.Find(failure, SurveyPatches(), OwnerOf);

    /// <summary>
    /// Takes the set's patches again (<see cref="Patches"/>, <see cref="PatchReport"/>); a patch that the last survey did not
    /// have is logged as made later, one it had and that is gone as removed. The first survey logs the report.
    /// </summary>
    public IReadOnlyList<ModPatch> SurveyPatches() => SurveyPatches(first: false);

    /// <summary>
    /// The set's patches on simulation code now (<see cref="SurveyPatches()"/>): what a world takes when it is made
    /// (<see cref="Sadk.Engine.Simulation.SimulationCatalog.SimulationPatches"/>).
    /// </summary>
    public IReadOnlyList<ModPatch> SimulationPatches() => SurveyPatches().Where(p => p.Simulation).ToList();

    IReadOnlyList<ModPatch> SurveyPatches(bool first)
    {
        lock (patchLock)
        {
            var now = ModPatches.Survey(OwnerOf, id => mods.Any(m => m.Id == id), IsClientCode);
            if (first)
            {
                Patches = now;
                PatchReport = ModPatchReport.Lines(now, HasSimulationCode);
                foreach (var line in PatchReport) host.Log(line);
                foreach (var m in mods) m.Context.PatchSet = this;
                return now;
            }
            if (!now.SequenceEqual(Patches))
            {
                var report = ModPatchReport.Lines(now, HasSimulationCode);
                foreach (var p in now.Except(Patches))
                {
                    host.Log($"{ModPatchReport.Line(p)} (patched later)");
                    // the identity names a later patch, but its mod's code was taken into the match set and the content
                    // hashes at the load: peers compare the patch's target, not the code behind it, and a world made while
                    // the patch is being made may or may not see it
                    if (p.Simulation)
                        host.Log($"harmony warning: {p.Owner} patched simulation code after the load; make patches on simulation code in OnLoad, so the match identity covers the mod's code");
                }
                foreach (var p in Patches.Except(now)) host.Log($"{ModPatchReport.Line(p)} (patch removed)");
                // a warning or a mod's simulation-mod line that the change brought
                foreach (var line in report.Except(PatchReport).Except(now.Select(ModPatchReport.Line))) host.Log(line);
                Patches = now;
                PatchReport = report;
            }
            return now;
        }
    }

    // the mod whose code an assembly is: one of its assemblies, or any assembly its load context loaded (a library of its bin/)
    string? OwnerOf(Assembly asm)
    {
        var context = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(asm);
        foreach (var m in mods)
            if (m.Code.Contains(asm) || (m.Assemblies is { } own && context == own)) return m.Id;
        return null;
    }

    /// <summary>
    /// Takes back the patches whose patch method is the mod's code but that a Harmony instance of its own made (not
    /// <see cref="ModContext.Harmony"/>, whose <c>UnpatchSelf</c> takes back the rest): a patch left behind would keep the mod's
    /// code loaded and patch the next set's simulation unseen.
    /// </summary>
    void UnpatchOwnCode(LoadedMod m)
    {
        foreach (var original in HarmonyLib.Harmony.GetAllPatchedMethods().ToList())
        {
            if (HarmonyLib.Harmony.GetPatchInfo(original) is not { } info) continue;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).Concat(info.ILManipulators).ToList())
                if (p.owner != m.Context.Harmony.Id && p.PatchMethod?.DeclaringType?.Assembly is { } asm && OwnerOf(asm) == m.Id)
                    m.Context.Harmony.Unpatch(original, p.PatchMethod);
        }
    }

    bool HasSimulationCode(string id) => mods.Any(m => m.Id == id && m.SimulationCode.Count > 0);

    bool IsClientCode(Assembly asm)
    {
        foreach (var m in mods)
            if (m.Code.Contains(asm) && !m.SimulationCode.Contains(asm)) return true;
        return false;
    }

    void ClearPatches()
    {
        lock (patchLock)
        {
            Patches = Array.Empty<ModPatch>();
            PatchReport = Array.Empty<string>();
        }
    }
}
