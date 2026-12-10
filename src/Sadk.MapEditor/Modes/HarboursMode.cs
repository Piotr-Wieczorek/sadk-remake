using Core.Game.Editing;
using Core.MapEditor.Shaping;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Harbours (P; docs/remake/map-editor.md §4.3): places the map's harbours as the original editor's Harbors tool does
/// (<c>nMenu::Debug::HandleToolClick</c> S 00604dd0, mode 14).
/// <list type="bullet">
/// <item>Left click places a harbour by its flag's cell when the original's harbour rules let it stand there
/// (<see cref="MapEditing.CheckHarbour"/>, map-format.md §6.4 H1–H6, with the original editor's two wrong-cell reads fixed):
/// <c>HarborList::Create</c> S 005b67a0 with its exits and docks on the water side. The cursor shows the harbour, its exits and
/// its docks, red where it may not stand; the status bar says why.</item>
/// <item>Right click removes the harbour under the cursor (its cell, an exit or a dock), with its routes and so its buoys
/// (<c>HarborList::EraseByUnique</c> S 005b6620).</item>
/// <item>The facing (the harbour's property, the direction of its exits) turns towards the closest deep water
/// (<see cref="MapEditing.HarbourFacing"/>, the remake's own: the original's editor takes the facing chosen in its list), or is
/// chosen by hand in the tool panel.</item>
/// </list>
/// </summary>
public sealed class HarboursMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.harbours";

    RegistryEntry? manual;   // the facing chosen by hand; null: towards the closest deep water

    public HarboursMode(EditorContext context) : base(context) { }

    public override string Help => "!core.mapeditor.harbours.help";

    public override Control? Options()
    {
        var box = new VBoxContainer();
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = "!core.mapeditor.harbours.facing", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        var facing = new OptionButton();
        facing.AddItem(Locale.Fetch("!core.mapeditor.harbours.automatic"), 0);
        var facings = Context.Edit.HarbourFacings;
        for (int i = 0; i < facings.Count; i++) facing.AddItem(facings[i].As<HarbourDef>().Name, i + 1);
        facing.Select(manual is null ? 0 : facings.ToList().IndexOf(manual) + 1);
        facing.ItemSelected += i =>
        {
            manual = i == 0 ? null : facings[(int)i - 1];
            RedrawCursor();
        };
        row.AddChild(facing);
        box.AddChild(row);
        return box;
    }

    // the facing for a cell and whether a harbour of it may stand there
    (RegistryEntry? Type, HarbourCheck Check) At(MapPos cell)
    {
        Context.Shaping.EnsureContinents(Context.Map);
        var type = manual ?? Context.Edit.HarbourFacing(cell);
        if (type is not null) return (type, Context.Edit.CheckHarbour(type, cell));
        // no facing may stand there: the reason of the first one
        var facings = Context.Edit.HarbourFacings;
        return (null, facings.Count == 0 ? HarbourCheck.NoWayOut : Context.Edit.CheckHarbour(facings[0], cell));
    }

    protected override MeshInstance3D? MakeCursor(EditorPoint at)
    {
        var (type, check) = At(at.Cell);
        bool ok = check == HarbourCheck.Ok;
        var cells = type is null
            ? [(at.Cell, NavyMarks.Invalid with { A = 0.6f })]
            : NavyMarks.Of(type.As<HarbourDef>(), at.Cell, ok, 0.6f).ToList();
        return GroundMarks.CellHexagons(Context, cells.Where(c => Context.Map.InMap(c.Item1)), 0.9f, onTop: true);
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        if (at is not { } p) return false;
        if (b.ButtonIndex == MouseButton.Right)
        {
            if (Context.Edit.HarbourAt(p.Cell) is { } h)
            {
                BeginStroke("!core.mapeditor.harbours.remove");
                Context.Edit.RemoveHarbour(h.Id);
                EndStroke();
                RedrawCursor();
            }
            return true;
        }
        var (type, check) = At(p.Cell);
        if (type is null || check != HarbourCheck.Ok)
        {
            Context.Say($"!core.mapeditor.harbours.check.{check.ToString().ToLowerInvariant()}");
            return true;
        }
        BeginStroke("!core.mapeditor.harbours.add");
        Context.Edit.AddHarbour(type, p.Cell);
        EndStroke();
        RedrawCursor();
        return true;
    }
}
