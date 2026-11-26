using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.FreeGame;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Lobby multiplayer map picker built from <c>lobby/ui/layout/lobbySelectMapDialog.xml</c>
/// (<c>LobbyMenu::SelectMapDialog</c> S 00459cd0; <c>docs/sim/match-setup-room.md</c> §2.2, §3.4):
/// lists all multiplayer (<c>MP_</c>) maps in colour <c>(0.8, 1.0, 0.8)</c>, confirms on OK or double click.
/// </summary>
public sealed partial class LobbySelectMapDialog : Control
{
    public const string LayoutFile = "lobby/ui/layout/lobbySelectMapDialog.xml";

    static readonly Color RowColour = new(0.8f, 1.0f, 0.8f, 1f);

    readonly List<FreeGameMap> mpMaps = new();
    UiList? mapList;
    UiButton? okayButton;
    UiButton? abortButton;

    public LobbySelectMapDialog() { }

    public LobbySelectMapDialog(UiBuilder ui, XDocument? layout, IReadOnlyList<FreeGameMap> maps, int? bodySize = null)
    {
        Name = "LobbySelectMapDialog";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        LobbyDialogHelper.RegisterKinds(ui);

        foreach (var m in maps)
            if (m.Name.Contains("MP_", StringComparison.OrdinalIgnoreCase)) mpMaps.Add(m);
        if (mpMaps.Count == 0) mpMaps.AddRange(maps);

        var (dialog, _) = LobbyDialogHelper.BuildNormalDialog(ui, this, layout, bodySize);
        if (dialog is null) return;

        mapList = dialog.FindChild("MapList", true, false) as UiList;
        okayButton = dialog.FindChild("OkayButton", true, false) as UiButton;
        abortButton = dialog.FindChild("AbortButton", true, false) as UiButton;

        if (okayButton is not null) okayButton.Pressed += Confirm;
        if (abortButton is not null) abortButton.Pressed += Cancel;
        if (mapList is not null)
        {
            mapList.RowSelected += _ => LobbyDialogHelper.SetButtonEnabled(okayButton, true);
            mapList.RowActivated += idx => { mapList.Select(idx); Confirm(); };
        }

        Fill();
    }

    public event Action<FreeGameMap>? MapChosen;

    void Fill()
    {
        if (mapList is null) return;
        mapList.Clear();
        foreach (var m in mpMaps)
            mapList.Add(m.Title, RowColour);
        LobbyDialogHelper.SetButtonEnabled(okayButton, false);
    }

    public void Open()
    {
        Visible = true;
        GetParent()?.MoveChild(this, -1);
    }

    public void Confirm()
    {
        if (!Visible || mapList is null) return;
        int idx = mapList.Selected;
        if (idx < 0 || idx >= mpMaps.Count) return;
        Visible = false;
        MapChosen?.Invoke(mpMaps[idx]);
    }

    public void Cancel() => Visible = false;

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode is Key.Enter or Key.KpEnter) { GetViewport().SetInputAsHandled(); Confirm(); }
        else if (k.Keycode == Key.Escape) { GetViewport().SetInputAsHandled(); Cancel(); }
    }
}
