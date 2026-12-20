using Sadk.Engine.Mods;
using Core.MapEditor.Generate;
using Sadk.Engine.Intents;

namespace Core.MapEditor;

/// <summary>
/// The Generate menu (docs/remake/map-editor.md §3, Generate, §3.2): its three dialogs (Settings, Generate map, Apply heightmap) and
/// the original's two generators, the Infomap (<see cref="InfomapGenerator"/>) and the noise terrain generator
/// (<see cref="NoiseGenerator"/>), in the open registry a mod adds its own to (<see cref="MapGenerators.Registry"/>).
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadGenerate(Registrar to, List<IDisposable> registrations)
    {
        foreach (var k in GeneratorParameterKinds.Own) to.Register(GeneratorParameterKinds.Registry, k);
        to.Register(MapGenerators.Registry, new MapGeneratorType(NoiseGenerator.Id, "!core.mapeditor.generate.noise", 100,
            () => new NoiseGenerator()) { Description = "!core.mapeditor.generate.noise.description" });
        to.Register(MapGenerators.Registry, new MapGeneratorType(InfomapGenerator.Id, "!core.mapeditor.generate.infomap", 200,
            () => new InfomapGenerator()) { Description = "!core.mapeditor.generate.infomap.description" });
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(GeneratorSettingsDialog.DialogId,
            "!core.mapeditor.item.generate.settings", 100, c => new GeneratorSettingsDialog(c)));
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(GenerateMapDialog.DialogId,
            "!core.mapeditor.item.generate.generate", 110, c => new GenerateMapDialog(c, () => View)));
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(HeightmapDialog.DialogId,
            "!core.mapeditor.item.generate.heightmap", 120, c => new HeightmapDialog(c)));
    }

    /// <summary>
    /// <c>core.mapeditor.generate.use {id}</c>: chooses the generator Settings and Generate map use (as Settings' choice does).
    /// </summary>
    [Handler("core.mapeditor.generate.use")]
    void GenerateUse(EntryId generator)
    {
        if (MapGenerators.Registry.Get(generator.Id) is null)
        {
            View?.Context?.Say(string.Format(Sadk.Engine.Text.Locale.Fetch("!core.mapeditor.generate.unknown"), generator.Id));
            return;
        }
        GeneratorMemory.Chosen = generator.Id;
        (View?.Dialog(GeneratorSettingsDialog.DialogId) as GeneratorSettingsDialog)?.Reload();
    }

    /// <summary>
    /// <c>core.mapeditor.generate.value {id, value}</c>: sets a parameter of the chosen generator (as its row in Settings does).
    /// </summary>
    [Handler("core.mapeditor.generate.value")]
    void GenerateValue(GeneratorValueParams p)
    {
        if (GeneratorMemory.ChosenType() is not { } type) return;
        GeneratorMemory.Set(type.Id, p.Id, p.Value);
        (View?.Dialog(GeneratorSettingsDialog.DialogId) as GeneratorSettingsDialog)?.Reload();
    }

    /// <summary>
    /// <c>core.mapeditor.generate.target {new, width?, height?, elevation?, name?}</c>: the open Generate map dialog's target, as its
    /// rows set it.
    /// </summary>
    [Handler("core.mapeditor.generate.target")]
    void GenerateTarget(GenerateTargetParams p) =>
        (View?.Dialog(GenerateMapDialog.DialogId) as GenerateMapDialog)?.Target(p.New, p.Width, p.Height, p.Elevation, p.Name);

    /// <summary>
    /// <c>core.mapeditor.heightmap.picture {file, black?, white?}</c>: the open Apply heightmap dialog's picture and heights, as its
    /// rows set them.
    /// </summary>
    [Handler("core.mapeditor.heightmap.picture")]
    void HeightmapPicture(HeightmapPictureParams p)
    {
        if (View?.Dialog(HeightmapDialog.DialogId) is not HeightmapDialog d) return;
        if (p.Black is not null || p.White is not null) d.Heights = (p.Black ?? d.Heights.Black, p.White ?? d.Heights.White);
        d.File = p.File;
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.generate.value</c>: the parameter's id and its value as text.
/// </summary>
public sealed record GeneratorValueParams(string Id, string Value);

/// <summary>
/// The parameters of <c>core.mapeditor.generate.target</c>.
/// </summary>
public sealed record GenerateTargetParams(bool New = false, int? Width = null, int? Height = null, int? Elevation = null, string? Name = null);

/// <summary>
/// The parameters of <c>core.mapeditor.heightmap.picture</c>.
/// </summary>
public sealed record HeightmapPictureParams(string File, int? Black = null, int? White = null);
