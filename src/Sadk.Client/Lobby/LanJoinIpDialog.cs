using System.Net;
using System.Xml.Linq;
using Godot;
using Sadk.Engine.Text;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// "Join with IP" of the LAN list, built from core.game's <c>game/ui/layout/lanJoinIpDialog.xml</c> (a remake layout after the
/// lobby's password dialog, <see cref="LobbyPasswordDialog"/>): the host's address as <c>&lt;ip&gt;:&lt;port&gt;</c>
/// (<see cref="LanAddress.TryParse"/>), so a game the broadcast does not reach (a public LAN game on another network) is joined
/// by its IP. Okay (Enter) joins a well-formed address and closes; a wrong one stays with <c>!Invalid IP address</c>; Cancel
/// (Esc) closes.
/// </summary>
public sealed partial class LanJoinIpDialog : Control
{
    /// <summary>
    /// The layout (core.game's assets).
    /// </summary>
    public const string LayoutFile = "game/ui/layout/lanJoinIpDialog.xml";

    readonly UiEdit? addressEdit;
    readonly Label? errorLabel;

    public LanJoinIpDialog() { }

    public LanJoinIpDialog(UiBuilder ui, XDocument? layout, int? bodySize = null)
    {
        Name = "LanJoinIpDialog";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        LobbyDialogHelper.RegisterKinds(ui);

        var (dialog, _) = LobbyDialogHelper.BuildNormalDialog(ui, this, layout, bodySize);
        if (dialog is null)
        {
            GD.PrintErr($"core.game.lan: {LayoutFile} missing; no Join with IP");
            return;
        }
        addressEdit = dialog.FindChild("AddressEdit", true, false) as UiEdit;
        if (LobbyDialogHelper.AttachTextBlock(dialog, "Format", bodySize) is { } format)
        {
            format.HorizontalAlignment = HorizontalAlignment.Center;
            format.Text = Locale.Localize("!core.game.lan.joinip.format");
        }
        errorLabel = LobbyDialogHelper.AttachTextBlock(dialog, "Error", bodySize);
        if (errorLabel is not null)
        {
            errorLabel.HorizontalAlignment = HorizontalAlignment.Center;
            errorLabel.SelfModulate = new Color(1f, 0.35f, 0.35f, 1f);
        }
        if (dialog.FindChild("OkayButton", true, false) is UiButton okay) okay.Pressed += Confirm;
        if (dialog.FindChild("AbortButton", true, false) is UiButton abort) abort.Pressed += Cancel;
        if (addressEdit is not null) addressEdit.TextChanged += _ => ShowError("");
    }

    /// <summary>
    /// A well-formed address was confirmed: the host's IP and port.
    /// </summary>
    public event Action<IPAddress, int>? Submitted;

    /// <summary>
    /// The dialog was closed without an address.
    /// </summary>
    public event Action? Cancelled;

    /// <summary>
    /// The text in the field.
    /// </summary>
    public string Address
    {
        get => addressEdit?.Text.Trim() ?? "";
        set { if (addressEdit is not null) addressEdit.Text = value; }
    }

    /// <summary>
    /// Opens over the list with <paramref name="address"/> in the field (the address last joined).
    /// </summary>
    public void Open(string address)
    {
        Address = address;
        ShowError("");
        Visible = true;
        GetParent()?.MoveChild(this, -1);
    }

    /// <summary>
    /// Okay's press: a well-formed <c>&lt;ip&gt;:&lt;port&gt;</c> joins and closes the dialog, anything else is named wrong.
    /// </summary>
    public void Confirm()
    {
        if (!Visible) return;
        if (!LanAddress.TryParse(Address, out var ip, out int port))
        {
            ShowError(Locale.Localize("!Invalid IP address"));
            return;
        }
        Visible = false;
        Submitted?.Invoke(ip, port);
    }

    /// <summary>
    /// <paramref name="address"/> typed and confirmed (unattended runs).
    /// </summary>
    public void SubmitAddress(string address)
    {
        Open(address);
        Confirm();
    }

    /// <summary>
    /// Cancel's press.
    /// </summary>
    public void Cancel()
    {
        if (!Visible) return;
        Visible = false;
        Cancelled?.Invoke();
    }

    void ShowError(string text)
    {
        if (errorLabel is not null) errorLabel.Text = text;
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
