using Godot;
using Sadk.Engine.Text;

namespace Core.MapEditor.Shaping;

/// <remarks>
/// The row that says whose the copied buildings and ships are (<see cref="PasteOptions.Owner"/>), shown while the copy holds some.
/// </remarks>
public sealed partial class PasteOptionsPanel
{
    HBoxContainer? ownerRow;
    OptionButton? owner;

    HBoxContainer BuildOwner()
    {
        ownerRow = new HBoxContainer();
        ownerRow.AddChild(new Label { Text = "!core.mapeditor.placed.owner", TooltipText = "!core.mapeditor.placed.owner.tip",
            MouseFilter = Control.MouseFilterEnum.Pass, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        // as narrow as the panel, whatever its items' texts need
        owner = new OptionButton { FocusMode = Control.FocusModeEnum.None, FitToLongestItem = false, ClipText = true,
            CustomMinimumSize = new Vector2(110, 0) };
        owner.ItemSelected += i =>
        {
            if (filling) return;
            options().Owner = i switch { 0 => null, 1 => PasteOptions.NearestStart, _ => (int)i - 2 };
            changed();
        };
        ownerRow.AddChild(owner);
        return ownerRow;
    }

    void FillOwner(PasteOptions o)
    {
        if (owner is null || ownerRow is null) return;
        ownerRow.Visible = shown?.Parts.Exists(p => p.Objects.Exists(o => o.Slot >= 0)) == true;
        int players = Context?.Edit.StartPositions.Count ?? 0;
        if (owner.ItemCount != players + 2)
        {
            owner.Clear();
            owner.AddItem(Locale.Fetch("!core.mapeditor.placed.owner.same"));
            owner.AddItem(Locale.Fetch("!core.mapeditor.placed.owner.nearest"));
            for (int i = 0; i < players; i++) owner.AddItem(string.Format(Locale.Fetch("!core.mapeditor.objects.playern"), i + 1));
        }
        owner.Select(o.Owner switch { null => 0, PasteOptions.NearestStart => 1, { } slot => slot + 2 < owner.ItemCount ? slot + 2 : 0 });
    }
}
