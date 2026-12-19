using Core.Game.Editing;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Content;

/// <summary>
/// Check map's rule of the map's own content (docs/remake/map-editor.md §4.4, §4.2), in every format: cells whose texture and places
/// whose ambient sound no loaded mod has (the map's own content is missing: its package lost the content mod, or the map was set to the
/// Original format without replacing them), and textures or sounds of the map's own that the open editor has not loaded yet.
/// </summary>
[ModApi(Since = "0.3")]
public static class ContentChecks
{
    /// <summary>
    /// The check's id in <see cref="MapChecks.Registry"/>.
    /// </summary>
    public const string CheckId = "core.mapeditor.check.content";

    internal static void Register(Sadk.Engine.Mods.Registrar to) => to.Register(MapChecks.Registry, new MapCheck(CheckId, 495, Run));

    public static IEnumerable<MapProblem> Run(MapCheckInput input)
    {
        var grid = input.Grid;
        int cells = 0;
        MapPos? first = null;
        var missing = new HashSet<int>();
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
            {
                var c = new MapPos(x, y);
                int id = grid.PatternAt(c);
                if (input.Registry.TryGetById(BaseKinds.Pattern, id, out _)) continue;
                cells++;
                first ??= c;
                missing.Add(id);
            }
        if (cells > 0) yield return new MapProblem(ProblemLevel.Error, string.Format(Locale.Fetch("!core.mapeditor.content.check.textures"), cells, missing.Count), first);
        int places = 0;
        MapPos? at = null;
        foreach (var a in new MapEditing(input.World).Ambients)
            if (!input.Registry.TryGetById(BaseKinds.Sound, a.Sound, out _))
            {
                places++;
                at ??= a.Cell;
            }
        if (places > 0) yield return new MapProblem(ProblemLevel.Error, string.Format(Locale.Fetch("!core.mapeditor.content.check.sounds"), places), at);
        if (OwnContent.Of(input.Mods) is not { } own) yield break;
        var notLoaded = own.Textures.Where(t => !input.Registry.TryGet(BaseKinds.Pattern, own.KeyOf(t.Key), out _)).Select(t => t.Key)
            .Concat(own.Sounds.Where(s => !input.Registry.TryGet(BaseKinds.Sound, own.KeyOf(s.Key), out _)).Select(s => s.Key)).ToList();
        if (notLoaded.Count > 0)
            yield return new MapProblem(ProblemLevel.Warning, string.Format(Locale.Fetch("!core.mapeditor.content.check.notloaded"), string.Join(", ", notLoaded)), null);
    }
}
