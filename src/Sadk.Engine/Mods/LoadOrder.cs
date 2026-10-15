namespace Sadk.Engine.Mods;

/// The engine's own version, the one `mod.xml`'s `<Engine min max>` range is checked against.
public static class EngineInfo
{
    public static readonly SemVer Version = new(1, 0, 0);
}

/// The one order mods are used in everywhere (docs/remake/mods.md §5): data stages, Harmony patches, file system
/// layers, presentation documents, registrations.
public static class LoadOrder
{
    public const string Base = "base";
    public const string Refined = "refined";

    /// The enabled mods with `base` (and `refined` when enabled) in load order, or the reasons they cannot be loaded,
    /// each naming the mods involved. Nothing is loaded when there is any error.
    public static (List<ModSource> Order, List<string> Errors) Resolve(ModCatalog catalog, IEnumerable<string> enabled)
    {
        var errors = new List<string>();
        var set = new Dictionary<string, ModSource>(StringComparer.Ordinal);
        foreach (var id in new[] { Base }.Concat(enabled).Distinct())
        {
            var m = catalog.Mods.FirstOrDefault(x => x.Id == id && x.Origin != ModOrigin.Received);
            if (m is null) errors.Add(id == Base ? "the base game (mod \"base\") is missing" : $"the enabled mod \"{id}\" is not installed");
            else set[id] = m;
        }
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

        // topological order: required and present optional dependencies first; base, then refined, before all others;
        // ties by ordinal id so every machine computes the same order from the same set
        var before = set.Keys.ToDictionary(id => id, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var m in set.Values)
        {
            foreach (var d in m.Manifest.Dependencies)
                if (d.Kind != DependencyKind.Incompatible && set.ContainsKey(d.Id) && d.Id != m.Id) before[m.Id].Add(d.Id);
            if (m.Id != Base) before[m.Id].Add(Base);
            if (m.Id is not Base and not Refined && set.ContainsKey(Refined)) before[m.Id].Add(Refined);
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
