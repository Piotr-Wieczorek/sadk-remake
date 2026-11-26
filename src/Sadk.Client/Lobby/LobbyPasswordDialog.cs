using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Password prompt when joining a password-protected game (<c>lobby/ui/layout/lobbyGetPasswordDialog.xml</c>;
/// <c>docs/sim/match-setup-room.md</c> §3.2).
/// </summary>
public sealed partial class LobbyPasswordDialog : Control
{
    public const string LayoutFile = "lobby/ui/layout/lobbyGetPasswordDialog.xml";

    UiEdit? passwordEdit;
    UiButton? okayButton;
    UiButton? abortButton;

    public LobbyPasswordDialog() { }

    public LobbyPasswordDialog(UiBuilder ui, XDocument? layout, int? bodySize = null)
    {
        Name = "LobbyPasswordDialog";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        LobbyDialogHelper.RegisterKinds(ui);

        var (dialog, _) = LobbyDialogHelper.BuildNormalDialog(ui, this, layout, bodySize);
        if (dialog is null) return;

        passwordEdit = dialog.FindChild("PasswordEdit", true, false) as UiEdit;
        okayButton = dialog.FindChild("OkayButton", true, false) as UiButton;
        abortButton = dialog.FindChild("AbortButton", true, false) as UiButton;

        if (okayButton is not null) okayButton.Pressed += Confirm;
        if (abortButton is not null) abortButton.Pressed += Cancel;
    }

    public event Action<string>? Submitted;
    public event Action? Cancelled;

    public void Open()
    {
        if (passwordEdit is not null) passwordEdit.Text = "";
        Visible = true;
        GetParent()?.MoveChild(this, -1);
    }

    public void Confirm()
    {
        if (!Visible) return;
        Visible = false;
        Submitted?.Invoke(passwordEdit?.Text ?? "");
    }

    public void Cancel()
    {
        if (!Visible) return;
        Visible = false;
        Cancelled?.Invoke();
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode is Key.Enter or Key.KpEnter)
        {
            GetViewport().SetInputAsHandled();
            Confirm();
        }
        else if (k.Keycode == Key.Escape)
        {
            GetViewport().SetInputAsHandled();
            Cancel();
        }
    }
}
