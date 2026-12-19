using System.Reflection;

namespace Sadk.Engine.Mods;

/// <summary>
/// The engine's own version, the one <c>mod.xml</c>'s <c>&lt;Engine min max&gt;</c> range is checked against.
/// </summary>
public static class EngineInfo
{
    /// <summary>
    /// The game's one version (mod-surface.md §7, decision 4): the engine's and the built-in mods' (<c>core.game</c>,
    /// <c>core.mainmenu</c>, whose <c>mod.xml</c> carry the same), set as <c>SadkVersion</c> in the repository's
    /// <c>Directory.Build.props</c> and stamped into this assembly at build. In 0.x a break of the marked surface
    /// (<see cref="ModApiAttribute"/>) raises the minor, an addition the patch, so a mod's <c>^0.2</c> range refuses the
    /// first version that may break it.
    /// </summary>
    public static readonly SemVer Version = SemVer.Parse(
        typeof(EngineInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "SadkVersion")?.Value
        ?? throw new InvalidOperationException("Sadk.Engine was built without its SadkVersion (Directory.Build.props)"));
}

/// <summary>
/// The one order mods are used in everywhere (docs/remake/mods.md §5): data stages, Harmony patches, file system
/// layers, presentation documents, registrations.
/// </summary>
public static class LoadOrder
{
    /// <summary>
    /// The enabled mods in load order, or the reasons they cannot be loaded, each naming the mods involved. Nothing is
    /// loaded when there is any error. The catalog's built-in mods (the base game, <c>core.game</c> and
    /// <c>core.mainmenu</c>, part of the engine since 2026-10-22) are always in, enabled or not, and come before every
    /// other mod: their asset layers lie directly above the installation, below every mod's. An enabled list that names
    /// them (an old profile, replay or save) is fine. An enabled mod that is not installed (a profile's mod removed from the
    /// mods folder, or retired) is a warning and is left out, so the others still load; a mod that requires it is an error.
    /// A mod's <see cref="ModManifest.LoadBefore"/> puts the mods it names after it when they are in the set; a cycle of those and
    /// the dependencies is an error, and so is a mod that names a built-in mod there.
    /// </summary>
    public static (List<ModSource> Order, Diagnostics Errors) Resolve(ModCatalog catalog, IEnumerable<string> enabled)
    {
        var errors = new Diagnostics();
        var set = new Dictionary<string, ModSource>(StringComparer.Ordinal);
        foreach (var id in enabled.Distinct())
        {
            var m = catalog.Mods.FirstOrDefault(x => x.Id == id && catalog.Loads(x));
            if (m is null) errors.Warning(id, $"the enabled mod \"{id}\" is not installed: left out");
            else set[id] = m;
        }
        foreach (var b in catalog.Mods.Where(x => x.Origin == ModOrigin.BuiltIn)) set[b.Id] = b;
        foreach (var m in set.Values)
        {
            if (!m.Manifest.Engine.Contains(EngineInfo.Version))
                errors.Error(m.Id, $"needs engine {m.Manifest.Engine}, this is {EngineInfo.Version}");
            foreach (var d in m.Manifest.Dependencies)
            {
                set.TryGetValue(d.Id, out var other);
                switch (d.Kind)
                {
                    case DependencyKind.Requires when other is null:
                        errors.Error(m.Id, catalog.Find(d.Id) is { } installed
                            ? $"requires {d.Id} {d.Range}, which is installed ({installed.Manifest.Version}) but not enabled"
                            : $"requires {d.Id} {d.Range}, which is not installed");
                        break;
                    case DependencyKind.Requires or DependencyKind.Optional when other is not null && !d.Range.Contains(other.Manifest.Version):
                        errors.Error(m.Id, $"{(d.Kind == DependencyKind.Requires ? "requires" : "works with")} {d.Id} {d.Range}, but {other.Manifest} is enabled");
                        break;
                    case DependencyKind.Incompatible when other is not null && d.Range.Contains(other.Manifest.Version):
                        errors.Error(m.Id, $"is incompatible with {other.Manifest}");
                        break;
                }
            }
        }
        // a mod comes before the built-in mods only if it is one of them
        foreach (var m in set.Values.Where(x => x.Origin != ModOrigin.BuiltIn))
            foreach (var id in m.Manifest.LoadBefore)
                if (set.TryGetValue(id, out var other) && other.Origin == ModOrigin.BuiltIn)
                    errors.Error(m.Id, $"cannot load before {id}: the built-in mods load before every other mod");
        if (errors.HasErrors) return (new List<ModSource>(), errors);

        // topological order: required and present optional dependencies first; ties by ordinal id so every machine
        // computes the same order from the same set, a map's mods after the player's, so the map's content wins in it
        // (assets.md §7.1). No mod is ordered by its id: a mod that must come after another (to wrap
        // its game rules, say) names it as a dependency, one that must come before another names it in <LoadBefore>
        // (mods.md §5, §14)
        var before = set.Keys.ToDictionary(id => id, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var m in set.Values)
        {
            foreach (var d in m.Manifest.Dependencies)
                if (d.Kind != DependencyKind.Incompatible && set.ContainsKey(d.Id) && d.Id != m.Id) before[m.Id].Add(d.Id);
            // an ordering edge without a dependency: the named mod comes after this one
            foreach (var id in m.Manifest.LoadBefore)
                if (set.ContainsKey(id) && id != m.Id) before[id].Add(m.Id);
            // the built-in mods first: every other mod comes after all of them
            if (m.Origin != ModOrigin.BuiltIn)
                foreach (var b in set.Values.Where(x => x.Origin == ModOrigin.BuiltIn)) before[m.Id].Add(b.Id);
        }
        var order = new List<ModSource>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        var ready = new SortedSet<string>(before.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key), Comparer<string>.Create((a, b) =>
            (set[a].Origin == ModOrigin.Map).CompareTo(set[b].Origin == ModOrigin.Map) is var byMap and not 0 ? byMap : string.CompareOrdinal(a, b)));
        while (ready.Count > 0)
        {
            var id = ready.Min!;
            ready.Remove(id);
            done.Add(id);
            order.Add(set[id]);
            foreach (var (other, deps) in before)
                if (!done.Contains(other) && !ready.Contains(other) && deps.All(done.Contains)) ready.Add(other);
        }
        if (order.Count < set.Count)
        {
            var cycle = set.Keys.Where(id => !done.Contains(id)).Order(StringComparer.Ordinal);
            errors.Error("", $"the dependencies of these mods form a cycle: {string.Join(", ", cycle)}");
            return (new List<ModSource>(), errors);
        }
        return (order, errors);
    }
}
