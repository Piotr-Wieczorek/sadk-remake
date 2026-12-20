using Core.Game.Editing;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Text;

namespace Core.MapEditor.Generate;

/// <summary>
/// Generate, Generate map (<c>core.mapeditor.generate.map</c>; docs/remake/map-editor.md §3, Generate): a map from the settings
/// (<see cref="GeneratorSettingsDialog"/>), made either
/// <list type="bullet">
/// <item><b>on the open map</b>, inside Where, as one undo step (the original's generators both work on the open map: the Infomap
/// tool, S 006048f0, and the terrain generator's map mode, S 006b24f0); or</item>
/// <item><b>as a new map</b> of a chosen size, ground and height, made as File, New makes one (<see cref="NewMaps"/>) and generated
/// on before the editor opens it; the generation is its first undo step, so Undo gives the empty map back.</item>
/// </list>
/// What the generator says (a picture it cannot read, ids the registry lacks) is shown in the dialog.
/// </summary>
public sealed class GenerateMapDialog(EditorContext context, Func<EditorView?> view) : EditDialog(context, "!core.mapeditor.generate.map.title")
{
    /// <summary>
    /// The dialog's id (<see cref="MapEditorParts.Dialogs"/>).
    /// </summary>
    public const string DialogId = "core.mapeditor.generate.map";

    bool newMap;
    int width = 128, height = 128, elevation, ground;
    string name = "";
    Label? generatorLine;
    Control? newRows;
    OptionButton? targetChoice;
    LineEdit? nameEdit;
    SpinBox? widthBox, heightBox, elevationBox;
    IReadOnlyList<Sadk.Engine.Registry.RegistryEntry> grounds = [];

    /// <summary>
    /// Whether Apply makes a new map (else it works on the open one).
    /// </summary>
    public bool NewMap
    {
        get => newMap;
        set
        {
            newMap = value;
            if (newRows is not null) newRows.Visible = value;
        }
    }

    protected override bool CanCollect => false;
    protected override bool AppliesAsEdit => !newMap;
    protected override string ApplyText => "!core.mapeditor.generate.map.apply";
    protected override Vector2I Size => new(660, 440);

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        var head = new HBoxContainer();
        generatorLine = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        head.AddChild(generatorLine);
        var settings = new Button { Text = Locale.Fetch("!core.mapeditor.generate.map.settings"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        settings.Pressed += () => Context.OpenDialog(GeneratorSettingsDialog.DialogId);
        head.AddChild(settings);
        box.AddChild(head);
        ShowGenerator();
        MapGenerators.Registry.Current.Changed += ShowGenerator;

        targetChoice = DialogRows.Choice(["!core.mapeditor.generate.map.open", "!core.mapeditor.generate.map.new"], newMap ? 1 : 0, i => NewMap = i == 1);
        box.AddChild(DialogRows.Grid(("!core.mapeditor.generate.map.target", targetChoice)));

        name = Locale.Fetch("!core.mapeditor.file.untitled");
        grounds = NewMaps.Grounds(Context.Registry);
        nameEdit = new LineEdit { Text = name, SelectAllOnFocus = true };
        nameEdit.TextChanged += t => name = t;
        // the sizes in steps of the renderer's blocks, as File, New offers them
        SpinBox Size(int value, Action<double> set) =>
            DialogRows.Number(16, 1024, Core.Game.Rendering.MapGeometry.BlockCells, value, set);
        var groundChoice = DialogRows.Choice(grounds.Select(g => g.Definition is PatternDef pd && pd.Name.Length > 0 ? $"{pd.Name} ({g.Key})" : g.Key), 0,
            i => ground = i);
        var grid = DialogRows.Grid(
            ("!core.mapeditor.file.name", nameEdit),
            ("!core.mapeditor.file.width", widthBox = Size(width, v => width = (int)v)),
            ("!core.mapeditor.file.height", heightBox = Size(height, v => height = (int)v)),
            ("!core.mapeditor.file.ground", groundChoice),
            ("!core.mapeditor.file.elevation", elevationBox = DialogRows.Number(-20000, 20000, 10, elevation, v => elevation = (int)v)));
        grid.Visible = newMap;
        newRows = grid;
        box.AddChild(grid);
        return box;
    }

    /// <summary>
    /// Sets the target as its rows do (<c>core.mapeditor.generate.target</c>, for script flows): the open map, or a new map of the
    /// size, height and name given (a value left out stays).
    /// </summary>
    public void Target(bool asNewMap, int? newWidth = null, int? newHeight = null, int? newElevation = null, string? newName = null)
    {
        NewMap = asNewMap;
        targetChoice?.Select(asNewMap ? 1 : 0);
        if (newWidth is { } w) widthBox?.SetValueNoSignal(width = w);
        if (newHeight is { } h) heightBox?.SetValueNoSignal(height = h);
        if (newElevation is { } e) elevationBox?.SetValueNoSignal(elevation = e);
        if (newName is { } n && nameEdit is not null) nameEdit.Text = name = n;
    }

    void ShowGenerator()
    {
        if (generatorLine is null) return;
        var t = GeneratorMemory.ChosenType();
        generatorLine.Text = string.Format(Locale.Fetch("!core.mapeditor.generate.map.generator"),
            t is null ? Locale.Fetch("!core.mapeditor.generate.none") : Locale.Fetch(t.Text));
    }

    protected override string? Apply(EditScope where)
    {
        if (GeneratorMemory.ChosenType() is not { } type) return "!core.mapeditor.generate.none";
        var generator = type.Create();
        var values = GeneratorMemory.ValuesOf(type.Id, generator);
        if (!newMap)
        {
            var run = new GeneratorRun(Context.Edit, where, values, Context.Registry, VertexFrame.Of(Context.Geometry), GeneratorImages.Load);
            string? said;
            try { said = generator.Generate(run); }
            catch (Exception e)
            {
                // the generator is mod code: whatever it throws reaches the dialog's own rollback as one kind of failure
                throw new InvalidOperationException($"generator '{type.Id}': {e.Message}", e);
            }
            return Report(said, run.Notes);
        }
        if (Context.Mod.Simulation is not { } catalog) return null;
        var scaling = (Context.Geometry.StepX, Context.Geometry.HeightScale, Context.Geometry.StepZ);
        int groundId = ground >= 0 && ground < grounds.Count ? grounds[ground].Id : 0;
        var mapName = EditorMaps.Sanitize(name);
        if (mapName.Length == 0) mapName = "map";
        string? result = null;
        view()?.OpenNewSession(() =>
        {
            EditorSession session;
            try { session = NewMaps.Session(catalog, Context.Registry, NewMaps.Create(Context.Registry, mapName, width, height, groundId, elevation, Context.TribeSetup)); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                Say(e.Message);
                return null;
            }
            var edit = session.Edit;
            edit.Begin(Title);
            var run = new GeneratorRun(edit, EditScope.WholeMap(width, height), values, Context.Registry,
                VertexFrame.For(scaling, edit.Map.VertexWidth, edit.Map.VertexHeight), GeneratorImages.Load);
            string? said;
            try { said = generator.Generate(run); }
            catch (Exception e)
            {
                // the generator is mod code: any exception is reported with its registration id, never thrown into Godot's callback
                edit.Undo(edit.End());
                GD.PushError($"core.mapeditor: generator '{type.Id}': {e}");
                Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), $"{type.Id}: {e.Message}"));
                return null;
            }
            var record = edit.End();
            // a generator that made nothing and said why (no picture given): the open map stays
            if (record.IsEmpty && said is not null)
            {
                Say(said);
                return null;
            }
            edit.Map.RebuildContinents();
            session.History.Add(record);
            result = Report(said, run.Notes);
            return session;
        });
        return result;
    }

    static string? Report(string? said, List<string> notes)
    {
        if (notes.Count == 0) return said;
        var first = said is null ? "" : (said.StartsWith('!') ? Locale.Fetch(said) : said) + " ";
        return first + string.Join(" ", notes);
    }

    protected override void OnClosing() => MapGenerators.Registry.Current.Changed -= ShowGenerator;
}
