using System.Globalization;
using System.Xml.Linq;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine.Text;

namespace Core.MapEditor.Generate;

/// <summary>
/// Generate, Apply heightmap (<c>core.mapeditor.heightmap</c>; docs/remake/map-editor.md §3.2): the picture (picked with Godot's
/// file dialog, as Render map's browse button), the heights of black and white, the gradient between them as a bar with its
/// heights and the map's water level on it, a small preview of the result, Where, Collect (the vertices that would go up, orange,
/// or down, blue) and Apply, one undo step (<see cref="Heightmap"/>). Its presets (kind <c>heightmap</c>) keep the two heights.
/// </summary>
public sealed class HeightmapDialog(EditorContext context) : EditDialog(context, "!core.mapeditor.generate.heightmap.title")
{
    /// <summary>
    /// The dialog's id (<see cref="MapEditorParts.Dialogs"/>).
    /// </summary>
    public const string DialogId = "core.mapeditor.heightmap";

    /// <summary>
    /// The heights of black and white when the dialog opens for the first time: the remake's design values, about the 5th and 95th
    /// percentile of the shipped maps' vertex heights (steinfjord, ship_ahoi, icicles, oases, C01: from −7500 … −5000 to 4800 …
    /// 10200, the water level at −100), so that middle gray is low land.
    /// </summary>
    public static (int Black, int White) StartHeights { get; set; } = (-5000, 10000);

    /// <summary>
    /// The side of the preview in pixels.
    /// </summary>
    public static int PreviewSide { get; set; } = 160;

    static string lastFile = "";
    static (int Black, int White)? lastHeights;

    string file = lastFile;
    int black = (lastHeights ?? StartHeights).Black, white = (lastHeights ?? StartHeights).White;
    RasterImage? image;
    SpinBox? blackBox, whiteBox;
    HBoxContainer? fileRow;
    Control? bar;
    Label? low, high, water, info;
    TextureRect? preview;

    /// <summary>
    /// The picture's file (empty: none).
    /// </summary>
    public string File
    {
        get => file;
        set
        {
            file = value.Trim();
            lastFile = file;
            if (fileRow?.GetChild(0) is LineEdit edit && edit.Text != file) edit.Text = file;
            Load();
        }
    }

    /// <summary>
    /// The heights of black and white.
    /// </summary>
    public (int Black, int White) Heights
    {
        get => (black, white);
        set
        {
            (black, white) = value;
            lastHeights = value;
            if (blackBox is not null) blackBox.SetValueNoSignal(black);
            if (whiteBox is not null) whiteBox.SetValueNoSignal(white);
            Refresh();
        }
    }

    protected override string? PresetKind => "heightmap";
    protected override Vector2I Size => new(540, 560);

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        fileRow = GeneratorRows.FileRow(() => Window, file, ["*.png, *.bmp, *.tga, *.jpg, *.jpeg, *.webp, *.exr, *.dds ; Pictures"], f => File = f);
        blackBox = DialogRows.Number(-1_000_000, 1_000_000, 10, black, v => Heights = ((int)v, white));
        whiteBox = DialogRows.Number(-1_000_000, 1_000_000, 10, white, v => Heights = (black, (int)v));
        box.AddChild(DialogRows.Grid(("!core.mapeditor.generate.heightmap.file", fileRow), ("!core.mapeditor.generate.heightmap.black", blackBox),
            ("!core.mapeditor.generate.heightmap.white", whiteBox)));
        info = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(info);
        // the gradient bar: black to white, the heights at its ends, the water level marked on it
        bar = new Control { CustomMinimumSize = new Vector2(0, 22), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        bar.Draw += DrawBar;
        box.AddChild(bar);
        var labels = new HBoxContainer();
        low = new Label { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        water = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Center,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        high = new Label { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        labels.AddChild(low);
        labels.AddChild(water);
        labels.AddChild(high);
        box.AddChild(labels);
        preview = new TextureRect
        {
            CustomMinimumSize = new Vector2(PreviewSide, PreviewSide), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        };
        box.AddChild(preview);
        Load();
        return box;
    }

    void Load()
    {
        image = null;
        if (file.Length > 0)
        {
            try { image = GeneratorImages.Load(file); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message));
            }
        }
        ClearPreview();
        Refresh();
    }

    int WaterLevel => Context.Map.WaterLevel;

    void Refresh()
    {
        bar?.QueueRedraw();
        if (low is not null) low.Text = black.ToString("N0", CultureInfo.CurrentCulture);
        if (high is not null) high.Text = white.ToString("N0", CultureInfo.CurrentCulture);
        if (water is not null) water.Text = string.Format(Locale.Fetch("!core.mapeditor.generate.heightmap.water"), WaterLevel.ToString("N0", CultureInfo.CurrentCulture));
        if (info is not null)
        {
            int vw = Context.Map.VertexWidth, vh = Context.Map.VertexHeight;
            info.Text = image is null
                ? string.Format(Locale.Fetch("!core.mapeditor.generate.heightmap.size"), vw, vh)
                : string.Format(Locale.Fetch(image.Width == vw && image.Height == vh ? "!core.mapeditor.generate.heightmap.exact"
                    : "!core.mapeditor.generate.heightmap.resampled"), image.Width, image.Height, image.BitDepth, vw, vh);
        }
        DrawPreview();
    }

    void DrawBar()
    {
        if (bar is null) return;
        var size = bar.Size;
        int steps = Math.Max(1, (int)size.X);
        for (int i = 0; i < steps; i++)
        {
            float g = i / (float)Math.Max(1, steps - 1);
            bar.DrawRect(new Rect2(i, 0, 1, size.Y), new Color(g, g, g));
        }
        // the water level where it lies between black and white
        if (white != black)
        {
            float at = (WaterLevel - black) / (float)(white - black);
            if (at >= 0f && at <= 1f) bar.DrawRect(new Rect2(at * (size.X - 2), 0, 2, size.Y), new Color(0.2f, 0.45f, 1f));
        }
    }

    // the result from above: the map's vertex grid sampled at the preview's size, water blue, land gray by height
    void DrawPreview()
    {
        if (preview is null) return;
        if (image is null)
        {
            preview.Texture = null;
            return;
        }
        int vw = Context.Map.VertexWidth, vh = Context.Map.VertexHeight;
        float scale = Math.Min(1f, PreviewSide / (float)Math.Max(vw, vh));
        int pw = Math.Max(1, (int)(vw * scale)), ph = Math.Max(1, (int)(vh * scale));
        var rgba = new byte[pw * ph * 4];
        int level = WaterLevel, top = Math.Max(white, black), bottom = Math.Min(white, black);
        for (int y = 0; y < ph; y++)
            for (int x = 0; x < pw; x++)
            {
                int vx = pw > 1 ? x * (vw - 1) / (pw - 1) : 0, vy = ph > 1 ? y * (vh - 1) / (ph - 1) : 0;
                int h = Heightmap.HeightAt(image, vx, vy, vw, vh, black, white);
                float t = top > bottom ? (h - bottom) / (float)(top - bottom) : 0.5f;
                var c = h < level ? new Color(0.1f, 0.25f + 0.4f * t, 0.6f + 0.3f * t) : new Color(0.25f + 0.7f * t, 0.3f + 0.6f * t, 0.2f + 0.7f * t);
                int i = (y * pw + x) * 4;
                rgba[i] = (byte)(c.R * 255);
                rgba[i + 1] = (byte)(c.G * 255);
                rgba[i + 2] = (byte)(c.B * 255);
                rgba[i + 3] = 255;
            }
        preview.Texture = ImageTexture.CreateFromImage(Image.CreateFromData(pw, ph, false, Image.Format.Rgba8, rgba));
    }

    protected override EditPreview? Collect(EditScope where)
    {
        if (image is null) throw new InvalidOperationException(Locale.Fetch("!core.mapeditor.generate.heightmap.nopicture"));
        var p = new EditPreview();
        var up = new Color(1f, 0.55f, 0.1f, 0.5f);
        var down = new Color(0.2f, 0.45f, 1f, 0.5f);
        foreach (var (v, rises) in Heightmap.Changes(Context.Map, where, image, black, white)) p.Add(v, rises ? up : down);
        return p;
    }

    protected override string? Apply(EditScope where)
    {
        if (image is null) throw new InvalidOperationException(Locale.Fetch("!core.mapeditor.generate.heightmap.nopicture"));
        Heightmap.Apply(Context.Edit, where, image, black, white);
        return null;
    }

    protected override XElement? SavePreset() =>
        new("Heightmap", new XAttribute("black", black), new XAttribute("white", white));

    protected override void LoadPreset(XElement body)
    {
        var e = body.Element("Heightmap") ?? body;
        Heights = ((int?)e.Attribute("black") ?? black, (int?)e.Attribute("white") ?? white);
    }
}
