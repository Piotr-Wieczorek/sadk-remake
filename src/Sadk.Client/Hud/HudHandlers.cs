using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The frame's intents: <c>core.game.statistics {series?, tab?}</c> opens or closes the statistics panel (<c>btStatistics</c>; a
/// series 0..7 opens it on that category, a tab 0..3 on that page), <c>core.game.statistics.click {list, row}</c> clicks one of its rows, <c>core.game.messages.goto {row}</c> clicks a message row as the left button does,
/// <c>core.game.messages.delete {row}</c> as the right button does; <c>core.game.minimap {u, v}</c> left-clicks the minimap at a
/// point of its widget (0..1 across and down: the camera moves there), <c>core.game.minimap.wheel {u, v, notches}</c> turns the
/// mouse wheel there (forward positive), <c>core.game.minimap.pan {dx, dy}</c> drags the picture with the middle button by that
/// fraction of the widget.
/// </summary>
public sealed class HudHandlers
{
    /// <summary>
    /// The match's game screen frame, bound by the HUD's installer while the match runs.
    /// </summary>
    internal MatchBinding<HudFrame> Frame { get; } = new();

    [Handler("core.game.statistics")]
    void Statistics(SeriesParams p)
    {
        if (Frame.Target?.Statistics is not { } s) return;
        if (p.Series >= 0 || p.Tab >= 0)
        {
            if (p.Series >= 0) s.Choose(p.Series);
            if (p.Tab >= 0) s.ShowTab(p.Tab);
            if (!s.Visible || s.Fading) s.Open();
        }
        else s.Toggle();
        GD.Print($"core.game.statistics: {(s.Visible ? $"open, tab {s.Tab}, series {s.Category}, shown players {string.Join(",", s.ShownPlayers)}" : "closed")}");
    }

    /// <summary>
    /// <c>core.game.statistics.click {list, row}</c>: a click on a row of the open statistics panel: list 0 the goods rows, 1 the
    /// soldier rows (the good's inventory curve on or off), 2 the player rows (the curve's switch), 3 the building rows (select
    /// the nearest building of the type).
    /// </summary>
    [Handler("core.game.statistics.click")]
    void StatisticsClick(StatisticsClickParams p)
    {
        if (Frame.Target?.Statistics is not { } s) return;
        switch (p.List)
        {
            case 0 or 1: s.ClickGoodRow(p.List, p.Row); break;
            case 2: s.ClickPlayerRow(p.Row); break;
            case 3: s.ClickBuildingRow(p.Row); break;
        }
        GD.Print($"core.game.statistics.click: list {p.List} row {p.Row}: inventory curves {string.Join(",", s.InventoryGoods.Select(g => g.Key))}; "
            + $"switches {string.Join("", Enumerable.Range(0, 8).Select(i => s.CurveEnabled(i) ? '1' : '0'))}; {(s.Visible ? "open" : "closing")}");
    }

    [Handler("core.game.messages.goto")]
    void GoTo(RowParams p) => Frame.Target?.Messages?.ClickRow(p.Row, left: true);

    [Handler("core.game.messages.delete")]
    void Delete(RowParams p) => Frame.Target?.Messages?.ClickRow(p.Row, left: false);

    /// <summary>
    /// <c>core.game.quests</c>: a click on <c>btQuests</c> (the quest log shown or hidden).
    /// </summary>
    [Handler("core.game.quests")]
    void Quests() => Frame.Target?.ToggleQuestLog();

    /// <summary>
    /// <c>core.game.topbar {menu, entry}</c>: a click on a drop-down's button (<c>entry</c> −1; <c>menu</c> 0 <c>cbMessages</c>, 1
    /// <c>cbMenu</c>) or on one of its entries.
    /// </summary>
    [Handler("core.game.topbar")]
    void TopBar(TopBarParams p)
    {
        if ((p.Menu == 0 ? Frame.Target?.MessageFilter : Frame.Target?.Menu) is not { } d) return;
        if (p.Entry < 0) d.Toggle();
        else d.Choose(p.Entry);
    }

    /// <summary>
    /// <c>core.game.requester {yes}</c>: the open requester answered (Yes or No).
    /// </summary>
    [Handler("core.game.requester")]
    void Requester(AnswerParams p)
    {
        if (Frame.Target?.LeaveRequester is not { } r) return;
        if (p.Yes) r.Yes();
        else r.Close();
    }

    /// <summary>
    /// <c>core.game.loadpanel {row, load, delete, answer}</c>: a row of the load panel marked (−1: none) and, with <c>load</c>,
    /// loaded; <c>delete</c> clicks <c>btDelete</c>, <c>answer</c> (≥ 0) presses that button of the panel's message box.
    /// </summary>
    [Handler("core.game.loadpanel")]
    void LoadPanel(LoadPanelParams p)
    {
        if (Frame.Target?.LoadPanel is not { } panel) return;
        if (p.Row >= 0) panel.Select(p.Row);
        if (p.Delete) panel.AskDelete();
        if (p.Answer >= 0) panel.MessageBox?.Answer(p.Answer);
        if (p.Load) panel.Load();
        GD.Print($"core.game.loadpanel: {(panel.Visible ? "open" : "closed")}, {panel.Files.Count} saves: {string.Join(", ", panel.Files)}");
    }

    /// <summary>
    /// <c>core.game.savepanel {row, name, save, delete, answer}</c>: a row of the save panel marked (−1: none; its name goes into
    /// the edit line), <c>name</c> typed into the emptied edit line character by character (the field's rules apply),
    /// <c>delete</c> clicks <c>btDelete</c>, <c>answer</c> (≥ 0) presses that button of the panel's message box, <c>save</c>
    /// clicks <c>btLoad</c> (the save).
    /// </summary>
    [Handler("core.game.savepanel")]
    void SavePanel(SavePanelParams p)
    {
        if (Frame.Target?.SavePanel is not { } panel) return;
        if (p.Row >= 0) panel.Select(p.Row);
        if (p.Name is { } name && panel.Edit is { } edit)
        {
            edit.Text = "";
            foreach (char c in name) edit.Type(c);
        }
        if (p.Delete) panel.AskDelete();
        if (p.Answer >= 0) panel.MessageBox?.Answer(p.Answer);
        if (p.Save) panel.Confirm();
        GD.Print($"core.game.savepanel: {(panel.Visible ? "open" : "closed")}, name \"{panel.Edit?.Text}\", box action {panel.BoxAction}, "
            + $"{panel.Files.Count} saves: {string.Join(", ", panel.Files)}");
    }

    /// <summary>
    /// <c>core.game.sacrificetarget {player}</c>: an entry of the open target chooser clicked (−1: closed).
    /// </summary>
    [Handler("core.game.sacrificetarget")]
    void SacrificeTarget(PlayerParams p)
    {
        if (Frame.Target?.SacrificeTargets is not { } panel) return;
        GD.Print($"core.game.sacrificetarget: targets {string.Join(", ", panel.Targets)}");
        if (p.Player < 0) panel.Close();
        else panel.Choose(p.Player);
    }

    /// <summary>
    /// <c>core.game.sacrificetarget.open {building}</c> (debug): the target chooser opened for a building as action 22 opens it.
    /// </summary>
    [Handler("core.game.sacrificetarget.open")]
    void OpenSacrificeTarget(BuildingParams p) => Frame.Target?.OpenSacrificeTargets(new EntityId(p.Building));

    [Handler("core.game.minimap")]
    void Minimap(PointParams p) => Frame.Target?.Minimap?.FocusAt(new Vector2(p.U, p.V));

    [Handler("core.game.minimap.wheel")]
    void MinimapWheel(MinimapWheelParams p) => Frame.Target?.Minimap?.Wheel(p.Notches, new Vector2(p.U, p.V));

    [Handler("core.game.minimap.pan")]
    void MinimapPan(MinimapPanParams p) => Frame.Target?.Minimap?.Pan(p.Dx, p.Dy);
}

/// <summary>
/// A drop-down of the top bar (0 <c>cbMessages</c>, 1 <c>cbMenu</c>) and its entry (−1: the button).
/// </summary>
public sealed record TopBarParams(int Menu = 0, int Entry = -1);

/// <summary>
/// A statistics series and a page (−1 both: toggle without choosing).
/// </summary>
public sealed record SeriesParams(int Series = -1, int Tab = -1);

/// <summary>
/// A row of the statistics panel: list 0 goods, 1 soldiers, 2 players, 3 buildings.
/// </summary>
public sealed record StatisticsClickParams(int List = 0, int Row = 0);

/// <summary>
/// A message row 0..6.
/// </summary>
public sealed record RowParams(int Row = 0);

/// <summary>
/// A point of the minimap, 0..1 across and down.
/// </summary>
public sealed record PointParams(float U = 0.5f, float V = 0.5f);

/// <summary>
/// The mouse wheel turned by <c>Notches</c> (forward positive: zoom in) over a point of the minimap, 0..1 across and down.
/// </summary>
public sealed record MinimapWheelParams(float U = 0.5f, float V = 0.5f, int Notches = 1);

/// <summary>
/// A middle-button drag over the minimap by (<c>Dx</c>, <c>Dy</c>), fractions of the widget.
/// </summary>
public sealed record MinimapPanParams(float Dx = 0f, float Dy = 0f);

/// <summary>
/// A requester's answer.
/// </summary>
public sealed record AnswerParams(bool Yes = false);

/// <summary>
/// A load panel row (−1 none), whether to load it, to click <c>btDelete</c>, and the message box's button to press (−1 none).
/// </summary>
public sealed record LoadPanelParams(int Row = -1, bool Load = false, bool Delete = false, int Answer = -1);

/// <summary>
/// A save panel row (−1 none), a name to type (null: none), whether to save, to click <c>btDelete</c>, and the message box's
/// button to press (−1 none).
/// </summary>
public sealed record SavePanelParams(int Row = -1, string? Name = null, bool Save = false, bool Delete = false, int Answer = -1);

/// <summary>
/// A player index (−1 none).
/// </summary>
public sealed record PlayerParams(int Player = -1);

/// <summary>
/// A building's entity id.
/// </summary>
public sealed record BuildingParams(int Building = 0);
