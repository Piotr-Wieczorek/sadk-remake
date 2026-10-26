using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The load and the save panel (<c>nMenu::LoadSavePanel</c>, <c>menuLoadSave.xml</c>; save-format.md §3.7, ingame-ui.md
/// §3.8.8): two panels of the same layout, mode 0 (load) and mode 1 (save), opened and closed by <c>cbMenu</c>'s <c>!Load</c>
/// and <c>!Save</c> offline (<c>Game::OnMenuComboSelected</c> S 005eb310: each panel made at its first opening,
/// <c>LoadSavePanel::ctor</c> S 0060ce40, faded in over 0.2 s and brought to the front; then faded out or in on each
/// toggle).
/// <list type="bullet">
/// <item>The layout (<c>LoadFromXml</c> S 0060e0e0): the frame 366 × 442 centred (<c>ui_menus 342 488 366 442</c>),
/// <c>headline</c> (Head_Garamond) and <c>btLoad</c>'s caption both the root's <c>textLoad</c> (load) or <c>textSave</c>
/// (save), <c>closeButton</c> (Esc), <c>btLoad</c> (Enter), <c>btDelete</c> (<c>d</c>), the list <c>listbox</c>
/// (<c>listbox2</c>, 281 × 234 at 38, 80; <see cref="UiList"/>); the edit line <c>edit</c> (<see cref="UiEdit"/>) hidden in the
/// load mode and in the save mode shown with the default name (<see cref="CurrentMatch.DefaultSaveText"/>,
/// <c>SaveGame_BuildDefaultSaveName</c> S 0060dd90, the time of the panel's making); the panel's own message box
/// (<c>messagebox</c>, template <c>messagebox</c>, <see cref="UiMessageBox"/>).</item>
/// <item>The list (<c>RefreshFileList</c> S 0060da50): every file <c>*.aav</c> of the save folder by its name without the
/// extension, in the order the folder gives them ([known] S 0060da50 / <c>FindFilesInDirectory</c> S 006e4310: no sort, the
/// <c>FindFirstFileA</c> / <c>FindNextFileA</c> order. That order exists only at run time, on the user's volume; NTFS gives
/// its names in the case-insensitive order of its upcase table, which the remake's <c>OrdinalIgnoreCase</c> approximates).
/// It is read at every opening of the panel and after a delete. A deviation: [known] the original reads it only when the
/// panel is made from its XML (<c>LoadSavePanel::LoadFromXml</c> S 0060e0e0, call at 0060e2ff, reached only through vtable
/// 007f0f7c) and after a delete (<c>Update</c> S 0060dd30, call at 0060dd7d, only while the list-dirty flag +0x2e8 that
/// <c>OnMessageBoxResult</c> S 0060d5b0 sets after <c>DeleteFileA</c> is set); nothing on show refreshes it, so a save
/// made later is missing from a load panel made earlier; the remake fixes that slip outright (the maintainer, 2026-10-18).
/// </item>
/// <item>A click on a row (<c>OnButtonClick</c> S 0060d4a0, any button but <c>btLoad</c> and <c>btDelete</c>) marks it and
/// writes the marked row's name into the edit line.</item>
/// <item><c>btLoad</c>, Enter, a double click (<c>Confirm</c> S 0060d000): in the load mode the first marked row's name;
/// the panel fades out and the menu system starts the save (<c>StartPendingMap</c>, save-format.md §3.8): the match mode
/// again with <c>load=</c>; nothing without a marked row. In the save mode the edit line's text: when a row has that name
/// (without regard to case) the message box asks <c>!Overwrite file?</c> under <c>!Save</c>, else the panel fades out
/// over 0.2 s and the match is saved under the name (<c>GameFile_Save(0x6e, name)</c> S 005aa260).</item>
/// <item>Delete (<c>btDelete</c>; S 0060d4a0): the message box's action set to 1 and the box shown with <c>!Remove this
/// file?</c> under <c>!Delete file</c>.</item>
/// <item>The box's answer (<c>OnMessageBoxResult</c> S 0060d5b0): only its first button acts, by the box's action
/// (<c>MessageBox2</c> +0x28, 0 when made, <c>Object::ctor</c> S 004a3cc0; <see cref="LoadSaveQuestions"/>): 0 fades the
/// panel out and saves under the edit line's text, 1 deletes the marked row's file <c>&lt;save folder&gt;&lt;name&gt;.aav</c>
/// (nothing without one) and the list is read again. A deviation: the overwrite question sets the action to 0. [known] The
/// original's <c>Confirm</c> S 0060d000 shows the box (<c>MessageBox2::Show</c> S 0062c0d0 resets only the result) without
/// writing +0x28, which <c>OnButtonClick</c> S 0060d4a0 set to 1, so after a delete question on the same panel a yes to the
/// overwrite question deletes the marked save and saves nothing; the remake fixes that slip outright (the maintainer,
/// 2026-10-18).</item>
/// </list>
/// </summary>
public sealed partial class LoadSavePanel : Control
{
    /// <summary>
    /// The layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menuLoadSave.xml";

    /// <summary>
    /// The fade in and out (S 005eb310, S 0060ce40, S 0060d000, S 0060d5b0: 0.2 s).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    /// <summary>
    /// The panel's modes (<c>LoadSavePanel</c> +0x2c4).
    /// </summary>
    public const int LoadMode = 0, SaveMode = 1;

    readonly UiList? list;
    readonly UiEdit? edit;
    readonly UiMessageBox? box;
    readonly List<string> files = new();
    readonly Func<string> folder = null!;
    readonly Func<string>? defaultName;
    readonly LoadSaveQuestions questions = new();
    bool made;
    Tween? fade;

    public LoadSavePanel() { }

    /// <param name="ui">builds the layout's widgets (the kinds <c>listbox2</c> and <c>editex</c> are added to it)</param>
    /// <param name="layout">the layout (<see cref="LayoutFile"/>)</param>
    /// <param name="folder">the save folder</param>
    /// <param name="mode"><see cref="LoadMode"/> or <see cref="SaveMode"/></param>
    /// <param name="defaultName">the save mode's default name, asked when the panel is made</param>
    public LoadSavePanel(UiBuilder ui, XDocument? layout, Func<string> folder, int mode = LoadMode, Func<string>? defaultName = null)
    {
        this.folder = folder;
        this.defaultName = defaultName;
        Mode = mode;
        Name = mode == SaveMode ? "SavePanel" : "LoadPanel";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        if (layout?.Root is not { } rootXml)
        {
            GD.PrintErr($"core.game: {LayoutFile} missing; no load or save panel");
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
        ui.Kinds.TryAdd("editex", () => new UiEdit());
        foreach (var child in root.Created()) ui.Build(child, frame, rect.Size);
        string caption = root.Attr(mode == SaveMode ? "textSave" : "textLoad") ?? "";
        if (frame.FindChild("headline", false, false) is UiNode { Label: { } headline }) headline.Text = caption;
        if (frame.FindChild("btLoad", false, false) is UiButton load)
        {
            if (load.Label is { } l) l.Text = caption;
            load.Pressed += Confirm;
        }
        if (frame.FindChild("closeButton", false, false) is BaseButton close) close.Pressed += Close;
        if (frame.FindChild("btDelete", false, false) is BaseButton delete) delete.Pressed += AskDelete;
        list = frame.FindChild("listbox", false, false) as UiList;
        edit = frame.FindChild("edit", false, false) as UiEdit;
        // the edit line: hidden in the load mode (vtbl+0x28), shown in the save mode (vtbl+0x24) (S 0060e0e0)
        if (edit is not null) edit.Visible = mode == SaveMode;
        if (list is not null)
        {
            list.RowActivated += _ => Confirm();
            // OnButtonClick S 0060d4a0: a click on another button (a row) writes the marked row's name into the edit line
            list.RowSelected += row =>
            {
                if (edit is not null && row >= 0 && row < files.Count) edit.Text = files[row];
            };
        }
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
    /// <see cref="LoadMode"/> or <see cref="SaveMode"/>.
    /// </summary>
    public int Mode { get; }

    /// <summary>
    /// The names listed.
    /// </summary>
    public IReadOnlyList<string> Files => files;

    /// <summary>
    /// The edit line (the save mode's name).
    /// </summary>
    public UiEdit? Edit => edit;

    /// <summary>
    /// The panel's message box.
    /// </summary>
    public UiMessageBox? MessageBox => box;

    /// <summary>
    /// The message box's action (<see cref="LoadSaveQuestion.Overwrite"/> 0, <see cref="LoadSaveQuestion.Delete"/> 1).
    /// </summary>
    public int BoxAction => (int)questions.Asked;

    /// <summary>
    /// The player chose a save to load: its path.
    /// </summary>
    public event Action<string>? LoadRequested;

    /// <summary>
    /// The player saves the match: the name (as typed; <c>GameFile_Save</c> makes it safe).
    /// </summary>
    public event Action<string>? SaveRequested;

    /// <summary>
    /// What a chosen save starts, from the match's load panel and from the main menu's (<see cref="LoadGameOverlay"/>): the
    /// menu system starts it (<c>StartPendingMap</c>), the match mode again from the save with the loading panel, and
    /// <paramref name="back"/> as the match's way back (null: the match's default).
    /// </summary>
    public static Intent LoadIntent(string path, string? back)
    {
        var args = new List<(string, object)> { ("load", path), ("loading", true) };
        if (back is not null) args.Add(("back", back));
        return Intent.Of("core.game.match", args.ToArray());
    }

    /// <summary>
    /// The save names of a folder as the panel lists them: the files <c>*.aav</c> without their extension, by name without
    /// regard to case (NTFS's enumeration order, which the original takes unsorted, S 0060da50).
    /// </summary>
    public static IReadOnlyList<string> List(string folder) => Directory.Exists(folder)
        ? Directory.GetFiles(folder, "*" + SaveGame.FileExtension).Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ThenBy(n => n, StringComparer.Ordinal).ToList()
        : Array.Empty<string>();

    /// <summary>
    /// <c>cbMenu</c>'s <c>!Load</c> or <c>!Save</c>: made and faded in at the first opening (the save mode's default name in
    /// the edit line), then faded out when shown, else faded in; every opening reads the list.
    /// </summary>
    public void Toggle()
    {
        if (made && Visible)
        {
            Close();
            return;
        }
        // a deviation ([known] RefreshFileList S 0060da50 runs only from LoadFromXml S 0060e0e0 and, after a delete, from
        // Update S 0060dd30): the list is read at
        // every opening, so the saves made since the panel was made are in it
        Refill();
        if (!made)
        {
            made = true;
            if (Mode == SaveMode && edit is not null && defaultName is not null) edit.Text = defaultName();
            GetParent()?.MoveChild(this, -1);
        }
        FadeTo(1f);
    }

    void FadeTo(float alpha)
    {
        if (alpha > 0f && !Visible)
        {
            Visible = true;
            Modulate = new Color(1, 1, 1, 0);
        }
        fade?.Kill();
        fade = CreateTween();
        fade.TweenProperty(this, "modulate:a", alpha, FadeSeconds);
        if (alpha <= 0f) fade.TweenCallback(Callable.From(() => Visible = false));
    }

    /// <summary>
    /// The panel hidden at once (vtbl+0x28: another <c>cbMenu</c> entry hides it, S 005eb310).
    /// </summary>
    public void HideNow()
    {
        fade?.Kill();
        box?.Close();
        Visible = false;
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
    /// <c>btLoad</c> (Enter): <c>Confirm</c> S 0060d000 of the panel's mode.
    /// </summary>
    public void Confirm()
    {
        if (!Visible) return;
        if (Mode == SaveMode)
        {
            ConfirmSave();
            return;
        }
        if (list is null || list.Selected < 0 || list.Selected >= files.Count) return;
        var path = Path.Combine(folder(), files[list.Selected] + SaveGame.FileExtension);
        Close();
        LoadRequested?.Invoke(path);
    }

    /// <summary>
    /// <c>btLoad</c> (Enter) in the load mode.
    /// </summary>
    public void Load() => Confirm();

    void ConfirmSave()
    {
        var name = edit?.Text ?? "";
        if (files.Any(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)))
        {
            if (box is null) return;
            // a deviation (Confirm S 0060d000 leaves the box's action as the last question set it): the question sets its own
            // action, so a yes after an earlier delete question saves instead of deleting the marked save
            Ask(LoadSaveQuestion.Overwrite);
            return;
        }
        Save(name);
    }

    void Save(string name)
    {
        // GameFile_Save writes the save while the panel fades out (S 0060d000, S 0060d5b0). Complete: Confirm's call of
        // nMenu_GetActiveScreenField_ffe8 S 00780d10 only forms GameFile_Save's unused this (ECX = result + 0x618, overwritten
        // at S 005aa2a0 before it is read)
        Close();
        SaveRequested?.Invoke(name);
    }

    /// <summary>
    /// <c>btDelete</c>: the message box asks (with or without a marked row, as the original's does).
    /// </summary>
    public void AskDelete()
    {
        // [TODO] S 0049ffc0: btDelete's character hotkey d is not bound (D moves the engine's camera)
        if (!Visible || box is null) return;
        Ask(LoadSaveQuestion.Delete);
    }

    void Ask(LoadSaveQuestion question)
    {
        if (box is null) return;
        (box.Text, box.Title) = questions.Ask(question);
        box.Open();
    }

    // OnMessageBoxResult S 0060d5b0: only the first button (result 0, yes/ok) acts, by the box's action
    void Answered(UiMessageBoxResult result)
    {
        if (result != UiMessageBoxResult.YesOrOk) return;
        if (questions.Asked == LoadSaveQuestion.Overwrite)
        {
            Save(edit?.Text ?? "");
            return;
        }
        if (questions.Asked != LoadSaveQuestion.Delete || list is null || list.Selected < 0 || list.Selected >= files.Count) return;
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
        FadeTo(0f);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        // the message box answers its own keys while it is shown
        if (!Visible || box is { Visible: true }) return;
        // the hotkeys click their buttons (HandleHotkey S 0049ffc0): closeButton 27, btLoad 13; uiClick0 first
        if (e.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();
            Sadk.Presentation.Audio.UiSounds.HotkeyClick(FindChild("closeButton", true, false) as BaseButton);
            Close();
        }
        else if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter })
        {
            GetViewport().SetInputAsHandled();
            Sadk.Presentation.Audio.UiSounds.HotkeyClick(FindChild("btLoad", true, false) as BaseButton);
            Confirm();
        }
    }
}

/// <summary>
/// The questions of the load and save panel's message box (<see cref="LoadSavePanel"/>) by the action a yes takes
/// (<c>MessageBox2</c> +0x28, <c>OnMessageBoxResult</c> S 0060d5b0).
/// </summary>
public enum LoadSaveQuestion
{
    /// <summary>
    /// <c>!Overwrite file?</c> under <c>!Save</c> (<c>Confirm</c> S 0060d000): a yes saves under the edit line's name.
    /// </summary>
    Overwrite = 0,

    /// <summary>
    /// <c>!Remove this file?</c> under <c>!Delete file</c> (<c>OnButtonClick</c> S 0060d4a0 on <c>btDelete</c>): a yes deletes
    /// the marked save.
    /// </summary>
    Delete = 1,
}

/// <summary>
/// The question the load and save panel's message box asked last, which decides what its yes does (<c>MessageBox2</c> +0x28,
/// 0 when the box is made, <c>Object::ctor</c> S 004a3cc0). Every question sets it: a deviation from the original, whose
/// overwrite question (<c>Confirm</c> S 0060d000) leaves it as an earlier delete question set it, so that a yes deleted the
/// marked save and saved nothing.
/// <code><![CDATA[
/// var questions = new LoadSaveQuestions();
/// questions.Ask(LoadSaveQuestion.Delete);                     // ("!Remove this file?", "!Delete file")
/// var (text, title) = questions.Ask(LoadSaveQuestion.Overwrite);
/// // questions.Asked == LoadSaveQuestion.Overwrite: a yes saves
/// ]]></code>
/// </summary>
public sealed class LoadSaveQuestions
{
    /// <summary>
    /// The question asked last (<see cref="LoadSaveQuestion.Overwrite"/> before any).
    /// </summary>
    public LoadSaveQuestion Asked { get; private set; } = LoadSaveQuestion.Overwrite;

    /// <summary>
    /// Asks a question: it becomes <see cref="Asked"/>; returns the box's text and title (text keys).
    /// </summary>
    public (string Text, string Title) Ask(LoadSaveQuestion question)
    {
        Asked = question;
        return question == LoadSaveQuestion.Delete ? ("!Remove this file?", "!Delete file") : ("!Overwrite file?", "!Save");
    }
}
