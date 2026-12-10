using Godot;
using Sadk.Engine;

namespace Core.MapEditor;

/// <summary>
/// The editor's controls never keep the keyboard (the maintainer, 2026-12-10; docs/remake/map-editor.md §2): a button, check box,
/// slider, drop-down, tab bar, list or tree of the editor's screen takes no focus, so a key always reaches the editor (its
/// modes, its shortcuts, Space, Ctrl + Z) after a click on one. Only text fields take the keyboard, while they are typed in:
/// Enter, Escape or a click on the map gives it back. It covers every control under the editor's screen, the regions, tabs and
/// panels a mod adds included, also those added later; dialogs and menus (their own windows) keep their keyboard while open.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EditorKeyboard : IDisposable
{
    readonly Node root;
    readonly SceneTree tree;

    /// <summary>
    /// Keeps the keyboard off the controls under <paramref name="root"/> (a node in the scene tree) from now on.
    /// </summary>
    public EditorKeyboard(Node root)
    {
        this.root = root;
        tree = root.GetTree();
        Walk(root);
        tree.NodeAdded += Added;
    }

    public void Dispose() => tree.NodeAdded -= Added;

    void Added(Node n)
    {
        if (root.IsAncestorOf(n)) Take(n);
    }

    void Walk(Node n)
    {
        Take(n);
        foreach (var child in n.GetChildren()) Walk(child);
    }

    // a control of the screen's own window: a text field gives the keyboard back on Enter and Escape, any other takes none
    void Take(Node n)
    {
        if (n is not Control c || c.GetWindow() != tree.Root) return;
        switch (c)
        {
            case LineEdit line:
                line.TextSubmitted += _ => line.ReleaseFocus();
                line.GuiInput += e => GiveBackOnEscape(line, e);
                return;
            case TextEdit text:
                text.GuiInput += e => GiveBackOnEscape(text, e);
                return;
            case SpinBox spin:
                // its text field types; the arrows and the wheel need no focus
                spin.FocusMode = Control.FocusModeEnum.None;
                return;
            case TabContainer tabs:
                tabs.TabFocusMode = Control.FocusModeEnum.None;
                tabs.FocusMode = Control.FocusModeEnum.None;
                return;
            default:
                c.FocusMode = Control.FocusModeEnum.None;
                return;
        }
    }

    static void GiveBackOnEscape(Control c, InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            c.ReleaseFocus();
            c.AcceptEvent();
        }
    }
}
