using Core.Game.Rendering.Terrain;
using Core.MapEditor.Dialogs;
using Core.MapEditor.Generate;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Text;
using Sadk.Formats.Images;

namespace Core.MapEditor.Content;

/// <summary>
/// New texture (docs/remake/map-editor.md §4.4), opened from the Textures section of the object list: a picture, its normal and depth
/// maps each from a file, generated or none, the tiling and depth, the look and the edge, the ground flags, the minimap colour and the
/// name in the map's languages. "Show on the ground" draws it around the view's centre (<see cref="TestPatch"/>) before Keep makes it
/// a texture of the map's own (<see cref="OwnContentEdits"/>). Started for a texture of the map's own, it changes that one. The
/// remake's own: the original's editor has no textures of a map's own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class TextureDialog : ContentDialog
{
    public const string DialogId = "core.mapeditor.content.texture";

    static readonly string[] Sources = ["!core.mapeditor.content.source.none", "!core.mapeditor.content.source.file", "!core.mapeditor.content.source.generated"];

    TextureRequest request;
    readonly TestPatch patch;
    readonly Dictionary<string, LineEdit> names = new(StringComparer.Ordinal);
    LineEdit? picture, normalFile, depthFile;
    OptionButton? normalSource, depthSource, look, edge;
    SpinBox? strength, tile, depth;
    CheckBox? blocked, building, mining, ship, planting;
    ColorPickerButton? colour;
    HBoxContainer? previews;
    bool colourChosen, busy;
    TerrainTypes types = new();

    public TextureDialog(EditorContext context) : base(context, "!core.mapeditor.content.texture.title")
    {
        request = TextureRequest.Defaults(context.Shown.Settings.Patterns);
        patch = new TestPatch(context);
    }

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override string ApplyText => "!core.mapeditor.content.keep";
    protected override Vector2I Size => new(640, 760);
    protected override bool BesideTheView => true;

    /// <summary>
    /// The request as the dialog's rows give it.
    /// </summary>
    public TextureRequest Request => Read();

    public override void Start(string? key)
    {
        var own = key is not null ? Context.Session.OwnContent?.Texture(key) : null;
        request = own is not null ? TextureRequest.Of(own) : TextureRequest.Defaults(Context.Shown.Settings.Patterns);
        colourChosen = own is not null;
        patch.Hide();
        Fill();
        ShowStored(own);
        Say(own is not null ? string.Format(Locale.Fetch("!core.mapeditor.content.texture.changing"), NameOf(own.Names, own.Key)) : "");
    }

    /// <summary>
    /// Takes the rows' values from a request (a script flow, <c>core.mapeditor.content.preview</c>).
    /// </summary>
    public void Take(TextureRequest r)
    {
        request = r;
        colourChosen = r.MiniMapColor is not null;
        Fill();
    }

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        var grid = new GridContainer { Columns = 2 };
        foreach (var lang in Languages())
        {
            var edit = new LineEdit { PlaceholderText = Locale.Fetch("!core.mapeditor.content.name.hint") };
            names[lang] = edit;
            DialogRows.Row(grid, string.Format(Locale.Fetch("!core.mapeditor.content.name"), lang), edit);
        }
        DialogRows.Row(grid, "!core.mapeditor.content.picture", FileRow(out picture, ContentFiles.PictureFilters, PictureChanged));
        normalSource = DialogRows.Choice(Sources, 2, _ => ShowFiles());
        DialogRows.Row(grid, "!core.mapeditor.content.normal", normalSource);
        FileRow(grid, out normalFile, ContentFiles.PictureFilters);
        depthSource = DialogRows.Choice(Sources, 2, _ => ShowFiles());
        DialogRows.Row(grid, "!core.mapeditor.content.depthmap", depthSource);
        FileRow(grid, out depthFile, ContentFiles.PictureFilters);
        strength = DialogRows.Number(1, 64, 0.5, request.Strength, _ => { });
        strength.TooltipText = Locale.Fetch("!core.mapeditor.content.strength.about");
        DialogRows.Row(grid, "!core.mapeditor.content.strength", strength);
        tile = DialogRows.Number(0.5, 500, 0.5, request.TileSize, _ => { });
        tile.TooltipText = Locale.Fetch("!core.mapeditor.content.tile.about");
        DialogRows.Row(grid, "!core.mapeditor.content.tile", tile);
        depth = DialogRows.Number(0, 10, 0.05, request.ParallaxDepth, _ => { });
        depth.TooltipText = Locale.Fetch("!core.mapeditor.content.depth.about");
        DialogRows.Row(grid, "!core.mapeditor.content.depth", depth);
        types = TerrainTypes.Read(Context.Render.Document(TerrainTypes.Path));
        look = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        // the numbered looks with their numbers, the named ones (a mod's, the map's own) by their titles: their numbers are this run's
        foreach (var t in types.ById.Values.OrderBy(t => t.Id))
        {
            look.AddItem(t.Named ? LookTitle(t) : $"{t.Name} ({t.Id})", t.Id);
        }
        DialogRows.Row(grid, "!core.mapeditor.content.look", look);
        edge = DialogRows.Choice(Enumerable.Range(1, Math.Max(1, Context.Shown.Settings.Transitions.Count))
            .Select(i => string.Format(Locale.Fetch("!core.mapeditor.content.edge.n"), i)), 0, _ => { });
        DialogRows.Row(grid, "!core.mapeditor.content.edge", edge);
        var flags = new HFlowContainer();
        CheckBox Flag(string text, string about)
        {
            var b = new CheckBox { Text = Locale.Fetch(text), TooltipText = Locale.Fetch(about), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
            flags.AddChild(b);
            return b;
        }
        building = Flag("!core.mapeditor.content.flag.building", "!core.mapeditor.content.flag.building.about");
        mining = Flag("!core.mapeditor.content.flag.mining", "!core.mapeditor.content.flag.mining.about");
        ship = Flag("!core.mapeditor.content.flag.ship", "!core.mapeditor.content.flag.ship.about");
        planting = Flag("!core.mapeditor.content.flag.planting", "!core.mapeditor.content.flag.planting.about");
        blocked = Flag("!core.mapeditor.content.flag.blocked", "!core.mapeditor.content.flag.blocked.about");
        DialogRows.Row(grid, "!core.mapeditor.content.ground", flags);
        colour = new ColorPickerButton { EditAlpha = false, CustomMinimumSize = new Vector2(0, 26) };
        colour.ColorChanged += _ => colourChosen = true;
        DialogRows.Row(grid, "!core.mapeditor.content.minimap", colour);
        box.AddChild(grid);
        var show = new Button { Text = Locale.Fetch("!core.mapeditor.content.show"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        show.Pressed += () => ShowOnGround();
        var hide = new Button { Text = Locale.Fetch("!core.mapeditor.content.hide"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        hide.Pressed += patch.Hide;
        var buttons = new HBoxContainer();
        buttons.AddChild(show);
        buttons.AddChild(hide);
        box.AddChild(buttons);
        previews = new HBoxContainer();
        box.AddChild(previews);
        box.AddChild(new Label
        {
            Text = Locale.Fetch("!core.mapeditor.content.texture.about"), AutowrapMode = TextServer.AutowrapMode.WordSmart,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, CustomMinimumSize = new Vector2(560, 0),
        });
        Fill();
        return box;
    }

    static IReadOnlyList<string> Languages() =>
        Locale.Current?.Languages is { Count: > 0 } all ? all : [Locale.Language.Length > 0 ? Locale.Language : "en"];

    HBoxContainer FileRow(out LineEdit text, IReadOnlyList<string> filters, Action<string>? changed)
    {
        var row = GeneratorRows.FileRow(() => Window, "", filters, f => changed?.Invoke(f));
        text = row.GetChild<LineEdit>(0);
        return row;
    }

    // a map's file row under its choice, with an empty label that is hidden with it
    void FileRow(GridContainer grid, out LineEdit text, IReadOnlyList<string> filters)
    {
        var row = FileRow(out text, filters, null);
        DialogRows.Row(grid, "", row);
        var label = (Control)grid.GetChild(grid.GetChildCount() - 2);
        row.VisibilityChanged += () => label.Visible = row.Visible;
    }

    // the rows from the request
    void Fill()
    {
        if (picture is null) return;
        foreach (var (lang, edit) in names) edit.Text = request.Names.GetValueOrDefault(lang, "");
        picture.Text = request.Picture;
        normalSource!.Select((int)request.Normal);
        normalFile!.Text = request.NormalFile;
        depthSource!.Select((int)request.Depth);
        depthFile!.Text = request.DepthFile;
        strength!.Value = request.Strength;
        tile!.Value = request.TileSize;
        depth!.Value = request.ParallaxDepth;
        int at = look!.GetItemIndex(request.Look is { } named ? types.Named(named)?.Id ?? -1 : request.Type);
        look.Select(at >= 0 ? at : 0);
        edge!.Select(Math.Clamp(request.Transition, 0, edge.ItemCount - 1));
        blocked!.ButtonPressed = request.Blocked;
        building!.ButtonPressed = request.ForBuilding;
        mining!.ButtonPressed = request.ForMining;
        ship!.ButtonPressed = request.ForShip;
        planting!.ButtonPressed = request.ForPlanting;
        if (request.MiniMapColor is { } m) colour!.Color = new Color(m.R / 255f, m.G / 255f, m.B / 255f);
        else PictureChanged(request.Picture);
        ShowFiles();
    }

    // the file rows of the maps given from a file
    void ShowFiles()
    {
        if (normalFile?.GetParent() is Control nr) nr.Visible = normalSource!.Selected == (int)ReliefSource.Given;
        if (depthFile?.GetParent() is Control dr) dr.Visible = depthSource!.Selected == (int)ReliefSource.Given;
    }

    TextureRequest Read()
    {
        if (picture is null) return request;
        var c = colour!.Color;
        return request with
        {
            Names = names.Where(kv => kv.Value.Text.Trim().Length > 0).ToDictionary(kv => kv.Key, kv => kv.Value.Text.Trim()),
            Picture = picture.Text.Trim(), Normal = (ReliefSource)normalSource!.Selected, NormalFile = normalFile!.Text.Trim(),
            Depth = (ReliefSource)depthSource!.Selected, DepthFile = depthFile!.Text.Trim(), Strength = strength!.Value,
            TileSize = (float)tile!.Value, ParallaxDepth = (float)depth!.Value, Type = look!.GetSelectedId(),
            Look = types.Get(look.GetSelectedId()) is { Named: true } n ? n.Name : null, Transition = edge!.Selected,
            Blocked = blocked!.ButtonPressed, ForBuilding = building!.ButtonPressed, ForMining = mining!.ButtonPressed,
            ForShip = ship!.ButtonPressed, ForPlanting = planting!.ButtonPressed,
            MiniMapColor = colourChosen ? new Rgba((byte)c.R8, (byte)c.G8, (byte)c.B8, 255) : null,
        };
    }

    // a new picture: its mean colour on the minimap unless one was chosen
    void PictureChanged(string file)
    {
        if (colourChosen || file.Length == 0) return;
        try
        {
            var m = TextureMaking.MeanColour(ContentFiles.Picture(file));
            colour!.Color = new Color(m.R / 255f, m.G / 255f, m.B / 255f);
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { Say(e.Message); }
    }

    // the request's pictures made on a worker, then handed to the main thread
    void Make(Action<TextureImages, OwnTexture> done, bool stored)
    {
        if (busy) return;
        var r = Read();
        var content = Context.Session.OwnContentOrNew();
        var old = r.Key is { } k ? content.Texture(k) : null;
        string key = OwnContentEdits.KeyFor(Context, r);
        busy = true;
        Say("!core.mapeditor.content.making");
        Task.Run(() =>
        {
            var images = r.Images(old);
            var texture = stored ? r.Make(key, old) : new OwnTexture
            {
                Key = key, Picture = [], TexScale = r.TileSize > 0 ? 1 / r.TileSize : 1, NrmScale = r.TileSize > 0 ? 1 / r.TileSize : 1,
                Depth = r.ParallaxDepth, Type = r.Type, Transition = r.Transition,
            };
            return (images, texture);
        }).ContinueWith(t => Callable.From(() =>
        {
            busy = false;
            if (Window is null) return;
            if (t.Exception?.GetBaseException() is { } e)
            {
                Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message));
                return;
            }
            done(t.Result.images, t.Result.texture);
        }).CallDeferred());
    }

    /// <summary>
    /// Draws the texture around the view's centre as the rows give it (made on a worker; said when it is there).
    /// </summary>
    public void ShowOnGround() => Make((images, texture) =>
    {
        ShowPreviews(images);
        Say(patch.Show(images, texture, out var problem) ? Locale.Fetch("!core.mapeditor.content.shown")
            : string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), problem ?? Locale.Fetch("!core.mapeditor.content.nothingshown")));
    }, stored: false);

    protected override string? Apply(EditScope where)
    {
        var r = Read();
        if (r.Names.Count == 0) return Locale.Fetch("!core.mapeditor.content.noname");
        if (r.Key is null && r.Picture.Length == 0) return Locale.Fetch("!core.mapeditor.content.nopicture");
        if (Context.Session.Format != MapFormat.Remake) return Locale.Fetch("!core.mapeditor.remakeonly");
        Make((images, texture) =>
        {
            patch.Hide();
            Say(OwnContentEdits.Keep(Context, texture));
        }, stored: true);
        return null;
    }

    void ShowStored(OwnTexture? own)
    {
        if (own is null)
        {
            ShowPreviews(null);
            return;
        }
        ShowPreviews(new TextureImages(TextureMaking.Decode(own.Picture), own.Normal is { } n ? TextureMaking.Decode(n) : null,
            own.DepthMap is { } d ? TextureMaking.Decode(d) : null));
    }

    void ShowPreviews(TextureImages? images)
    {
        if (previews is null) return;
        foreach (var child in previews.GetChildren()) child.QueueFree();
        if (images is null) return;
        foreach (var (image, text) in new[] { (images.Picture, "!core.mapeditor.content.picture"), (images.Normal, "!core.mapeditor.content.normal"), (images.Depth, "!core.mapeditor.content.depthmap") })
        {
            if (image is null) continue;
            var column = new VBoxContainer();
            var img = Image.CreateFromData(image.Width, image.Height, false, Image.Format.Rgba8, image.Pixels);
            column.AddChild(new TextureRect
            {
                Texture = ImageTexture.CreateFromImage(img), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(128, 128),
            });
            column.AddChild(new Label { Text = Locale.Fetch(text), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, HorizontalAlignment = HorizontalAlignment.Center });
            previews.AddChild(column);
        }
    }

    protected override void OnClosing() => patch.Dispose();

    // a named look's title: the map's own by the title its author gave it
    string LookTitle(TerrainType t) =>
        Context.Session.OwnContent?.LookNamed(t.Name) is { } own ? (own.Title.Length > 0 ? own.Title : own.Key) : t.Shown;

    static string NameOf(IReadOnlyDictionary<string, string> names, string key) =>
        names.TryGetValue(Locale.Language, out var n) ? n : names.Values.FirstOrDefault() ?? key;
}
