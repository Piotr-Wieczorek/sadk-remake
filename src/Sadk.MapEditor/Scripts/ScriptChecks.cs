using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// Check map's rule of the map's C# script (docs/remake/map-editor.md §6.2): it compiles, what the compiler warns of, and that a Lua script
/// beside it does not run.
/// </summary>
[ModApi(Since = "0.3")]
public static class ScriptChecks
{
    /// <summary>
    /// The check's id in <see cref="MapChecks.Registry"/>.
    /// </summary>
    public const string CheckId = "core.mapeditor.check.scripts";

    internal static void Register(Sadk.Engine.Mods.Registrar to) => to.Register(MapChecks.Registry, new MapCheck(CheckId, 495, Run) { Format = MapFormat.Remake });

    public static IEnumerable<MapProblem> Run(MapCheckInput input)
    {
        if (input.Scripts.Count == 0) yield break;
        foreach (var d in input.ScriptBuild?.Check(input.Name ?? "", input.Scripts) ?? [])
            yield return new MapProblem(d.Severity == DiagnosticSeverity.Error ? ProblemLevel.Error : ProblemLevel.Warning, MapScriptBuild.Line(d), null);
        if (HasLua(input.Package)) yield return new MapProblem(ProblemLevel.Warning, Locale.Fetch("!core.mapeditor.scripts.luatoo"), null);
    }

    // the map's main Lua script, as the game finds it (MatchMaps): script/<name>.lua
    static bool HasLua(byte[]? package)
    {
        if (package is null) return false;
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(package), System.IO.Compression.ZipArchiveMode.Read);
        string name = (string?)MapFormats.Manifest(package)?.Attribute("name") ?? "";
        return zip.Entries.Any(e => string.Equals(e.FullName.Replace('\\', '/'), $"script/{name}.lua", StringComparison.OrdinalIgnoreCase));
    }
}
