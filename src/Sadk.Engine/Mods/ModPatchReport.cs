namespace Sadk.Engine.Mods;

/// <summary>
/// The patches of one mod of a set (mod-surface.md §3.2 P7) as the mods screen shows them under the mod: its patches in the
/// survey's order, how many of them are on simulation code, and whether they make it count as a simulation mod.
/// </summary>
/// <param name="Mod">The mod's id.</param>
/// <param name="Patches">Its patches, in the survey's order (<see cref="ModPatches.Survey"/>).</param>
/// <param name="CountsAsSimulationMod">
/// It patches simulation code and has no simulation code of its own (a client-only mod): mod-surface.md §7 decision 6 counts
/// it as a simulation mod, marked on the mods screen and in the report, not refused.
/// </param>
public sealed record ModPatchSummary(string Mod, IReadOnlyList<ModPatch> Patches, bool CountsAsSimulationMod)
{
    /// <summary>
    /// How many of <see cref="Patches"/> are on simulation code (<see cref="ModPatch.Simulation"/>).
    /// </summary>
    public int SimulationCount => Patches.Count(p => p.Simulation);
}

/// <summary>
/// The patch report of a mod set (mod-surface.md §3.2 P7): the one source of its lines, which the load writes to the log
/// (<see cref="ModSet.PatchReport"/>; <c>validate-mods</c> prints that log) and the mods screen shows per mod
/// (<see cref="PerMod"/>).
/// </summary>
public static class ModPatchReport
{
    /// <summary>
    /// A patch's line: <c>harmony owner: kind Target [surface, side]</c> (<see cref="ModPatch.ToString"/>).
    /// </summary>
    public static string Line(ModPatch patch) => $"harmony {patch}";

    /// <summary>
    /// The line of a mod that counts as a simulation mod for its patches (<see cref="ModPatchSummary.CountsAsSimulationMod"/>).
    /// </summary>
    public static string SimulationModLine(string mod) =>
        $"harmony {mod}: patches simulation code without a simulation assembly, so it counts as a simulation mod";

    /// <summary>
    /// The warning of a method that two or more transpilers rewrite: each rewrites the code as it finds it, so the later one
    /// may no longer find what it looks for.
    /// </summary>
    public static string TranspilerWarning(string target, IEnumerable<string> owners)
    {
        var list = owners.ToList();
        return $"harmony warning: {list.Count} transpilers on {target} ({string.Join(", ", list)})";
    }

    /// <summary>
    /// The report: one line per patch in the survey's order, after a method's lines the warning when two or more transpilers
    /// rewrite it (<see cref="TranspilerWarning"/>), then the line of each mod that counts as a simulation mod for its patches
    /// (<see cref="SimulationModLine"/>), by id. Empty for a set without patches.
    /// </summary>
    /// <param name="patches">the set's patches, in the survey's order</param>
    /// <param name="hasSimulationCode">whether a mod (by id) has simulation code of its own</param>
    public static IReadOnlyList<string> Lines(IReadOnlyList<ModPatch> patches, Func<string, bool> hasSimulationCode)
    {
        var lines = new List<string>();
        foreach (var method in patches.GroupBy(p => p.Target))
        {
            lines.AddRange(method.Select(Line));
            var transpilers = method.Where(p => p.Kind == PatchKind.Transpiler).Select(p => p.Owner).ToList();
            if (transpilers.Count > 1) lines.Add(TranspilerWarning(method.Key, transpilers));
        }
        foreach (var summary in PerMod(patches, hasSimulationCode).Where(s => s.CountsAsSimulationMod))
            lines.Add(SimulationModLine(summary.Mod));
        return lines;
    }

    /// <summary>
    /// The warnings among the report's lines (<see cref="TranspilerWarning"/>), for a screen that shows them apart from the
    /// patches.
    /// </summary>
    public static IReadOnlyList<string> Warnings(IReadOnlyList<ModPatch> patches) =>
        patches.GroupBy(p => p.Target)
            .Select(m => (m.Key, Owners: m.Where(p => p.Kind == PatchKind.Transpiler).Select(p => p.Owner).ToList()))
            .Where(m => m.Owners.Count > 1)
            .Select(m => TranspilerWarning(m.Key, m.Owners))
            .ToList();

    /// <summary>
    /// The patches per mod that holds any, ordered by the mod's id (ordinal), each mod's patches in the survey's order.
    /// </summary>
    /// <param name="patches">the set's patches, in the survey's order</param>
    /// <param name="hasSimulationCode">whether a mod (by id) has simulation code of its own</param>
    public static IReadOnlyList<ModPatchSummary> PerMod(IReadOnlyList<ModPatch> patches, Func<string, bool> hasSimulationCode) =>
        patches.GroupBy(p => p.Owner)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var own = g.ToList();
                return new ModPatchSummary(g.Key, own, own.Any(p => p.Simulation) && !hasSimulationCode(g.Key));
            })
            .ToList();
}
