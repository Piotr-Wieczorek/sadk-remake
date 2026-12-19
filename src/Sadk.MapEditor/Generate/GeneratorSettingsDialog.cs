using System.Xml.Linq;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine.Text;

namespace Core.MapEditor.Generate;

/// <summary>
/// Generate, Settings (<c>core.mapeditor.generate.settings</c>; docs/remake/map-editor.md §3, Generate): the generator (one of
/// <see cref="MapGenerators.Registry"/>), its parameters' rows (<see cref="GeneratorRows"/>), a small preview of what they make
/// (<see cref="MapGenerator.Preview"/>) and the presets of its kind (<c>generator.&lt;id&gt;</c>). The settings stay while the game
/// runs (<see cref="GeneratorMemory"/>); the dialog's button opens Generate map, which makes the map from them.
/// </summary>
public sealed class GeneratorSettingsDialog(EditorContext context) : EditDialog(context, "!core.mapeditor.generate.settings.title")
{
    /// <summary>
    /// The dialog's id (<see cref="MapEditorParts.Dialogs"/>).
    /// </summary>
    public const string DialogId = "core.mapeditor.generate.settings";

    /// <summary>
    /// The side of the preview in pixels.
    /// </summary>
    public static int PreviewSide { get; set; } = 160;

    MapGeneratorType? type;
    MapGenerator? generator;
    GeneratorValues? values;
    OptionButton? choice;
    Label? description, previewNote;
    VBoxContainer? rows;
    TextureRect? preview;
    IReadOnlyList<MapGeneratorType> types = [];

    /// <summary>
    /// The generator shown.
    /// </summary>
    public MapGeneratorType? Generator => type;

    /// <summary>
    /// Its values.
    /// </summary>
    public GeneratorValues? Values => values;

    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override bool AppliesAsEdit => false;
    protected override string ApplyText => "!core.mapeditor.generate.settings.generate";
    protected override string? PresetKind => type?.PresetKind;
    protected override Vector2I Size => new(860, 780);

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        choice = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        choice.ItemSelected += i => Choose(types[(int)i].Id);
        box.AddChild(DialogRows.Grid(("!core.mapeditor.generate.settings.generator", choice)));
        description = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(200, 0),
        };
        box.AddChild(description);
        // the parameters' rows, the preview beside them
        var body = new HBoxContainer();
        box.AddChild(body);
        rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        body.AddChild(rows);
        var side = new VBoxContainer { CustomMinimumSize = new Vector2(PreviewSide, 0) };
        body.AddChild(side);
        preview = new TextureRect
        {
            CustomMinimumSize = new Vector2(PreviewSide, PreviewSide), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        };
        side.AddChild(preview);
        previewNote = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            CustomMinimumSize = new Vector2(PreviewSide, 0),
        };
        side.AddChild(previewNote);
        FillChoice();
        Show(GeneratorMemory.ChosenType());
        MapGenerators.Registry.Current.Changed += RegistryChanged;
        return box;
    }

    void FillChoice()
    {
        if (choice is null) return;
        types = MapGenerators.Registry.All();
        choice.Clear();
        foreach (var t in types) choice.AddItem(Locale.Fetch(t.Text));
    }

    void RegistryChanged()
    {
        FillChoice();
        Show(GeneratorMemory.ChosenType());
        PresetKindChanged();
    }

    /// <summary>
    /// Shows a generator's settings (as choosing it does); false when none is registered under the id.
    /// </summary>
    public bool Choose(string id)
    {
        if (MapGenerators.Registry.Get(id) is not { } t) return false;
        GeneratorMemory.Chosen = t.Id;
        Show(t);
        PresetKindChanged();
        return true;
    }

    /// <summary>
    /// Shows the chosen generator's settings again, as they are kept (after a script set them: <c>core.mapeditor.generate.value</c>).
    /// </summary>
    public void Reload()
    {
        Show(GeneratorMemory.ChosenType());
        PresetKindChanged();
    }

    void Show(MapGeneratorType? t)
    {
        if (values is not null) values.Changed -= Refresh;
        type = t;
        generator = t?.Create();
        values = t is not null && generator is not null ? GeneratorMemory.ValuesOf(t.Id, generator) : null;
        if (choice is not null) choice.Select(t is null ? -1 : types.ToList().FindIndex(x => x.Id == t.Id));
        if (description is not null) description.Text = t is { Description.Length: > 0 } ? Locale.Fetch(t.Description) : "";
        Rebuild();
        if (values is not null) values.Changed += Refresh;
    }

    void Rebuild()
    {
        if (rows is null) return;
        foreach (var child in rows.GetChildren()) child.QueueFree();
        if (values is not null) rows.AddChild(GeneratorRows.Build(Context, () => Window, values));
        Refresh();
    }

    void Refresh()
    {
        if (preview is null || previewNote is null) return;
        preview.Texture = null;
        previewNote.Text = "";
        if (generator is null || values is null) return;
        try
        {
            if (generator.Preview(values, PreviewSide, GeneratorImages.Load) is { } image) preview.Texture = GeneratorImages.Texture(image, PreviewSide);
            else previewNote.Text = Locale.Fetch("!core.mapeditor.generate.settings.nopreview");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            previewNote.Text = e.Message;
        }
    }

    protected override XElement? SavePreset() => type is not null && values is not null ? values.Save(type.Id) : null;

    protected override void LoadPreset(XElement body)
    {
        if (values is null) return;
        values.Changed -= Refresh;
        values.Load(body);
        values.Changed += Refresh;
        Rebuild();
    }

    // the dialog's button: Generate map, from these settings
    protected override string? Apply(EditScope where)
    {
        Context.OpenDialog(GenerateMapDialog.DialogId);
        return null;
    }

    protected override void OnClosing()
    {
        MapGenerators.Registry.Current.Changed -= RegistryChanged;
        if (values is not null) values.Changed -= Refresh;
    }
}
