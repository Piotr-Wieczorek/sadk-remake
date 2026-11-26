using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Lobby account login dialog built from the original <c>lobby/ui/layout/lobbyLoginDialog.xml</c>
/// (<c>LobbyMenu::LoginDialog</c> S 0043cbf0): username, CD key, password, remember-login checkbox,
/// Okay (log in), CreateAccount (self-registration), RetrieveAccount and Close.
/// </summary>
public sealed partial class LobbyLoginDialog : Control
{
    public const string LayoutFile = "lobby/ui/layout/lobbyLoginDialog.xml";

    UiEdit? serverEdit;
    UiEdit? usernameEdit;
    UiEdit? cdKeyEdit;
    UiEdit? passwordEdit;
    UiButton? saveCheck;
    UiButton? okayButton;
    UiButton? createButton;
    UiButton? retrieveButton;
    UiButton? closeButton;
    Label? statusLabel;
    bool busy;

    public LobbyLoginDialog() { }

    public LobbyLoginDialog(UiBuilder ui, XDocument? layout, int? bodySize = null)
    {
        Name = "LobbyLoginDialog";
        MouseFilter = MouseFilterEnum.Ignore;
        LobbyDialogHelper.RegisterKinds(ui);

        var extended = WithServerField(layout);
        var (dialog, dialogEl) = LobbyDialogHelper.BuildNormalDialog(ui, this, extended, bodySize);
        if (dialog is null)
        {
            GD.PrintErr($"core.game.lobby: {LayoutFile} missing; cannot build login dialog");
            return;
        }

        foreach (var name in new[] { "Server", "Username", "CDKey", "Password", "SaveUsername" })
            LobbyDialogHelper.AttachDescription(dialog, dialogEl, name);

        serverEdit = dialog.FindChild("Server", true, false) as UiEdit;
        if (serverEdit?.FindChild("Description", false, false) is Label serverDesc)
            serverDesc.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        usernameEdit = dialog.FindChild("Username", true, false) as UiEdit;
        cdKeyEdit = dialog.FindChild("CDKey", true, false) as UiEdit;
        passwordEdit = dialog.FindChild("Password", true, false) as UiEdit;
        saveCheck = dialog.FindChild("SaveUsername", true, false) as UiButton;
        okayButton = dialog.FindChild("Okay", true, false) as UiButton;
        createButton = dialog.FindChild("CreateAccount", true, false) as UiButton;
        retrieveButton = dialog.FindChild("RetrieveAccount", true, false) as UiButton;
        closeButton = dialog.FindChild("Close", true, false) as UiButton;

        if (saveCheck is not null)
            saveCheck.Pressed += () => saveCheck.Marked = !saveCheck.Marked;

        if (okayButton is not null)
            okayButton.Pressed += () => Submit(createAccount: false);

        if (createButton is not null)
            createButton.Pressed += () => Submit(createAccount: true);

        if (retrieveButton is not null)
            retrieveButton.Pressed += () => SetStatus("Account recovery is not available on this server.", isError: true);

        if (closeButton is not null)
            closeButton.Pressed += () => CloseRequested?.Invoke();

        // Status line between SaveUsername (y=285) and the bottom buttons (y≈340).
        statusLabel = new Label
        {
            Name = "Status",
            Position = new Vector2(36, 308),
            Size = new Vector2(Math.Max(100, dialog.Size.X - 72), 24),
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        UiFonts.StyleLayout(statusLabel, "Body_Arial");
        if (bodySize is { } fs) statusLabel.AddThemeFontSizeOverride("font_size", fs);
        dialog.AddChild(statusLabel);
    }

    /// <summary>
    /// Clones <c>lobbyLoginDialog.xml</c> and inserts the remake's <c>Server</c> (<c>host:port</c>) edit field at the top
    /// of the form, shifting the original fields down by 45 px and expanding the dialog height from 360 to 408 px.
    /// </summary>
    static XDocument? WithServerField(XDocument? layout)
    {
        if (layout?.Root is null) return layout;
        var copy = new XDocument(layout);
        var dialog = copy.Root!.Element("Dialog");
        if (dialog is null) return copy;

        dialog.Element("deployment")?.SetAttributeValue("size", "345 408");
        dialog.Element("background")?.SetAttributeValue("height", "408");

        ShiftY(dialog.Element("Username"), 45);
        ShiftY(dialog.Element("CDKey"), 45);
        ShiftY(dialog.Element("Password"), 45);
        ShiftY(dialog.Element("SaveUsername"), 45);

        var serverEl = new XElement("Server",
            new XAttribute("template", "NormalDialog_Edit"),
            new XAttribute("maxLength", "128"),
            new XAttribute("allowedChars", "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.:-_[]"),
            new XAttribute("controltype", "EditEx"),
            new XElement("deployment", new XAttribute("offset", "40 105"), new XAttribute("alignx", "left"), new XAttribute("aligny", "top")),
            new XElement("description", new XAttribute("content", "Server (host:port)")));

        var firstEdit = dialog.Element("Username");
        if (firstEdit is not null) firstEdit.AddBeforeSelf(serverEl);
        else dialog.Add(serverEl);
        return copy;
    }

    static void ShiftY(XElement? element, int dy)
    {
        var dep = element?.Element("deployment");
        var offset = dep?.Attribute("offset")?.Value;
        if (dep is null || string.IsNullOrWhiteSpace(offset)) return;
        var parts = offset.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && int.TryParse(parts[1], out int y))
            dep.SetAttributeValue("offset", $"{parts[0]} {y + dy}");
    }

    public string ServerAddress
    {
        get => serverEdit?.Text ?? "";
        set { if (serverEdit is not null) serverEdit.Text = value; }
    }

    public string Username
    {
        get => usernameEdit?.Text ?? "";
        set { if (usernameEdit is not null) usernameEdit.Text = value; }
    }

    public string CdKey
    {
        get => cdKeyEdit?.Text ?? "";
        set { if (cdKeyEdit is not null) cdKeyEdit.Text = value; }
    }

    public string Password
    {
        get => passwordEdit?.Text ?? "";
        set { if (passwordEdit is not null) passwordEdit.Text = value; }
    }

    public bool SaveLogin
    {
        get => saveCheck?.Marked ?? false;
        set { if (saveCheck is not null) saveCheck.Marked = value; }
    }

    /// <summary>Raised when the player submits credentials (<c>serverAddress, username, password, cdKey, saveLogin, createAccount</c>).</summary>
    public event Action<string, string, string, string, bool, bool>? LoginRequested;

    /// <summary>Raised when the player closes the login dialog.</summary>
    public event Action? CloseRequested;

    public void SetBusy(bool isBusy, string? status = null)
    {
        busy = isBusy;
        LobbyDialogHelper.SetButtonEnabled(okayButton, !isBusy);
        LobbyDialogHelper.SetButtonEnabled(createButton, !isBusy);
        LobbyDialogHelper.SetButtonEnabled(retrieveButton, !isBusy);
        if (status is not null) SetStatus(status, isError: false);
    }

    public void SetStatus(string text, bool isError)
    {
        if (statusLabel is null) return;
        statusLabel.Text = text;
        statusLabel.SelfModulate = isError ? new Color(1f, 0.35f, 0.35f, 1f) : new Color(0.95f, 0.92f, 0.78f, 1f);
    }

    public void Submit(bool createAccount = false)
    {
        if (busy) return;
        string server = ServerAddress.Trim();
        if (server.Length == 0)
        {
            SetStatus("Please enter a server address (host:port).", isError: true);
            return;
        }
        string user = Username.Trim();
        if (user.Length == 0)
        {
            SetStatus("Please enter a username.", isError: true);
            return;
        }
        LoginRequested?.Invoke(server, user, Password, CdKey.Trim(), SaveLogin, createAccount);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode is Key.Enter or Key.KpEnter)
        {
            GetViewport().SetInputAsHandled();
            Submit(createAccount: false);
        }
        else if (k.Keycode == Key.Escape)
        {
            GetViewport().SetInputAsHandled();
            CloseRequested?.Invoke();
        }
    }
}
