using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Sadk.Headless;

static partial class Program
{
    /// <summary>
    /// The map a command names: a map of the installation or of the user's folder (<c>&lt;user data&gt;/maps</c>) by its name, or a
    /// package's file; as the name it is found by once its package is mounted (<see cref="MountMaps"/>).
    /// </summary>
    static string MapName(string map) =>
        map.EndsWith(AssetKinds.Map.Extensions[0], StringComparison.OrdinalIgnoreCase) && File.Exists(map) ? Path.GetFileNameWithoutExtension(map) : map;

    /// <summary>
    /// The map packages outside the installation as a layer over it, as the game has them: the one a command names
    /// (<see cref="MapName"/>), or with null every package of the user's folder.
    /// </summary>
    static void MountMaps(VirtualFileSystem vfs, string? map)
    {
        var extension = AssetKinds.Map.Extensions[0];
        var folder = Path.Combine(UserData.Root, "maps");
        var files = map is null ? Directory.Exists(folder) ? Directory.GetFiles(folder, "*" + extension) : []
            : map.Length == 0 ? []
            : File.Exists(map) ? [map] : new[] { Path.Combine(folder, Path.GetFileNameWithoutExtension(map) + extension), Path.Combine(folder, Path.GetFileName(map) + extension) }.Where(File.Exists).Take(1);
        var packages = files.ToDictionary(f => "maps/" + Path.GetFileName(f), File.ReadAllBytes);
        if (packages.Count > 0) vfs.Mount(new MemoryLayer("maps", packages));
    }

    /// <summary>
    /// The mod set for a map (docs/remake/map-editor.md §6.1): the mods <paramref name="enabled"/> names and the map's, as the game loads
    /// them when the map is entered. A map that brings code is loaded with <c>--map-code=allow</c>, or without its code with
    /// <c>--map-code=without</c>; without the option it is refused. Null (after the reason is printed) when the set does not load. The
    /// caller disposes the file system. <paramref name="room"/>: the mods of a room's host, which a joining player loads in place of its own
    /// (docs/remake/mods.md §9.2).
    /// </summary>
    static (ModSet Set, VirtualFileSystem Vfs)? LoadModSetFor(Dictionary<string, string> opts, string output, IReadOnlyList<string> enabled, string map,
        RoomMods? room = null)
    {
        MapAnswer? answer = opts.GetValueOrDefault("map-code") switch
        {
            "allow" => MapAnswer.Allow,
            "without" => MapAnswer.Without,
            null => null,
            var other => throw new InvalidOperationException($"--map-code={other}: allow or without"),
        };
        var catalog = Catalog(opts);
        using var maps = Files(output);
        MountMaps(maps, map);
        var loaded = "";
        var gate = new MapGate(maps, MapConsents.None()) { Always = answer, Installed = () => new InstalledMods(catalog, enabled, loaded) };
        var use = new MapUse(MapName(map), RunsScript: true) { Room = room };
        MapDecision decision;
        try
        {
            decision = gate.Decide(use);
            if (decision.Step == MapStep.Switch)
            {
                loaded = decision.Set.Key;
                decision = gate.Decide(use);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Xml.XmlException)
        {
            Console.WriteLine($"error: {map}: {e.Message}");
            return null;
        }
        switch (decision.Step)
        {
            case MapStep.Refuse:
                foreach (var p in decision.Problems) Console.WriteLine($"error: {p}");
                return null;
            case MapStep.Ask:
                var code = decision.Set.Code.Select(m => $"the mod {m.Manifest}").Concat(decision.Map.Scripts.Select(s => $"the script {s.Name}"));
                Console.WriteLine($"error: the map {decision.Map.Name} brings code of its author's: {string.Join(", ", code)}. " +
                                  "--map-code=allow runs it, --map-code=without goes on without it");
                return null;
        }
        foreach (var m in decision.Map.Mods)
            Console.WriteLine($"map: carries the mod {m.Source.Manifest}" + (decision.Set.Declined.Contains(m.Source) ? ", left out (--map-code=without)"
                : decision.Set.Catalog.Find(m.Source.Id) is { Origin: not ModOrigin.Map } own ? $"; the installed {own.Manifest} is used" : ""));
        foreach (var r in decision.Map.Required) Console.WriteLine($"map: requires the mod {r.Id} {r.Range}");
        var order = Order(opts, decision.Set.Catalog, decision.Set.Enabled);
        if (order is null || LoadModSet(opts, output, order, QuietLog, gate.Admission) is not { } set) return null;
        MountMaps(set.Vfs, map);
        return set;
    }

    /// <summary>
    /// Whether the map's C# script runs (docs/remake/map-editor.md §6.2): with <c>--map-code=allow</c>; a map that has one and no answer
    /// was refused before (<see cref="LoadModSetFor"/>).
    /// </summary>
    static bool AllowsMapCode(Dictionary<string, string> opts) => opts.GetValueOrDefault("map-code") == "allow";

    /// <summary>
    /// <c>verify --map=&lt;name or file&gt;</c>: one map package whole: its mod set loaded, the map read and the match's world built from
    /// it, with what the build warns of; exit code 1 when any of it fails.
    /// </summary>
    static int VerifyMap(Dictionary<string, string> opts, string map)
    {
        var (_, output) = Locate(opts);
        var enabled = opts.TryGetValue("enable", out var list) ? list.Split(',', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
        if (LoadModSetFor(opts, output, enabled, map) is not { } loaded) return 1;
        int code = BuildMap(loaded.Set, loaded.Vfs, MapName(map), opts);
        loaded.Set.Unload();
        loaded.Vfs.Dispose();
        return code;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int BuildMap(ModSet set, VirtualFileSystem vfs, string map, Dictionary<string, string> opts)
    {
        try
        {
            var (read, setup) = BuildMatch(set, vfs, map, opts);
            using var script = set.MatchScripts is { } support ? read.ScriptSource(vfs, support, line => Console.WriteLine($"  script: {line}"), AllowsMapCode(opts)) : null;
            var world = new World(set.Simulation!, setup, new WorldInputs(set.Registry, read.Map, script));
            Console.WriteLine($"map {read.Ref.Path}: {read.Map.Info.Name}, {read.Map.Width} × {read.Map.Height} cells, content {read.Ref.ContentHash[..16]}…, " +
                              $"{read.Map.Sections.Count} sections, {read.CodeFiles.Count} C# scripts");
            foreach (var w in world.BuildWarnings) Console.WriteLine($"  warning: {w}");
            world.Drop();   // built to be checked, never driven: dropped here, its maker (World.Drop)
            return 0;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or InvalidOperationException or MissingTribeException)
        {
            Console.WriteLine($"error: {e.Message}");
            return 1;
        }
    }
}
