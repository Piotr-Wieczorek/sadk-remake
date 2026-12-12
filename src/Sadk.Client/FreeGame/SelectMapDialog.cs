using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// The map chooser (<c>menuselectmapdialog.xml</c>, <c>nMenu::SelectMapDialog</c>; frontend-screens.md §2.3, §3.5), a dialog
/// inside the free-game panel: the list <c>MapList</c> of the free-game maps (<see cref="FreeGameMaps"/>), each row the map's
/// title in its colour (the original's map type 0 rows (0.8, 1.0, 0.8), <c>MP_</c> rows (0.8, 0.8, 1.0); <c>RefreshMapList</c>
/// S 00615370, <c>MapSelect_FillMapList</c> S 00614ec0); <c>OkayButton</c> (enabled once a row is selected) and a double click
/// choose the selected map, <c>AbortButton</c> and <c>closeButton</c> close without a choice (S 00612e70, S 00614ac0,
/// S 00614b50). The dialog shows names only, as the original's, and after
/// them the mods a map brings or needs (<see cref="MapOutlook.Line"/>, whole as the row's tip).
/// </summary>
public sealed partial class SelectMapDialog : Control
{
    /// <summary>
    /// The dialog's layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menuselectmapdialog.xml";

    /// <summary>
    /// The row colour of map type 0 (S 00614ec0).
    /// </summary>
    public static Color FreeMapColour => new(0.8f, 1.0f, 0.8f, 1f);

    /// <summary>
    /// The row colour of a name with <c>MP_</c> (tested without case, S 00614ec0).
    /// </summary>
    public static Color MpMapColour => new(0.8f, 0.8f, 1.0f, 1f);

    readonly IReadOnlyList<FreeGameMap> maps = Array.Empty<FreeGameMap>();
    readonly Func<string, MapOutlook?>? look;
    UiList? list;
    UiButton? okay;

    public SelectMapDialog() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the dialog's layout (<see cref="LayoutFile"/>)</param>
    /// <param name="maps">the maps in list order</param>
    /// <param name="parent">the free-game panel's <c>Dialog</c>, which the dialog fills</param>
    /// <param name="look">what a map brings and needs of mods, said after its title (the remake's own); null: nothing</param>
    public SelectMapDialog(UiBuilder ui, XDocument? layout, IReadOnlyList<FreeGameMap> maps, Control parent, Func<string, MapOutlook?>? look = null)
    {
        this.look = look;
        this.maps = maps;
        Name = "SelectMapDialog";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        parent.AddChild(this);
        if (layout?.Root is not { } root)
        {
            GD.PrintErr($"core.game.freegame: {LayoutFile} missing; no map chooser");
            return;
        }
        var e = ui.Templates.Element(root);
        var rect = e.Rect(parent.Size, ui.Screen);
        Position = rect.Position;
        Size = rect.Size;
        foreach (var child in e.Created()) ui.Build(child, this, rect.Size);
        // the dialog's frame takes the clicks, so the panel below does not see them. Its child widget <text> (a label with
        // its content as its own attribute, docked to the top) is read by the builder as the frame's own text and drawn at the
        // frame's corner over the title; the frame shows no text of its own ([known] Picture::LoadFromXml S 004b16f0 →
        // ShapedObject S 004b5230 → Object S 004a76c0: a picture has a shape and a tip, no text). The child label <text> loads
        // its own text from a grandchild "text" (Label::LoadFromXml S 004b1d50 → S 004ab9f0), which does not exist, so it is
        // empty too
        if (FindChild("Dialog", false, false) is UiNode frame)
        {
            frame.MouseFilter = MouseFilterEnum.Stop;
            if (frame.Label is { } own) own.Visible = false;
        }
        list = FindChild("MapList", true, false) as UiList;
        okay = FindChild("OkayButton", true, false) as UiButton;
        if (okay is not null) okay.Pressed += Confirm;
        if (FindChild("AbortButton", true, false) is UiButton abort) abort.Pressed += Abort;
        if (FindChild("closeButton", true, false) is UiButton close) close.Pressed += Abort;
        if (list is not null)
        {
            list.RowSelected += _ => EnableOkay(true);
            list.RowActivated += i => { list.Select(i); Confirm(); };
        }
        Fill();
    }

    /// <summary>
    /// The maps in list order.
    /// </summary>
    public IReadOnlyList<FreeGameMap> Maps => maps;

    /// <summary>
    /// The selected row, −1 none.
    /// </summary>
    public int Selected => list?.Selected ?? -1;

    /// <summary>
    /// A map was chosen: its package's logical path (the original notifies the file name).
    /// </summary>
    public event Action<string>? MapChosen;

    void Fill()
    {
        if (list is null) return;
        list.Clear();
        foreach (var m in maps)
        {
            var mods = look?.Invoke(m.Path);
            bool said = mods is { Line.Length: > 0 };
            var row = list.Add(said ? $"{m.Title} · {mods!.Line}" : m.Title,
                said && mods!.Refused ? FreeGamePanel.MissingModColour : m.Name.StartsWith("MP_", StringComparison.OrdinalIgnoreCase) ? MpMapColour : FreeMapColour, fitted: said);
            if (said) row.TooltipText = mods!.Full;
        }
        EnableOkay(false);
    }

    void EnableOkay(bool on)
    {
        if (okay is null) return;
        okay.Disabled = !on;
        okay.Modulate = on ? Colors.White : new Color(0.5f, 0.5f, 0.5f, 1f);
    }

    /// <summary>
    /// Shows the dialog over the panel.
    /// </summary>
    public void Open()
    {
        Visible = true;
        GetParent()?.MoveChild(this, -1);
    }

    /// <summary>
    /// Selects a row (an unattended run).
    /// </summary>
    public void Select(int row) => list?.Select(row);

    /// <summary>
    /// <c>OkayButton</c>: closes and notifies the selected map, when a row is selected.
    /// </summary>
    public void Confirm()
    {
        Visible = false;
        if (Selected >= 0 && Selected < maps.Count) MapChosen?.Invoke(maps[Selected].Path);
    }

    /// <summary>
    /// <c>AbortButton</c>, <c>closeButton</c>: closes without a choice.
    /// </summary>
    public void Abort() => Visible = false;
}
