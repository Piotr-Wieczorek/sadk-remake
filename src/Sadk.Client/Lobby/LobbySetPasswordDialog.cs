using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Host room password editor built from <c>lobby/ui/layout/lobbySetPasswordDialog.xml</c>
/// (<c>docs/sim/match-setup-room.md</c> §3.4): OK sets the password, Clear removes it, Cancel leaves it unchanged.
/// </summary>
public sealed partial class LobbySetPasswordDialog : Control
{
    public const string LayoutFile = "lobby/ui/layout/lobbySetPasswordDialog.xml";

    UiEdit? passwordEdit;
    UiButton? okayButton;
    UiButton? abortButton;
    UiButton? clearButton;

    public LobbySetPasswordDialog() { }

    public LobbySetPasswordDialog(UiBuilder ui, XDocument? layout, int? bodySize = null)
    {
        Name = "LobbySetPasswordDialog";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        LobbyDialogHelper.RegisterKinds(ui);

        var (dialog, _) = LobbyDialogHelper.BuildNormalDialog(ui, this, layout, bodySize);
        if (dialog is null) return;

        passwordEdit = dialog.FindChild("PasswordEdit", true, false) as UiEdit;
        okayButton = dialog.FindChild("OkayButton", true, false) as UiButton;
        abortButton = dialog.FindChild("AbortButton", true, false) as UiButton;
        clearButton = dialog.FindChild("ClearButton", true, false) as UiButton;

        if (okayButton is not null) okayButton.Pressed += Confirm;
        if (abortButton is not null) abortButton.Pressed += Cancel;
        if (clearButton is not null) clearButton.Pressed += Clear;
    }

    /// <summary>Raised on OK (new text) or Clear (empty string).</summary>
    public event Action<string>? PasswordChanged;

    public void Open(string currentPassword)
    {
        if (passwordEdit is not null) passwordEdit.Text = currentPassword;
        Visible = true;
        GetParent()?.MoveChild(this, -1);
    }

    public void Confirm()
    {
        if (!Visible) return;
        Visible = false;
        PasswordChanged?.Invoke(passwordEdit?.Text ?? "");
    }

    public void Clear()
    {
        if (!Visible) return;
        Visible = false;
        PasswordChanged?.Invoke("");
    }

    public void Cancel() => Visible = false;

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode is Key.Enter or Key.KpEnter) { GetViewport().SetInputAsHandled(); Confirm(); }
        else if (k.Keycode == Key.Escape) { GetViewport().SetInputAsHandled(); Cancel(); }
    }
}
