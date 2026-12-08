namespace Sadk.Engine.Mods;

/// <summary>
/// The check that a mod built on a built-in mod (<c>core.game</c>, <c>core.mainmenu</c>: <see cref="ModOrigin.BuiltIn"/>) names
/// the versions it works with (mod-surface.md §3.1 P5). The built-in mods carry the engine's version
/// (<see cref="EngineInfo.Version"/>), which a break of the marked surface raises by a minor in 0.x; a mod that requires them
/// without a range loads with every version, also one that broke it, and fails only when its changed code runs, possibly in a
/// match. <c>validate-mods</c> prints the warnings.
/// </summary>
public static class BuiltInRanges
{
    /// <summary>
    /// A warning for each mod of <paramref name="mods"/> (a loaded set, in load order) that uses a built-in mod of the set
    /// without a bounded <c>&lt;Requires version&gt;</c> range for it: one that names the built-in mod among its dependencies, or
    /// whose loaded code references one of the built-in mod's assemblies (<see cref="ModManifest.SimulationAssemblies"/>,
    /// <see cref="ModManifest.ClientAssemblies"/>; a host without client code loads no client assembly, so only the
    /// dependencies tell of those).
    /// </summary>
    public static IReadOnlyList<Diagnostic> Missing(IEnumerable<LoadedMod> mods)
    {
        var list = mods.ToList();
        var warnings = new List<Diagnostic>();
        foreach (var builtIn in list.Where(m => m.Source.Origin == ModOrigin.BuiltIn))
        {
            var manifest = builtIn.Source.Manifest;
            var assemblies = manifest.SimulationAssemblies.Concat(manifest.ClientAssemblies)
                .Select(Path.GetFileNameWithoutExtension).OfType<string>().ToHashSet(StringComparer.Ordinal);
            foreach (var m in list.Where(m => m.Source.Origin != ModOrigin.BuiltIn))
            {
                var named = m.Source.Manifest.Dependencies.Where(d => d.Id == manifest.Id && d.Kind != DependencyKind.Incompatible).ToList();
                if (named.Exists(d => d.Kind == DependencyKind.Requires && !d.Range.Unbounded)) continue;
                var referenced = m.Code.SelectMany(a => a.GetReferencedAssemblies()).Select(r => r.Name)
                    .FirstOrDefault(n => n is not null && assemblies.Contains(n));
                if (named.Count == 0 && referenced is null) continue;
                warnings.Add(new Diagnostic(m.Id, DiagnosticSeverity.Warning, "mod.xml",
                    $"uses {manifest.Id} ({(referenced is not null ? $"its code references {referenced}" : "a dependency")}) without a version " +
                    $"range: add <Requires id=\"{manifest.Id}\" version=\"^{manifest.Version.Major}.{manifest.Version.Minor}\"/>, so that a " +
                    $"{manifest.Id} which may break the mod refuses it at load"));
            }
        }
        return warnings;
    }
}
