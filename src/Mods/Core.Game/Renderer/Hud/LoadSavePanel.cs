using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The load panel (<c>nMenu::LoadSavePanel</c> in mode 0, <c>menuLoadSave.xml</c>; save-format.md §3.7, ingame-ui.md §3.8.8),
/// opened and closed by <c>cbMenu</c>'s <c>!Load</c> offline (<c>Game::OnMenuComboSelected</c> S 005eb310: the save panel and the
/// options closed first; the panel made once, <c>LoadSavePanel::ctor</c> S 0060ce40, faded in over 0.2 s, then faded out or in
/// on each toggle). The layout: the frame 366 × 442 centred (<c>ui_menus 342 488 366 442</c>), <c>headline</c> (the root's
/// <c>textLoad</c>, Head_Garamond), <c>closeButton</c> (Esc), <c>btLoad</c> (Enter), <c>btDelete</c> (<c>d</c>), the list
/// <c>listbox</c> (<c>listbox2</c>, 281 × 234 at 38, 80; <see cref="UiList"/>) and the edit line <c>edit</c> (200 × 18 at 30, 330).
/// <list type="bullet">
/// <item>The list (S 0060da50): every file <c>*.aav</c> of the save folder by its name without the extension, in the order the
/// folder gives them (the original's <c>FindFirstFileA</c> scan, name order on NTFS: ordinal name order here [inferred]).</item>
/// <item>A click on a row marks it and copies its name into the edit line.</item>
/// <item>Load (<c>btLoad</c>, Enter, a double click): the marked file; the panel fades out and the menu system starts the save
/// (<c>StartPendingMap</c>, save-format.md §3.8): the match mode again with <c>load=</c>.</item>
/// </list>
/// Not built: the save mode (the save goes through F5 and <c>cbMenu</c>'s <c>!Save</c> at once, under the default name),
/// <c>btDelete</c> with its message box (<c>!Remove this file?</c>; the reusable message box is not on this branch), the
/// hotkeys 0..9 of the first ten rows.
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

    readonly UiList? list;
    readonly LineEdit? edit;
    readonly List<string> files = new();
    readonly Func<string> folder = null!;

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
        ui.Shape(frame, root.Child("shape"), root);
        ui.Kinds.TryAdd("listbox2", () => new UiList());
        foreach (var child in root.Created())
        {
            if (child.ControlType == "editex") continue;
            ui.Build(child, frame, rect.Size);
        }
        if (frame.FindChild("headline", false, false) is UiNode { Label: { } headline }) headline.Text = root.Attr("textLoad") ?? "";
        if (frame.FindChild("closeButton", false, false) is BaseButton close) close.Pressed += Close;
        if (frame.FindChild("btLoad", false, false) is BaseButton load) load.Pressed += Load;
        // [TODO] S 0060e0e0: btDelete (the message box "!Remove this file?", DeleteFileA, the list rebuilt) is not built
        if (frame.FindChild("btDelete", false, false) is UiButton delete)
        {
            delete.Disabled = true;
            delete.Modulate = new Color(0.6f, 0.6f, 0.6f);
        }
        list = frame.FindChild("listbox", false, false) as UiList;
        if (list is not null)
        {
            list.RowSelected += i =>
            {
                if (edit is not null && i >= 0 && i < files.Count) edit.Text = files[i];
            };
            list.RowActivated += _ => Load();
        }
        // the edit line (editex): a plain line in Body_Arial at its place [the remake's own look: the original's EditEx was not read]
        var editElement = root.Child("edit");
        if (editElement.Exists)
        {
            var er = editElement.Rect(rect.Size, ui.Screen);
            edit = new LineEdit { Name = "edit", Position = er.Position, Size = er.Size, Flat = true, Editable = false };
            frame.AddChild(edit);
        }
    }

    /// <summary>
    /// The names listed.
    /// </summary>
    public IReadOnlyList<string> Files => files;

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
        CreateTween().TweenProperty(this, "modulate:a", 1f, FadeSeconds);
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
        if (edit is not null) edit.Text = "";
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
    /// The panel faded out (<c>closeButton</c>, Esc).
    /// </summary>
    public void Close()
    {
        if (!Visible) return;
        var tween = CreateTween();
        tween.TweenProperty(this, "modulate:a", 0f, FadeSeconds);
        tween.TweenCallback(Callable.From(() => Visible = false));
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible) return;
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
