namespace Sadk.Engine.Mods;

/// <summary>
/// The engine's own version, the one <c>mod.xml</c>'s <c>&lt;Engine min max&gt;</c> range is checked against.
/// </summary>
public static class EngineInfo
{
    public static readonly SemVer Version = new(1, 0, 0);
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
    /// them (an old profile, replay or save) is fine.
    /// </summary>
    public static (List<ModSource> Order, List<string> Errors) Resolve(ModCatalog catalog, IEnumerable<string> enabled)
    {
        var errors = new List<string>();
        var set = new Dictionary<string, ModSource>(StringComparer.Ordinal);
        foreach (var id in enabled.Distinct())
        {
            var m = catalog.Mods.FirstOrDefault(x => x.Id == id && x.Origin != ModOrigin.Received);
            if (m is null) errors.Add($"the enabled mod \"{id}\" is not installed");
            else set[id] = m;
        }
        foreach (var b in catalog.Mods.Where(x => x.Origin == ModOrigin.BuiltIn)) set[b.Id] = b;
        foreach (var m in set.Values)
        {
            if (!m.Manifest.Engine.Contains(EngineInfo.Version))
                errors.Add($"{m.Manifest}: needs engine {m.Manifest.Engine}, this is {EngineInfo.Version}");
            foreach (var d in m.Manifest.Dependencies)
            {
                set.TryGetValue(d.Id, out var other);
                switch (d.Kind)
                {
                    case DependencyKind.Requires when other is null:
                        errors.Add(catalog.Find(d.Id) is { } installed
                            ? $"{m.Manifest} requires {d.Id} {d.Range}, which is installed ({installed.Manifest.Version}) but not enabled"
                            : $"{m.Manifest} requires {d.Id} {d.Range}, which is not installed");
                        break;
                    case DependencyKind.Requires or DependencyKind.Optional when other is not null && !d.Range.Contains(other.Manifest.Version):
                        errors.Add($"{m.Manifest} {(d.Kind == DependencyKind.Requires ? "requires" : "works with")} {d.Id} {d.Range}, but {other.Manifest} is enabled");
                        break;
                    case DependencyKind.Incompatible when other is not null && d.Range.Contains(other.Manifest.Version):
                        errors.Add($"{m.Manifest} is incompatible with {other.Manifest}");
                        break;
                }
            }
        }
        if (errors.Count > 0) return (new List<ModSource>(), errors);

        // topological order: required and present optional dependencies first; ties by ordinal id so every machine
        // computes the same order from the same set. No mod is ordered by its id, refined neither: a mod that must come after
        // another (to wrap its game rules, say) names it as a dependency (mods.md §5, §14)
        var before = set.Keys.ToDictionary(id => id, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var m in set.Values)
        {
            foreach (var d in m.Manifest.Dependencies)
                if (d.Kind != DependencyKind.Incompatible && set.ContainsKey(d.Id) && d.Id != m.Id) before[m.Id].Add(d.Id);
            // the built-in mods first: every other mod comes after all of them
            if (m.Origin != ModOrigin.BuiltIn)
                foreach (var b in set.Values.Where(x => x.Origin == ModOrigin.BuiltIn)) before[m.Id].Add(b.Id);
        }
        var order = new List<ModSource>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        var ready = new SortedSet<string>(before.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key), StringComparer.Ordinal);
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
            errors.Add($"the dependencies of these mods form a cycle: {string.Join(", ", cycle)}");
            return (new List<ModSource>(), errors);
        }
        return (order, errors);
    }
}
