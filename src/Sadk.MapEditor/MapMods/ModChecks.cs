using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// Check map's rule of the map's mods (docs/remake/map-editor.md §6.1), each with the way to fix it: content of a mod that the map neither
/// carries nor requires, a required mod that is not installed as the map needs it, a carried mod that does not read or does not load in
/// this version of the game.
/// </summary>
[ModApi(Since = "0.3")]
public static class ModChecks
{
    /// <summary>
    /// The check's id in <see cref="MapChecks.Registry"/>.
    /// </summary>
    public const string CheckId = "core.mapeditor.check.mods";

    internal static void Register(Sadk.Engine.Mods.Registrar to) => to.Register(MapChecks.Registry, new MapCheck(CheckId, 490, Run) { Format = MapFormat.Remake });

    public static IEnumerable<MapProblem> Run(MapCheckInput input)
    {
        var uses = ModUses.Of(new Core.Game.Editing.MapEditing(input.World), input.Catalog, input.Map);
        foreach (var use in uses.GroupBy(u => u.Mod))
            if (input.Mods.UseOf(use.Key) == MapModUse.None)
                yield return Problem(ProblemLevel.Warning, "unnamed", TitleOf(input, use.Key), use.Sum(u => u.Count));
        foreach (var p in input.Mods.Brings.Problems.Errors) yield return new MapProblem(ProblemLevel.Error, p.Message, null);
        foreach (var m in MapModSet.For(input.Mods.Brings, input.Installed.Catalog, input.Installed.Enabled, withCode: true).Missing)
            yield return new MapProblem(ProblemLevel.Error, m.Text, null);
        foreach (var m in input.Mods.Brings.Mods)
            if (!m.Source.Manifest.Engine.Contains(EngineInfo.Version))
                yield return Problem(ProblemLevel.Error, "engine", m.Source.Manifest.Title, m.Source.Manifest.Version, VersionWords.Of(m.Source.Manifest.Engine), EngineInfo.Version);
    }

    static MapProblem Problem(ProblemLevel level, string key, params object?[] args) =>
        new(level, string.Format(Locale.Fetch("!core.mapeditor.mods.check." + key), args), null);

    static string TitleOf(MapCheckInput input, string id) => input.Installed.Catalog.Find(id)?.Manifest.Title ?? id;
}
