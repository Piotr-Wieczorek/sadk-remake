using Godot;
using Sadk.Formats.Map;

namespace Sadk.Viewer.Map;

/// <summary>
/// The map viewer's *Place* tab: buildings and settlers put on the map by hand (Placement), to see how they sit in it.
/// A headquarters at every start position with settlers around it, or one building or settler per click.
/// <para>
/// Arguments for unattended checks: <c>--hq=&lt;settlers per headquarters&gt;</c> (place them after the map loaded),
/// <c>--focus=hq&lt;k&gt;</c> (centre on start position k), <c>--focus=settler</c> (on the first settler placed),
/// <c>--place=&lt;building type or character name&gt;</c> with <c>--click=&lt;px&gt;,&lt;py&gt;</c> (a left click there before the shot),
/// <c>--owner=&lt;0..7&gt;</c>, <c>--tribe=&lt;Bavarian|Egyptian|Scots&gt;</c> (the headquarters' tribe).
/// </para>
/// </summary>
public partial class MapViewer
{
    Placement? placement;
    OptionButton clickPlaces = null!, buildingChoice = null!, settlerChoice = null!, ownerChoice = null!, hqTribe = null!;
    static readonly string[] Tribes = { "Bavarian", "Egyptian", "Scots" };      // tribes.lua
    SpinBox settlersPerHq = null!;
    Label placedLabel = null!;
    Vector2 pressAt;
    bool pressed;

    void BuildPlaceTab(VBoxContainer tab)
    {
        var hq = new Button { Text = "Headquarters at the start positions" };
        hq.Pressed += () => { if (placement is not null) { placement.HeadquartersAtStarts((int)settlersPerHq.Value, HqTribe()); Placed(); } };
        tab.AddChild(hq);
        // the maps' slot tribes are defaults the pre-game room lets the players change
        hqTribe = Option(tab, "Tribe", new[] { "As the map's slots" }.Concat(Tribes).ToArray());
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = "Settlers around each", CustomMinimumSize = new Vector2(150, 0) });
        settlersPerHq = new SpinBox { MinValue = 0, MaxValue = 60, Value = 12, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(settlersPerHq);
        tab.AddChild(row);

        clickPlaces = Option(tab, "Left click places", new[] { "Nothing", "Building", "Settler" });
        buildingChoice = Option(tab, "Building", Array.Empty<string>());
        settlerChoice = Option(tab, "Settler", Array.Empty<string>());
        ownerChoice = Option(tab, "Owner colour", Enumerable.Range(0, 8).Select(i => $"Player colour {i}").ToArray());

        var clear = new Button { Text = "Remove everything placed" };
        clear.Pressed += () => { placement?.Clear(); Placed(); };
        tab.AddChild(clear);
        placedLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.6f) };
        tab.AddChild(placedLabel);
        tab.AddChild(new Label
        {
            Text = "Buildings stand at the centre vertex of their cell, turned by -30 degrees, with their ground decal laid on the "
                 + "terrain; settlers play Stand and switch their levels of detail at 30, 40 and 60 units.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.6f),
        });
    }

    static OptionButton Option(Container into, string text, string[] items)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(150, 0) });
        var o = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var it in items) o.AddItem(it);
        row.AddChild(o);
        into.AddChild(row);
        return o;
    }

    /// <summary>
    /// The building types and characters to choose from, once the settings are read.
    /// </summary>
    void FillPlaceChoices()
    {
        if (settings is null) return;
        foreach (var name in settings.Buildings.Keys.Order(StringComparer.OrdinalIgnoreCase)) buildingChoice.AddItem(name);
        var log = new List<string>();
        Subjects.Load(settings, log);
        if (Subjects.Colours is { } c)
            foreach (var d in c.Characters) settlerChoice.AddItem(d.Name);
    }

    /// <summary>
    /// A new map: a new placement below its world.
    /// </summary>
    void PlacementForMap()
    {
        placement = null;
        if (geo is null || world is null || settings is null || props is null || App.Install is null) return;
        placement = new Placement(geo, settings, props, App.Install);
        world.AddChild(placement.Root);
        if (App.Args.TryGetValue("tribe", out var tr))
            hqTribe.Selected = Array.FindIndex(Tribes, t => string.Equals(t, tr, StringComparison.OrdinalIgnoreCase)) + 1;
        if (App.Args.TryGetValue("hq", out var n) && int.TryParse(n, out int count))
        {
            settlersPerHq.Value = count;
            placement.HeadquartersAtStarts(count, HqTribe());
        }
        if (App.Args.TryGetValue("place", out var what)) SelectToPlace(what);
        if (App.Args.TryGetValue("owner", out var o) && int.TryParse(o, out int oi)) ownerChoice.Selected = Math.Clamp(oi, 0, 7);
        Placed();
    }

    string? HqTribe() => hqTribe.Selected > 0 ? Tribes[hqTribe.Selected - 1] : null;

    /// <summary>
    /// Chooses a building type or a character by name for the left click.
    /// </summary>
    void SelectToPlace(string name)
    {
        for (int i = 0; i < buildingChoice.ItemCount; i++)
            if (string.Equals(buildingChoice.GetItemText(i), name, StringComparison.OrdinalIgnoreCase)) { buildingChoice.Selected = i; clickPlaces.Selected = 1; return; }
        for (int i = 0; i < settlerChoice.ItemCount; i++)
            if (string.Equals(settlerChoice.GetItemText(i), name, StringComparison.OrdinalIgnoreCase)) { settlerChoice.Selected = i; clickPlaces.Selected = 2; return; }
        placement?.Log.Add($"--place: no building type or character {name}");
    }

    /// <summary>
    /// A left click at a screen position, through the viewport's input as a real one.
    /// </summary>
    void ClickAt(Vector2 at)
    {
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at,
                ButtonMask = down ? MouseButtonMask.Left : 0,
            });
    }

    void Placed()
    {
        if (placement is null) return;
        SetLayers(placement.Root, LayerObjects);
        placedLabel.Text = $"{placement.Buildings} buildings, {placement.Settlers} settlers placed"
            + (placement.Log.Count > 0 ? "\n" + string.Join("\n", placement.Log.Distinct().TakeLast(12)) : "");
    }

    /// <summary>
    /// <c>--focus=hq&lt;k&gt;</c>: the start position k; <c>--focus=settler</c>: the first settler placed.
    /// </summary>
    Vector3? FocusStart(string focus)
    {
        if (focus == "settler") return placement?.FirstSettler;
        if (geo is null || !focus.StartsWith("hq") || !int.TryParse(focus[2..], out int k)) return null;
        var starts = geo.Map.Info.StartPositions;
        return k >= 0 && k < starts.Count ? geo.CellCenter(starts[k]) : null;
    }

    /// <summary>
    /// Left button: a press and release without dragging places what the tab names at the cell under the mouse.
    /// </summary>
    bool PlaceClick(InputEventMouseButton mb)
    {
        if (mb.ButtonIndex != MouseButton.Left) return false;
        if (mb.Pressed) { pressAt = mb.Position; pressed = true; return false; }
        if (!pressed) return false;
        pressed = false;
        if (placement is null || clickPlaces.Selected <= 0 || mb.Position.DistanceTo(pressAt) > 4) return false;
        if (CellUnder(mb.Position) is not { } cell || settings is null) return false;
        if (clickPlaces.Selected == 1 && buildingChoice.Selected >= 0
            && settings.Buildings.TryGetValue(buildingChoice.GetItemText(buildingChoice.Selected), out var b))
            placement.PlaceBuilding(b, cell);
        else if (clickPlaces.Selected == 2 && settlerChoice.Selected >= 0 && Subjects.Colours is { } c)
            placement.PlaceSettler(c.Characters[settlerChoice.Selected], cell, ownerChoice.Selected);
        Placed();
        return true;
    }
}
