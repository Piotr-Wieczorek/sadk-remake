using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The load panel (<c>nMenu::LoadSavePanel</c> in mode 0, <c>menuLoadSave.xml</c>; save-format.md §3.7, ingame-ui.md §3.8.8),
/// opened and closed by <c>cbMenu</c>'s <c>!Load</c> offline (<c>Game::OnMenuComboSelected</c> S 005eb310: the panel made once,
/// <c>LoadSavePanel::ctor</c> S 0060ce40, faded in over 0.2 s and brought to the front, then faded out or in on each toggle).
/// <list type="bullet">
/// <item>The layout (<c>LoadFromXml</c> S 0060e0e0): the frame 366 × 442 centred (<c>ui_menus 342 488 366 442</c>),
/// <c>headline</c> (Head_Garamond) and <c>btLoad</c>'s caption both the root's <c>textLoad</c>, <c>closeButton</c> (Esc),
/// <c>btLoad</c> (Enter), <c>btDelete</c> (<c>d</c>), the list <c>listbox</c> (<c>listbox2</c>, 281 × 234 at 38, 80;
/// <see cref="UiList"/>); the edit line <c>edit</c> is hidden in the load mode; the panel's own message box (<c>messagebox</c>,
/// template <c>messagebox</c>, <see cref="UiMessageBox"/>).</item>
/// <item>The list (<c>RefreshFileList</c> S 0060da50): every file <c>*.aav</c> of the save folder by its name without the
/// extension, in the order the folder gives them (the original's <c>FindFirstFileA</c> scan, name order on NTFS: ordinal name
/// order here [inferred]).</item>
/// <item>Load (<c>btLoad</c>, Enter, a double click; <c>Confirm</c> S 0060d000): the first marked row's name; the panel fades
/// out and the menu system starts the save (<c>StartPendingMap</c>, save-format.md §3.8): the match mode again with
/// <c>load=</c>. Nothing without a marked row.</item>
/// <item>Delete (<c>btDelete</c>; <c>OnButtonClick</c> S 0060d4a0): the message box shown with the text <c>!Remove this
/// file?</c> and the title <c>!Delete file</c>; its first button (<c>OnMessageBoxResult</c> S 0060d5b0, result 0) deletes the
/// marked row's file <c>&lt;save folder&gt;&lt;name&gt;.aav</c> and the list is rebuilt (the list-dirty flag +0x2e8).</item>
/// </list>
/// </summary>
public sealed partial class LoadSavePanel : Control
{
    /// <summary>
    /// The layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menuLoadSave.xml";

    /// <summary>
    /// The fade in and out (S 005eb310, S 0060ce40: 0.2 s).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    // the message box's action (MessageBox2 +0x28): 0 overwrite (the save mode), 1 delete
    const int DeleteAction = 1;

    readonly UiList? list;
    readonly UiMessageBox? box;
    readonly List<string> files = new();
    readonly Func<string> folder = null!;
    int boxAction = -1;
    Tween? fade;

    public LoadSavePanel() { }

    /// <param name="ui">builds the layout's widgets (the kind <c>listbox2</c> is added to it)</param>
    /// <param name="layout">the layout (<see cref="LayoutFile"/>)</param>
    /// <param name="folder">the save folder</param>
    public LoadSavePanel(UiBuilder ui, XDocument? layout, Func<string> folder)
    {
        this.folder = folder;
        Name = "LoadSavePanel";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        if (layout?.Root is not { } rootXml)
        {
            GD.PrintErr($"core.game: {LayoutFile} missing; no load panel");
            return;
        }
        var root = ui.Templates.Element(rootXml);
        var rect = root.Rect(ui.Screen, ui.Screen);
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -rect.Size.X / 2;
        OffsetRight = rect.Size.X / 2;
        OffsetTop = -rect.Size.Y / 2;
        OffsetBottom = rect.Size.Y / 2;
        var frame = new UiNode { Name = "frame", Size = rect.Size, MouseFilter = MouseFilterEnum.Stop };
        AddChild(frame);
        // Dialog::OnMouseButton1Down S 0060e440: a right click on the dialog closes it unless a fade runs
        // [TODO] S 0060e440: the leftover debug dump of the widget tree to C:\test.txt is not reproduced
        frame.GuiInput += ev =>
        {
            if (ev is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } || fade is { } f && f.IsValid() && f.IsRunning()) return;
            frame.AcceptEvent();
            Close();
        };
        ui.Shape(frame, root.Child("shape"), root);
        ui.Kinds.TryAdd("listbox2", () => new UiList());
        foreach (var child in root.Created())
        {
            // the edit line is hidden in the load mode (S 0060e0e0: editBox vtbl+0x28)
            if (child.ControlType == "editex") continue;
            ui.Build(child, frame, rect.Size);
        }
        string caption = root.Attr("textLoad") ?? "";
        if (frame.FindChild("headline", false, false) is UiNode { Label: { } headline }) headline.Text = caption;
        if (frame.FindChild("btLoad", false, false) is UiButton load)
        {
            if (load.Label is { } l) l.Text = caption;
            load.Pressed += Load;
        }
        if (frame.FindChild("closeButton", false, false) is BaseButton close) close.Pressed += Close;
        if (frame.FindChild("btDelete", false, false) is BaseButton delete) delete.Pressed += AskDelete;
        list = frame.FindChild("listbox", false, false) as UiList;
        if (list is not null) list.RowActivated += _ => Load();
        // the panel's own message box over the frame (S 0060ce40 makes it, S 0060e0e0 loads it from the child messagebox)
        var boxElement = root.Child("messagebox");
        if (boxElement.Exists)
        {
            box = new UiMessageBox(ui, boxElement);
            frame.AddChild(box);
            box.Answered += Answered;
        }
    }

    /// <summary>
    /// The names listed.
    /// </summary>
    public IReadOnlyList<string> Files => files;

    /// <summary>
    /// The panel's message box.
    /// </summary>
    public UiMessageBox? MessageBox => box;

    /// <summary>
    /// The player chose a save to load: its path.
    /// </summary>
    public event Action<string>? LoadRequested;

    /// <summary>
    /// The save names of a folder as the panel lists them: the files <c>*.aav</c> without their extension, by name.
    /// </summary>
    public static IReadOnlyList<string> List(string folder) => Directory.Exists(folder)
        ? Directory.GetFiles(folder, "*" + SaveGame.FileExtension).Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .OrderBy(n => n, StringComparer.Ordinal).ToList()
        : Array.Empty<string>();

    /// <summary>
    /// <c>cbMenu</c>'s <c>!Load</c>: shown with a fresh list, or faded out when shown.
    /// </summary>
    public void Toggle()
    {
        if (Visible) { Close(); return; }
        Refill();
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        fade?.Kill();
        fade = CreateTween();
        fade.TweenProperty(this, "modulate:a", 1f, FadeSeconds);
        GetParent()?.MoveChild(this, -1);
    }

    void Refill()
    {
        files.Clear();
        files.AddRange(List(folder()));
        if (list is null) return;
        list.Clear();
        // [TODO] S 0060da50: the hotkeys 0..9 of the first ten rows are not set
        foreach (var name in files) list.Add(name, Colors.White);
    }

    /// <summary>
    /// Marks a row (as its click does).
    /// </summary>
    public void Select(int row) => list?.Select(row);

    /// <summary>
    /// <c>btLoad</c> (Enter): the marked save loaded.
    /// </summary>
    public void Load()
    {
        if (!Visible || list is null || list.Selected < 0 || list.Selected >= files.Count) return;
        var path = Path.Combine(folder(), files[list.Selected] + SaveGame.FileExtension);
        Close();
        LoadRequested?.Invoke(path);
    }

    /// <summary>
    /// <c>btDelete</c>: the message box asks (with or without a marked row, as the original's does).
    /// </summary>
    public void AskDelete()
    {
        // [TODO] S 0049ffc0: btDelete's character hotkey d is not bound (D moves the engine's camera)
        if (!Visible || box is null) return;
        boxAction = DeleteAction;
        box.Text = "!Remove this file?";
        box.Title = "!Delete file";
        box.Open();
    }

    // OnMessageBoxResult S 0060d5b0: only the first button (result 0, yes/ok) acts
    void Answered(UiMessageBoxResult result)
    {
        if (result != UiMessageBoxResult.YesOrOk || boxAction != DeleteAction || list is null) return;
        if (list.Selected < 0 || list.Selected >= files.Count) return;
        var path = Path.Combine(folder(), files[list.Selected] + SaveGame.FileExtension);
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PrintErr($"core.game: {path}: {e.Message}"); }
        Refill();
    }

    /// <summary>
    /// The panel faded out (<c>closeButton</c>, Esc).
    /// </summary>
    public void Close()
    {
        if (!Visible) return;
        box?.Close();
        fade?.Kill();
        fade = CreateTween();
        fade.TweenProperty(this, "modulate:a", 0f, FadeSeconds);
        fade.TweenCallback(Callable.From(() => Visible = false));
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        // the message box answers its own keys while it is shown
        if (!Visible || box is { Visible: true }) return;
        if (e.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();
            Close();
        }
        else if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter })
        {
            GetViewport().SetInputAsHandled();
            Load();
        }
    }
}
