using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;
using Sadk.Presentation.Audio;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The briefing book (<c>nMenu::Book</c>, game screen 2; frontend-screens.md §2.9) that a map script opens with
/// <c>menu.openBookDialog(key)</c> S 005dd5e0, fills with <c>menu.addPage(key)</c> S 005dd830 and illustrates with
/// <c>menu.addPicture(name)</c> S 005dd8e0. The original builds it in code, without a layout:
/// <list type="bullet">
/// <item><description>the frame: <c>uiBriefing</c> (0, 0, 728, 568), centred (<c>CenterDialog</c> S 0062e640), faded in over 0.2 s
/// with the sound <c>uiDialog0</c> (<c>Overlapped::OnShow</c> S 0062e750);</description></item>
/// <item><description>the title: the map's name (<c>MapInfo +0x24</c>, <c>SetTitle</c>), <c>Body_Arial</c> in (0.996, 0.937, 0.486),
/// centred on (364 − 100, 14 + 60) (<c>Book::OnShow</c> S 005fc310 moves it by (−100, 60));</description></item>
/// <item><description>the picture: the named texture's (0, 0, 512, 512) at (201, 30), 512 × 512 (<c>SetPicture</c>
/// S 005fc740);</description></item>
/// <item><description>the pages: up to 20 text keys (<c>AddPage</c> S 005fcd50; the remake drops a 21st with a warning, the
/// original overwrites its counters), the first shown; every page change plays the page's voice-over
/// (<c>RefreshPageCounter</c> S 005fc9f0 → <c>Menu_PlayVoiceOver</c> S 005db000);</description></item>
/// <item><description>closing: Escape (<c>Overlapped::IsCloseRequested</c> S 0062e1e0, the cancel action) or a new
/// <c>menu.openBookDialog</c>; closed, the music stops (<c>Book::OnHide</c> S 005fc160 → <c>System::StopMusic</c>
/// S 005d9850).</description></item>
/// </list>
/// The original's ctor S 005fc400 declares the page's text block, the previous and next icons, the page counter
/// <c>&lt;page&gt;/&lt;count&gt;</c>, a close button and the story / quest toggle, but never creates them, so its book shows no
/// text (a free game's <c>menu.openBookDialog</c> faults in <c>TextBlock::SyncLayoutRect</c> S 004b7c50 [known], and the shipped
/// campaign never opens the book: its only caller, the maps' <c>openBriefing</c>, is never called). The remake fixes that
/// outright (a UI bug that harms the player): the text, the two page buttons (the tutorial panel's arrows of
/// <c>ui_ingame</c>) and the counter stand in the scroll's left column, places of the remake's own (<see cref="TextRect"/>,
/// <see cref="ButtonY"/>). A right click on the book closes it as well (the remake's own, as the game's dialogs close). Not
/// built: [TODO] S 005fc900 the story / quest toggle and its quest list (<c>createQuestUi</c>, the <c>ui.*</c> widgets), which the
/// original never shows.
/// </summary>
[ModApi]
public sealed partial class BookDialog : Control
{
    /// <summary>
    /// The frame's size (<c>uiBriefing</c> 728 × 568).
    /// </summary>
    public static readonly Vector2 FrameSize = new(728, 568);

    /// <summary>
    /// The page text's rectangle in the frame: the scroll's left column between its rolled edge and the picture (the remake's
    /// own).
    /// </summary>
    public static readonly Rect2 TextRect = new(88, 110, 108, 370);

    /// <summary>
    /// The page buttons' and the counter's line in the frame (the remake's own).
    /// </summary>
    public const float ButtonY = 500f;

    /// <summary>
    /// The pages a book holds (the original's 20 strings at +0x2844).
    /// </summary>
    public const int MaxPages = 20;

    readonly UiBuilder ui = null!;
    readonly Func<string> mapName = null!;
    readonly Label title = null!, text = null!, counter = null!;
    readonly TextureRect picture = null!;
    readonly TextureButton previous = null!, next = null!;
    readonly List<string> pages = new();
    int current;

    public BookDialog() { }

    /// <param name="ui">builds the pictures</param>
    /// <param name="mapName">the map's name key (the title)</param>
    public BookDialog(UiBuilder ui, Func<string> mapName)
    {
        this.ui = ui;
        this.mapName = mapName;
        Name = "Book";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.Center);
        (OffsetLeft, OffsetRight, OffsetTop, OffsetBottom) = (-FrameSize.X / 2, FrameSize.X / 2, -FrameSize.Y / 2, FrameSize.Y / 2);
        AddChild(new TextureRect
        {
            Name = "frame", Texture = ui.Picture("uiBriefing", "0 0 728 568"), Size = FrameSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        });
        picture = new TextureRect
        {
            Name = "picture", Position = new Vector2(201, 30), Size = new Vector2(512, 512),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(picture);
        title = UiFonts.StyleLayout(new Label { Name = "title", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore }, "Body_Arial");
        title.SelfModulate = new Color(0.996f, 0.937f, 0.486f);
        title.Position = new Vector2(364 - 100 - 200, 14 + 60);
        title.Size = new Vector2(400, 20);
        AddChild(title);
        text = UiFonts.StyleLayout(new Label
        {
            Name = "text", Position = TextRect.Position, Size = TextRect.Size, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ClipText = true, MouseFilter = MouseFilterEnum.Ignore,
        }, "Body_Arial");
        text.SelfModulate = new Color(0.2f, 0.12f, 0.05f);
        AddChild(text);
        previous = Arrow("previous", "34 90 17 18", "82 90 17 18", new Vector2(TextRect.Position.X, ButtonY));
        next = Arrow("next", "60 90 17 18", "108 90 17 18", new Vector2(TextRect.End.X - 17, ButtonY));
        previous.Pressed += () => Turn(-1);
        next.Pressed += () => Turn(1);
        counter = UiFonts.StyleLayout(new Label
        {
            Name = "counter", HorizontalAlignment = HorizontalAlignment.Center, Position = new Vector2(TextRect.Position.X + 17, ButtonY),
            Size = new Vector2(TextRect.Size.X - 34, 18), MouseFilter = MouseFilterEnum.Ignore,
        }, "Body_Arial");
        counter.SelfModulate = text.SelfModulate;
        AddChild(counter);
        GuiInput += e =>
        {
            if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) return;
            AcceptEvent();
            Close();
        };
    }

    TextureButton Arrow(string name, string mapping, string hover, Vector2 at)
    {
        var b = new TextureButton
        {
            Name = name, TextureNormal = ui.Picture("ui_ingame", mapping), TextureHover = ui.Picture("ui_ingame", hover),
            Position = at, Size = new Vector2(17, 18), IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.Scale,
        };
        AddChild(b);
        return b;
    }

    /// <summary>
    /// The pages' text keys.
    /// </summary>
    public IReadOnlyList<string> Pages => pages;

    /// <summary>
    /// The page shown.
    /// </summary>
    public int Current => current;

    /// <summary>
    /// The book is open.
    /// </summary>
    public bool Open => Visible;

    /// <summary>
    /// <c>menu.openBookDialog(key)</c> S 005dd5e0: a book open is closed, the book opens (<c>OnShow</c> S 005fc310: no pages, the
    /// map's name as its title) with the page.
    /// </summary>
    public void Show(string firstPage)
    {
        if (Visible) Close();
        pages.Clear();
        current = 0;
        picture.Texture = null;
        title.Text = Locale.FetchMap(mapName());
        Visible = true;
        UiSounds.Play(UiSounds.Dialog);
        UiFader.Of(this).In(0.2f, from: 0f);
        AddPage(firstPage);
    }

    /// <summary>
    /// <c>AddPage</c> S 005fcd50: the page kept; the first shown; the page buttons and the counter refreshed.
    /// </summary>
    public void AddPage(string key)
    {
        if (!Visible) return;
        if (pages.Count >= MaxPages)
        {
            GD.PrintErr($"core.game: the book holds {MaxPages} pages; page {key} dropped");
            return;
        }
        pages.Add(key);
        current = 0;
        Refresh();
    }

    /// <summary>
    /// <c>SetPicture</c> S 005fc740: the named texture's 512 × 512 at (201, 30).
    /// </summary>
    public void SetPicture(string name)
    {
        if (!Visible) return;
        picture.Texture = ui.Picture(name, "0 0 512 512");
    }

    // HandlePageButtons S 005fcae0
    void Turn(int by)
    {
        int to = Math.Clamp(current + by, 0, Math.Max(0, pages.Count - 1));
        if (to == current) return;
        current = to;
        Refresh();
    }

    // the text, the buttons at the ends, RefreshPageCounter S 005fc9f0 with the page's voice-over
    void Refresh()
    {
        if (pages.Count == 0) return;
        // the page's speaker tags ([Name:N], as the cinematic's) are not shown
        var page = Locale.FetchMap(pages[current]);
        while (page.StartsWith('[') && Rendering.Cinematics.Cinematic.ParseSpeakerTag(ref page).Name.Length > 0) { }
        text.Text = page;
        previous.Disabled = current == 0;
        next.Disabled = current >= pages.Count - 1;
        previous.Modulate = previous.Disabled ? new Color(1, 1, 1, 0.4f) : Colors.White;
        next.Modulate = next.Disabled ? new Color(1, 1, 1, 0.4f) : Colors.White;
        counter.Text = $"{current + 1}/{pages.Count}";
        AudioService.Current?.System.Voice.Play(Locale.LanguageFile($"voices/{pages[current]}.ogg"));
    }

    /// <summary>
    /// The book closes (<c>System::CloseDialog</c> S 005d9690 → <c>OnHide</c> S 005fc160: the music stopped; the voice-over plays
    /// on).
    /// </summary>
    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        AudioService.Current?.MenuMusic.Stop();
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        Close();
        GetViewport().SetInputAsHandled();
    }
}
