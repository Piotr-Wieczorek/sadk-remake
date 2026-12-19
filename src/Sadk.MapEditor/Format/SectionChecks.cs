using Sadk.Engine;
using Sadk.Engine.Text;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// Check map's rule of the map's sections (docs/remake/map-editor.md §6): the ones nobody reads (<see cref="Sadk.Engine.Simulation.World.KeptSections"/>),
/// because their mod is not loaded or reads only an older form, of which the editor shows and checks nothing; and, on a map in the
/// Original format, the ones Save leaves out (<see cref="MapPackages.Build"/>), which File, Set map format takes off the map.
/// </summary>
[ModApi(Since = "0.3")]
public static class SectionChecks
{
    /// <summary>
    /// The check's id in <see cref="MapChecks.Registry"/>.
    /// </summary>
    public const string CheckId = "core.mapeditor.check.sections";

    internal static void Register(Sadk.Engine.Mods.Registrar to) => to.Register(MapChecks.Registry, new MapCheck(CheckId, 500, Sections));

    /// <summary>
    /// A warning for each section the map will not be whole without: kept unread, or left out of the saved map.
    /// </summary>
    public static IEnumerable<MapProblem> Sections(MapCheckInput input)
    {
        var kept = input.World.KeptSections.Select(s => s.Id).ToHashSet();
        foreach (var s in input.Map.Sections)
        {
            string? key = input.Format == MapFormat.Original
                ? MapSectionParts.Registry.Get(s.Id) is { Drop: null } ? null : "!core.mapeditor.check.sections.original"
                : !kept.Contains(s.Id) ? null
                : input.World.SectionOwner(s.Id) is null ? "!core.mapeditor.check.sections.kept" : "!core.mapeditor.check.sections.newer";
            if (key is not null) yield return new MapProblem(ProblemLevel.Warning, string.Format(Locale.Fetch(key), s.Id, OwnerOf(s)), null);
        }
    }

    /// <summary>
    /// The mod a section belongs to, as a text: its id, or a word for a section that names none.
    /// </summary>
    internal static string OwnerOf(MapSection section) => section.Owner.Length > 0 ? section.Owner : "?";
}
