using Godot;
using Sadk.Convert;
using Sadk.Formats.Install;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// The look of the start's own screens, the first thing a player sees (choosing the original game's folder, where the
/// conversion goes, the conversion, the differences with the original, the start's messages): the remake's title over a
/// card that holds the screen, on a background. Nothing of it depends on converted data. Its styles are the engine theme's
/// variations <c>Start*</c> (<see cref="ThemeVariations.StartBackdrop"/> …, the engine's <c>ui/theme.tres</c>): Godot's own
/// means (a gradient, flat boxes) and the fonts the repository holds under a free licence (Instrument Serif, Liberation
/// Sans; the vector fonts the game's interface uses by default). Once the installation's folder is known, the original's
/// loading picture is read from it at run time (<see cref="Picture"/>) and lies dimmed over the background; without it the
/// gradient stands alone.
/// </summary>
public partial class StartPage : Control
{
    /// <summary>
    /// How much the installation's picture is darkened under the card (the remake's own choice: the card's text stays
    /// readable over the lightest parts of the picture).
    /// </summary>
    public const float PictureShade = 0.55f;

    /// <summary>
    /// The card's least width in pixels.
    /// </summary>
    public const float CardWidth = 760f;

    /// <summary>
    /// The card's column: a screen adds its rows here.
    /// </summary>
    protected VBoxContainer Body { get; } = new() { ThemeTypeVariation = ThemeVariations.ScreenColumn };

    public StartPage() : this(null) { }

    /// <param name="install">the installation once its folder is known: its loading picture lies under the card</param>
    public StartPage(Installation? install)
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        var back = new Panel { ThemeTypeVariation = ThemeVariations.StartBackdrop, MouseFilter = MouseFilterEnum.Ignore };
        back.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(back);
        if (install is not null && Picture(install) is { } picture)
        {
            var shown = new TextureRect
            {
                Texture = picture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore,
            };
            shown.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(shown);
            var shade = new ColorRect { Color = new Color(0, 0, 0, PictureShade), MouseFilter = MouseFilterEnum.Ignore };
            shade.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(shade);
        }
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var column = new VBoxContainer { ThemeTypeVariation = ThemeVariations.ScreenColumn, MouseFilter = MouseFilterEnum.Ignore };
        center.AddChild(column);
        column.AddChild(new Label { Text = "!engine.start.title", ThemeTypeVariation = ThemeVariations.StartTitle, HorizontalAlignment = HorizontalAlignment.Center });
        column.AddChild(new Label { Text = "!engine.start.subtitle", ThemeTypeVariation = ThemeVariations.StartSubtitle, HorizontalAlignment = HorizontalAlignment.Center });
        column.AddChild(new Control { CustomMinimumSize = new Vector2(0, 12), MouseFilter = MouseFilterEnum.Ignore });
        var card = new PanelContainer { ThemeTypeVariation = ThemeVariations.StartCard, CustomMinimumSize = new Vector2(CardWidth, 0) };
        column.AddChild(card);
        card.AddChild(Body);
    }

    /// <summary>
    /// A line of the screen's text, wrapped to the card.
    /// </summary>
    protected Label Text(string text, string variation = ThemeVariations.StartText, bool centred = true)
    {
        var label = new Label
        {
            Text = text, ThemeTypeVariation = variation, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = centred ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            CustomMinimumSize = new Vector2(CardWidth - 80, 0),
        };
        Body.AddChild(label);
        return label;
    }

    /// <summary>
    /// A button in the start's look.
    /// </summary>
    protected static Button Button(string text) => new() { Text = text, ThemeTypeVariation = ThemeVariations.StartButton };

    /// <summary>
    /// A row of buttons, centred.
    /// </summary>
    protected HBoxContainer Buttons(params Button[] buttons)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, ThemeTypeVariation = ThemeVariations.ButtonRow };
        foreach (var b in buttons) row.AddChild(b);
        Body.AddChild(row);
        return row;
    }

    static readonly Dictionary<string, Texture2D?> pictures = new(StringComparer.Ordinal);

    // the picture file types the original's loading picture comes in, in the order tried
    static readonly string[] PictureExtensions = [".dds", ".tga"];

    /// <summary>
    /// The original's loading picture, read from the installation at run time (decrypted as the conversion reads it): the
    /// picture <c>menuLoading.xml</c> names first (<c>loadingScreen0</c>, else its shape's texture), found by the original's
    /// bare-name rule (<see cref="BareNameIndex"/>) as a <c>.dds</c> or <c>.tga</c>; null (the gradient stands alone) when a
    /// file is missing or does not read. Read once per installation.
    /// </summary>
    public static Texture2D? Picture(Installation install)
    {
        if (pictures.TryGetValue(install.Root, out var known)) return known;
        Texture2D? texture = null;
        try
        {
            var names = new BareNameIndex(install.Files.Select(f => f.Path));
            if (names.Resolve(LoadingPanel.LayoutFile) is { } layoutPath)
            {
                var root = System.Xml.Linq.XDocument.Load(new MemoryStream(install.Read(layoutPath))).Root;
                var name = (string?)root?.Attribute("loadingScreen0") ?? (string?)root?.Element("shape")?.Attribute("texture");
                var file = name is null ? null : PictureExtensions.Select(ext => names.Resolve(name + ext)).FirstOrDefault(f => f is not null);
                if (file is not null)
                {
                    var bytes = install.Read(file);
                    var image = new Image();
                    var error = file.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? image.LoadDdsFromBuffer(bytes) : image.LoadTgaFromBuffer(bytes);
                    if (error == Error.Ok)
                    {
                        if (image.IsCompressed()) image.Decompress();
                        texture = ImageTexture.CreateFromImage(image);
                    }
                    else GD.PrintErr($"start: the installation's {file} does not read ({error}); the plain background stands");
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            GD.PrintErr($"start: the installation's loading picture does not read ({e.Message}); the plain background stands");
        }
        pictures[install.Root] = texture;
        return texture;
    }
}

/// <summary>
/// A message of the start in its look (<see cref="StartPage"/>): the check before the first conversion, a mod set that does
/// not load, a start that failed, a game folder without its own files.
/// </summary>
public partial class StartMessage : StartPage
{
    public StartMessage() { }

    /// <param name="text">the message: a text key or plain text</param>
    /// <param name="install">the installation, when its folder is known</param>
    public StartMessage(string text, Installation? install = null) : base(install) => Text(text);
}
