using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Text;
using Sadk.Session.Net;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The network info dialog (<c>nMenu::NetInfo</c>, dialog slot 7, <c>menunetinfo.xml</c>; frontend-screens.md §2.9, §3.11), opened
/// and closed by the key <c>x</c> in a network match (<c>nMenu::Game::OnChar</c> S 005eb180; <see cref="CurrentMatch.NetInfoAction"/>):
/// <list type="bullet">
/// <item><c>NetInfo</c> S 005fd080 and <c>LoadFromXml</c> S 005fdf80: the frame <c>dialog</c> (580 × 334, centred; <c>ui_menus
/// 342 485 346 448</c>, border 96), the title <c>!Game info</c>, eight rows of the five labels <c>id&lt;n&gt;</c>,
/// <c>name&lt;n&gt;</c>, <c>team&lt;n&gt;</c>, <c>controller&lt;n&gt;</c>, <c>net&lt;n&gt;</c> (row 0 at y 90, 20 pixels per
/// row; columns at x 50, 120, 240, 310, 420), the line <c>sync</c> and the button <c>exit</c>, made in code with
/// <c>!Cancel</c> and then given the layout's <c>!OK</c>; the hidden <c>close</c> is not built;</item>
/// <item><c>OnShow</c> S 005fd350 zeroes the timer; <c>Update</c> S 005fdf00 refreshes in the first update and then every 1.0 s of
/// real time (<see cref="RefreshSeconds"/>);</item>
/// <item><c>RefreshInfo</c> S 005fd5a0: a row per active player table entry 0..7 (<see cref="NetInfoLines"/>; a row of an inactive
/// entry keeps its texts), the name in the player's colour; the connection column names the way the player came in to the host
/// (<see cref="NetSession.WayInOf"/>) where the original names the line chosen in the options.</item>
/// </list>
/// The exit button or the dialog's close request (Esc) closes it.
/// </summary>
public sealed partial class NetInfoDialog : Control
{
    /// <summary>
    /// The layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menunetinfo.xml";

    /// <summary>
    /// <c>NetInfo::Update</c> S 005fdf00: the rows are refreshed every second of real time.
    /// </summary>
    public const double RefreshSeconds = 1.0;

    /// <summary>
    /// The rows (<c>NetInfo</c>'s arrays of eight labels).
    /// </summary>
    public const int Rows = 8;

    static readonly string[] Columns = { "id", "name", "team", "controller", "net" };

    readonly Label?[,] cells = new Label?[Rows, 5];
    readonly Label? sync;
    readonly NetSession? session;
    readonly PlayerRoster? players;
    readonly PlayerColours? colours;
    double sinceRefresh;
    bool refreshDue;

    public NetInfoDialog() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the layout (<see cref="LayoutFile"/>)</param>
    /// <param name="session">the network match's session</param>
    /// <param name="players">the match's players as the main thread reads them</param>
    /// <param name="colours">the players' colours</param>
    public NetInfoDialog(UiBuilder ui, XDocument? layout, NetSession session, PlayerRoster players, PlayerColours colours)
    {
        this.session = session;
        this.players = players;
        this.colours = colours;
        Name = "NetInfo";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        if (layout?.Root is not { } rootXml)
        {
            GD.PrintErr($"core.game: {LayoutFile} missing; no network info");
            return;
        }
        var root = ui.Templates.Element(rootXml);
        // the frame centred on the screen (Overlapped::CenterDialog); the rows, the line and the button stand in it
        var frameElement = root.Child("dialog");
        var rect = frameElement.Rect(ui.Screen, ui.Screen);
        Size = rect.Size;
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -rect.Size.X / 2;
        OffsetRight = rect.Size.X / 2;
        OffsetTop = -rect.Size.Y / 2;
        OffsetBottom = rect.Size.Y / 2;
        var frame = new UiNode { Name = "dialog", Size = rect.Size, MouseFilter = MouseFilterEnum.Stop };
        AddChild(frame);
        ui.Shape(frame, frameElement.Child("background"), frameElement);
        Point(ui, root.Child("title"), frame, rect.Size, "!Game info", font: null, translate: true);
        for (int row = 0; row < Rows; row++)
            for (int column = 0; column < Columns.Length; column++)
                cells[row, column] = Point(ui, root.Child(Columns[column] + row), frame, rect.Size, "", UiElement.LabelFont, translate: false);
        sync = Point(ui, root.Child("sync"), frame, rect.Size, "", UiElement.LabelFont, translate: false);
        // the button made with !Cancel, then the layout's member, which gives it its text (!OK in the install)
        if (root.Child("exit") is { Exists: true } exitElement)
        {
            var exit = (UiButton)ui.Build(exitElement, frame, rect.Size, "button");
            exit.Visible = true;
            if (exit.Label is { } label && string.IsNullOrEmpty(exitElement.Text()?.Content)) label.Text = "!Cancel";
            exit.Pressed += Close;
        }
    }

    // a label at the element's point in the frame, in its layout's font or the code's
    static Label? Point(UiBuilder ui, UiElement e, Control frame, Vector2 size, string content, string? font, bool translate)
    {
        if (!e.Exists) return null;
        var at = new Control { Name = e.Name, Position = e.Rect(size, ui.Screen).Position, MouseFilter = MouseFilterEnum.Ignore };
        frame.AddChild(at);
        var t = e.Text() ?? new UiText("", null, null, "left", Vector2.Zero, Vector2.Zero, false);
        var label = UiBuilder.Text(at, t with { Content = content, Font = t.Font ?? font }, centred: false);
        // the rows are localised as they are written (the names are no keys)
        label.AutoTranslateMode = translate ? AutoTranslateModeEnum.Always : AutoTranslateModeEnum.Disabled;
        return label;
    }

    /// <summary>
    /// The dialog is open.
    /// </summary>
    public bool IsOpen => Visible;

    /// <summary>
    /// The key <c>x</c>: opens the dialog, or closes it when it is open.
    /// </summary>
    public void Toggle()
    {
        if (Visible) Close();
        else Open();
    }

    /// <summary>
    /// <c>OnShow</c> S 005fd350: shown over the screen, refreshed in the first update.
    /// </summary>
    public void Open()
    {
        sinceRefresh = 0;
        refreshDue = true;
        Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Dialog);
        Visible = true;
        GetParent()?.MoveChild(this, -1);
    }

    /// <summary>
    /// The exit button or the close request: the dialog closes.
    /// </summary>
    public void Close() => Visible = false;

    /// <summary>
    /// The row texts as the last refresh wrote them (a row's five columns), for an unattended run's check.
    /// </summary>
    public string RowText(int row) => row is >= 0 and < Rows
        ? string.Join(" | ", Enumerable.Range(0, Columns.Length).Select(c => cells[row, c]?.Text ?? ""))
        : "";

    /// <summary>
    /// The line <c>sync</c> as the last refresh wrote it.
    /// </summary>
    public string SyncText => sync?.Text ?? "";

    public override void _Process(double delta)
    {
        if (!Visible) return;
        sinceRefresh += delta;
        if (!refreshDue && sinceRefresh < RefreshSeconds) return;
        refreshDue = false;
        sinceRefresh = 0;
        Refresh();
    }

    // RefreshInfo S 005fd5a0
    void Refresh()
    {
        if (session is null || players is null) return;
        var slots = session.Description.Slots;
        for (int row = 0; row < Rows; row++)
        {
            if (!players.IsActive(row)) continue;
            var p = players.Of(row);
            var slot = slots.FirstOrDefault(s => s.PlayerIndex == row);
            var line = NetInfoLines.Of(row, p.NameIsKey ? Locale.Fetch(p.Name) : p.Name, p.Team, slot,
                slot is null ? LinkPath.Unknown : session.WayInOf(slot.Owner), Locale.Localize);
            Set(row, 0, line.Id);
            Set(row, 1, line.Name);
            if (cells[row, 1] is { } name && colours is not null) name.SelfModulate = colours.Of(row);
            Set(row, 2, line.Team);
            Set(row, 3, line.Controller);
            Set(row, 4, line.Net);
        }
        if (sync is not null)
            sync.Text = NetInfoLines.Sync(Sadk.Engine.Mods.EngineInfo.Version.ToString(), session.InSync, session.NetTickLength, Locale.Localize);
    }

    void Set(int row, int column, string text)
    {
        if (cells[row, column] is { } label) label.Text = text;
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed(InputActions.Name("ui_cancel"))) return;
        GetViewport().SetInputAsHandled();
        Close();
    }
}
