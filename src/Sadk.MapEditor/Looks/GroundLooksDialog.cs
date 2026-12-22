using System.Text;
using Core.Game.Rendering.Terrain;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Text;
using Sadk.Formats.Settings;

namespace Core.MapEditor.Content;

/// <summary>
/// Edit, Ground looks (<c>core.mapeditor.groundlooks</c>, docs/remake/map-editor.md §4.5): a look of the map's own, started from a look
/// of the table (its type part, light and flags), its type part written in the dialog's text field and tried on the ground at once: a
/// pause in the typing compiles it (both passes, for the patch meshes and for the terrain on the graphics processor) and draws a texture
/// of the map through it around the view's centre (<see cref="TestPatch"/>). What the compiler says is listed in the dialog by the type
/// part's lines and marked in the text; while the text does not compile the ground keeps the last look that did. Keep writes the look
/// into the map's content mod (<see cref="OwnContent"/>) and opens the map again with it, as a texture of the map's own; New texture can
/// then give a texture the look. The remake's own: the original's editor has no looks of a map's own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class GroundLooksDialog : EditDialog
{
    public const string DialogId = "core.mapeditor.groundlooks";

    /// <summary>
    /// How long the typing pauses before the text is tried, in seconds.
    /// </summary>
    public const double TryAfter = 0.6;

    static readonly Color ErrorLine = new(0.75f, 0.2f, 0.15f, 0.35f);

    readonly TestPatch patch;
    TerrainTypes types = new();
    List<TerrainPattern> patterns = new();
    List<string> lights = new();
    OptionButton? which, from, light, on;
    LineEdit? title;
    CheckBox? cube, mirror;
    CodeEdit? part;
    VBoxContainer? errors;
    Godot.Timer? pause;
    // the map's own look being changed, or null for a new one
    string? editing;
    bool filling;

    public GroundLooksDialog(EditorContext context) : base(context, "!core.mapeditor.looks.title") => patch = new TestPatch(context);

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override string ApplyText => "!core.mapeditor.looks.keep";
    protected override Vector2I Size => new(660, 860);
    protected override bool BesideTheView => true;

    /// <summary>
    /// The look as the rows give it (its key the changed look's, else empty).
    /// </summary>
    public OwnLook Look => new()
    {
        Key = editing ?? "", Title = title?.Text.Trim() ?? "", Light = light is { Selected: >= 0 } l ? lights[l.Selected] : "diffuse",
        EnvironmentCube = cube?.ButtonPressed ?? false, Mirror = mirror?.ButtonPressed ?? false, Part = part?.Text ?? "",
    };

    /// <summary>
    /// What the last try found wrong (empty: it compiled).
    /// </summary>
    public IReadOnlyList<string> Errors { get; private set; } = [];

    protected override Control BuildContent()
    {
        types = TerrainTypes.Read(Context.Render.Document(TerrainTypes.Path));
        patterns = Context.Shown.Settings.Patterns.Where(p => p.Texture is not null || p.Alias is not null).ToList();
        lights = GroundLooks.Lights(Context.Render.Vfs.EnumerateFiles().Select(e => e.Path));
        if (lights.Count == 0) lights.Add("diffuse");

        var box = new VBoxContainer();
        box.AddChild(Line("!core.mapeditor.looks.about"));
        var grid = new GridContainer { Columns = 2 };
        which = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        which.ItemSelected += i => Choose(which.GetItemMetadata((int)i).AsString() is { Length: > 0 } k ? k : null);
        DialogRows.Row(grid, "!core.mapeditor.looks.which", which);

        var fromRow = new HBoxContainer();
        from = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var t in types.ById.Values.OrderBy(t => t.Id)) from.AddItem(t.Named ? t.Shown : $"{t.Name} ({t.Id})", t.Id);
        fromRow.AddChild(from);
        fromRow.AddChild(Button("!core.mapeditor.looks.start", () => StartFrom(from.GetSelectedId())));
        DialogRows.Row(grid, "!core.mapeditor.looks.from", fromRow);

        title = new LineEdit { PlaceholderText = Locale.Fetch("!core.mapeditor.looks.name.hint"), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        DialogRows.Row(grid, "!core.mapeditor.looks.name", title);
        light = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        foreach (var l in lights) light.AddItem(l);
        light.ItemSelected += _ => Changed();
        DialogRows.Row(grid, "!core.mapeditor.looks.light", light);
        var flags = new HFlowContainer();
        cube = new CheckBox { Text = Locale.Fetch("!core.mapeditor.looks.cube"), TooltipText = Locale.Fetch("!core.mapeditor.looks.cube.about"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        mirror = new CheckBox { Text = Locale.Fetch("!core.mapeditor.looks.mirror"), TooltipText = Locale.Fetch("!core.mapeditor.looks.mirror.about"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        cube.Toggled += _ => Changed();
        mirror.Toggled += _ => Changed();
        flags.AddChild(cube);
        flags.AddChild(mirror);
        DialogRows.Row(grid, "!core.mapeditor.looks.needs", flags);
        on = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        // the textures by the names the object list shows (a pattern no registry entry draws by its own name)
        var shown = Context.Registry.EntriesById(BaseKinds.Pattern).Select(e => e.Definition).OfType<PatternDef>()
            .Where(d => d.GfxName is not null).GroupBy(d => d.GfxName!).ToDictionary(g => g.Key, g => Locale.Fetch(g.First().Name));
        foreach (var p in patterns) on.AddItem(shown.TryGetValue(p.Name, out var n) && n.Length > 0 ? n : p.Name);
        on.ItemSelected += _ => Changed();
        DialogRows.Row(grid, "!core.mapeditor.looks.on", on);
        box.AddChild(grid);

        box.AddChild(Line("!core.mapeditor.looks.part"));
        part = new CodeEdit
        {
            CustomMinimumSize = new Vector2(620, 340), GuttersDrawLineNumbers = true, IndentUseSpaces = false, IndentSize = 4,
            AutoBraceCompletionEnabled = true, SyntaxHighlighter = Highlighter(), WrapMode = TextEdit.LineWrappingMode.None,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        part.TextChanged += Changed;
        box.AddChild(part);
        var buttons = new HBoxContainer();
        buttons.AddChild(Button("!core.mapeditor.looks.try", () => Try()));
        buttons.AddChild(Button("!core.mapeditor.content.hide", patch.Hide));
        buttons.AddChild(Button("!core.mapeditor.looks.remove", Remove));
        box.AddChild(buttons);
        errors = new VBoxContainer();
        box.AddChild(errors);
        pause = new Godot.Timer { OneShot = true, WaitTime = TryAfter };
        pause.Timeout += () => Try();
        box.AddChild(pause);
        FillWhich(null);
        SelectPattern(PatternAtCentre());
        Choose(null);
        return box;
    }

    protected override void OnClosing() => patch.Dispose();

    // ── The rows ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Shows the map's own look of a key (null: a new one, started from the plain look of the table's first entry).
    /// </summary>
    public void Choose(string? key)
    {
        var own = key is not null ? Context.Session.OwnContent?.Look(key) : null;
        editing = own?.Key;
        if (own is not null) Show(own);
        else if (from is not null && from.ItemCount > 0) StartFrom(from.GetItemId(Math.Max(0, from.Selected)));
        FillWhich(editing);
    }

    /// <summary>
    /// Starts the look from a look of the table (its number): its type part, light and flags replace the rows'.
    /// </summary>
    public bool StartFrom(int type)
    {
        if (!types.Has(type) || types.Get(type) is not { } t) return false;
        var look = GroundLooks.From(t, Read, out var problem);
        if (look is null)
        {
            Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), problem));
            return false;
        }
        if (from is not null && from.GetItemIndex(type) is >= 0 and var at) from.Select(at);
        var title0 = editing is not null || title is null || title.Text.Trim().Length > 0 ? title?.Text : string.Format(Locale.Fetch("!core.mapeditor.looks.copyof"), t.Shown);
        Show(look with { Title = title0 ?? "" });
        return true;
    }

    /// <summary>
    /// Takes the rows' values from a look (a script flow's, <c>core.mapeditor.looks.preview</c>) and tries it.
    /// </summary>
    public void Take(OwnLook look)
    {
        Show(look);
        Try();
    }

    /// <summary>
    /// Chooses the texture the look is tried on, by its pattern's name; false when the map has none of the name.
    /// </summary>
    public bool TryOn(string pattern)
    {
        int at = patterns.FindIndex(p => p.Name == pattern);
        if (at < 0 || on is null) return false;
        on.Select(at);
        return true;
    }

    void Show(OwnLook look)
    {
        filling = true;
        if (title is not null) title.Text = look.Title;
        if (light is not null)
        {
            int at = lights.IndexOf(look.Light);
            if (at < 0)
            {
                lights.Add(look.Light);
                light.AddItem(look.Light);
                at = lights.Count - 1;
            }
            light.Select(at);
        }
        if (cube is not null) cube.ButtonPressed = look.EnvironmentCube;
        if (mirror is not null) mirror.ButtonPressed = look.Mirror;
        if (part is not null) part.Text = look.Part;
        filling = false;
        Changed();
    }

    void FillWhich(string? select)
    {
        if (which is null) return;
        which.Clear();
        foreach (var l in Context.Session.OwnContent?.Looks ?? [])
        {
            which.AddItem(l.Title.Length > 0 ? l.Title : l.Key);
            which.SetItemMetadata(which.ItemCount - 1, l.Key);
            if (l.Key == select) which.Select(which.ItemCount - 1);
        }
        which.AddItem(Locale.Fetch("!core.mapeditor.looks.new"));
        which.SetItemMetadata(which.ItemCount - 1, "");
        if (select is null) which.Select(which.ItemCount - 1);
    }

    // the pattern under the view's centre, which the look is tried on at first
    string? PatternAtCentre()
    {
        if (Context.PointAt(Context.Camera.Focus) is not { } point) return null;
        return Context.Shown.PatternOf(Context.Map.PatternAt(point.Cell))?.Name;
    }

    void SelectPattern(string? name)
    {
        if (on is null || on.ItemCount == 0) return;
        int at = name is null ? -1 : patterns.FindIndex(p => p.Name == name);
        on.Select(Math.Max(0, at));
    }

    void Changed()
    {
        if (filling || pause is null || !pause.IsInsideTree()) return;
        pause.Start(TryAfter);
    }

    // ── Trying and keeping ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Compiles the look as the rows give it and, when every pass compiles, draws the texture tried on through it around the view's
    /// centre; else lists the errors and keeps the ground as the last look that compiled. Returns whether it compiled.
    /// </summary>
    public bool Try()
    {
        pause?.Stop();
        var look = Look;
        var (solid, found) = Compile(look);
        ShowErrors(found);
        if (found.Count > 0)
        {
            Say(patch.Shown ? "!core.mapeditor.looks.keptlast" : "!core.mapeditor.looks.noneyet");
            return false;
        }
        if (on is null || on.Selected < 0 || on.Selected >= patterns.Count)
        {
            Say("!core.mapeditor.looks.nopattern");
            return true;
        }
        Say(patch.ShowPattern(patterns[on.Selected], solid!, look.EnvironmentCube) ? "!core.mapeditor.looks.tried" : "!core.mapeditor.content.nothingshown");
        return true;
    }

    // every pass of the look compiled for the patch meshes and for the terrain on the graphics processor: the patch's shader and what
    // the compiler says, each error once with the passes it is found in when not all
    (Shader? Solid, List<string> Errors) Compile(OwnLook look)
    {
        var folder = "vfs://" + Context.Session.OwnContentOrNew().LookFolder;
        Shader? solid = null;
        var seen = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var lines = new HashSet<int>();
        int variants = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var w in GroundLooks.WrappersOf(look))
            foreach (var gpu in new[] { false, true })
            {
                variants++;
                var test = GroundLooks.Test(look, w, folder, gpu);
                var (shader, found) = ShaderCheck.Compile(test.Code);
                if (w == LookWrapper.Solid && !gpu) solid = shader;
                foreach (var e in found)
                {
                    string where;
                    if (e.File.Length == 0 && test.PartLineOf(e.Line) is { } pl)
                    {
                        where = string.Format(Locale.Fetch("!core.mapeditor.looks.line"), pl);
                        lines.Add(pl - 1);
                    }
                    else where = e.File.Length > 0 ? $"{e.File}:{e.Line}" : string.Format(Locale.Fetch("!core.mapeditor.looks.wrapperline"), e.Line);
                    var text = $"{where}: {e.Text}";
                    if (!seen.TryGetValue(text, out var passes)) seen[text] = passes = new List<string>();
                    passes.Add(Locale.Fetch($"!core.mapeditor.looks.pass.{w.ToString().ToLowerInvariant()}{(gpu ? ".gpu" : "")}"));
                }
            }
        GD.Print($"core.mapeditor: ground look tried: {variants} passes compiled in {sw.Elapsed.TotalMilliseconds:F0} ms, {seen.Count} errors");
        MarkLines(lines);
        var list = seen.Select(kv => kv.Value.Count == variants ? kv.Key : $"{kv.Key} ({string.Join(", ", kv.Value)})").ToList();
        return (solid, list);
    }

    void ShowErrors(List<string> found)
    {
        Errors = found;
        if (errors is null) return;
        foreach (var child in errors.GetChildren())
        {
            errors.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var e in found)
        {
            var l = Line(e);
            l.Modulate = new Color(1f, 0.55f, 0.5f);
            errors.AddChild(l);
        }
    }

    void MarkLines(HashSet<int> lines)
    {
        if (part is null) return;
        for (int i = 0; i < part.GetLineCount(); i++) part.SetLineBackgroundColor(i, lines.Contains(i) ? ErrorLine : new Color(0, 0, 0, 0));
    }

    protected override string? Apply(EditScope where)
    {
        if (!Context.Session.Format.OwnContent) return Locale.Fetch("!core.mapeditor.remakeonly");
        var look = Look;
        var (_, found) = Compile(look);
        ShowErrors(found);
        if (found.Count > 0) return Locale.Fetch("!core.mapeditor.looks.fixfirst");
        patch.Hide();
        return OwnLookEdits.Keep(Context, look);
    }

    // the look changed is taken out of the map's content, unless a texture of the map's own has it
    void Remove()
    {
        if (editing is not { } key) return;
        Say(OwnLookEdits.Remove(Context, key));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────────────────────

    string? Read(string logicalPath) =>
        Context.Render.Vfs.Find(logicalPath) is { } e ? Encoding.UTF8.GetString(Context.Render.Vfs.ReadAllBytes(e)) : null;

    static Label Line(string text) => new()
    {
        Text = text.StartsWith('!') ? Locale.Fetch(text) : text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
        AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        CustomMinimumSize = new Vector2(600, 0),
    };

    // no button takes the keyboard from the editor's keys
    static Button Button(string text, Action pressed)
    {
        var b = new Button { Text = Locale.Fetch(text), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, FocusMode = Control.FocusModeEnum.None };
        b.Pressed += pressed;
        return b;
    }

    // the shading language's words in colours, as Godot's shader editor marks them
    static CodeHighlighter Highlighter()
    {
        var h = new CodeHighlighter
        {
            NumberColor = new Color(0.63f, 1f, 0.88f), SymbolColor = new Color(0.67f, 0.79f, 1f), FunctionColor = new Color(0.34f, 0.7f, 1f),
            MemberVariableColor = new Color(0.74f, 0.88f, 1f),
        };
        foreach (var w in new[] { "void", "float", "int", "bool", "vec2", "vec3", "vec4", "ivec2", "ivec4", "mat3", "mat4", "sampler2D",
                     "samplerCube", "uniform", "const", "in", "out", "inout", "struct", "varying" })
            h.AddKeywordColor(w, new Color(1f, 0.55f, 0.65f));
        foreach (var w in new[] { "if", "else", "for", "while", "return", "break", "continue", "true", "false" })
            h.AddKeywordColor(w, new Color(1f, 0.44f, 0.52f));
        h.AddColorRegion("//", "", new Color(0.5f, 0.55f, 0.6f), true);
        h.AddColorRegion("/*", "*/", new Color(0.5f, 0.55f, 0.6f));
        h.AddColorRegion("#", "", new Color(1f, 0.75f, 0.45f), true);
        h.AddColorRegion("\"", "\"", new Color(1f, 0.93f, 0.63f));
        return h;
    }
}

/// <summary>
/// The map's own ground looks kept and removed in an open editor (docs/remake/map-editor.md §4.5), as the dialog and the intents do it:
/// the content mod with the look in the map's mods (<see cref="EditorContext.ApplyContent"/>, which saves the map and opens it again for
/// the table to have the look).
/// </summary>
[ModApi(Since = "0.3")]
public static class OwnLookEdits
{
    /// <summary>
    /// Keeps a look: a new one (no key: one made from its title), or in place of the one of its key. Returns what to say;
    /// <paramref name="ask"/> false saves and opens the map again without the question.
    /// </summary>
    public static string Keep(EditorContext c, OwnLook look, bool ask = true)
    {
        if (!c.Session.Format.OwnContent) return Locale.Fetch("!core.mapeditor.remakeonly");
        if (look.Part.Trim().Length == 0) return Locale.Fetch("!core.mapeditor.looks.nopart");
        var content = c.Session.OwnContentOrNew();
        bool changed = look.Key.Length > 0 && content.Look(look.Key) is not null;
        if (look.Key.Length > 0 && !changed) return string.Format(Locale.Fetch("!core.mapeditor.content.unknown"), look.Key);
        var kept = changed ? look : look with { Key = content.FreeKey(look.Title, "look") };
        return c.ApplyContent(content.With(kept), changed ? "!core.mapeditor.content.changed" : "!core.mapeditor.looks.made", ask);
    }

    /// <summary>
    /// The map's own textures that have a look of the map's own.
    /// </summary>
    public static IEnumerable<OwnTexture> TexturesOf(OwnContent content, string key) => content.Textures.Where(t => t.Look == content.KeyOf(key));

    /// <summary>
    /// Removes a look of the map's own, unless one of its textures has it. Returns what to say.
    /// </summary>
    public static string Remove(EditorContext c, string key, bool ask = true)
    {
        if (c.Session.OwnContent is not { } content || content.Look(key) is null) return string.Format(Locale.Fetch("!core.mapeditor.content.unknown"), key);
        var users = TexturesOf(content, key).Select(t => t.Names.Values.FirstOrDefault() ?? t.Key).ToList();
        if (users.Count > 0) return string.Format(Locale.Fetch("!core.mapeditor.looks.used"), string.Join(", ", users));
        return c.ApplyContent(content.Without(key), "!core.mapeditor.content.removed", ask);
    }
}
