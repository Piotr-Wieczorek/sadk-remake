using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Village;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// Buildings (docs/remake/map-editor.md §4.2, §6): the chosen player's, whose tribe decides the list
/// (<see cref="MapEditing.BuildingTypes"/>: what the tribe's players build, and the headquarters). Add is the original's Buildings
/// tool (<c>HandleToolClick</c> S 00604dd0 mode 6): where it may stand (<see cref="MapEditing.CheckBuilding"/>) the game's own
/// building, complete, with its levelled ground, its flag and its player's land; its right button takes the building on the cell
/// away. Only the Remake format holds them (<see cref="MapBuildings"/>); a match on the map starts with them.
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class BuildingSection() : ObjectSection(SectionId, "!core.mapeditor.objects.buildings", 900)
{
    public const string SectionId = "core.mapeditor.objects.buildings";

    // the edit a building was placed in: the button still held says nothing about the cells beside it
    EditRecord? placedIn;

    public override bool HasPlayer => true;
    public override bool OnePerClick => true;
    public override bool RemakeOnly => true;

    public override IEnumerable<ObjectEntry> Entries(EditorContext c)
    {
        if (c.Edit.TribeOf(c.Objects.Player) is { } tribe)
            return MapEditing.BuildingTypes(tribe, c.Edit.Map.PlacementClasses).Select(t => EntryOf(t, null)).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase);
        return [new ObjectEntry(Id, "", string.Format(Locale.Fetch("!core.mapeditor.placed.notribe"), c.Objects.Player + 1)) { Counted = false }];
    }

    ObjectEntry EntryOf(Sadk.Engine.Registry.RegistryEntry type, int? player) =>
        new(Id, type.Key, NameOf(type), type) { Player = player };

    /// <summary>
    /// Any building type of the registry, the chosen player's tribe's or not.
    /// </summary>
    public override ObjectEntry? Find(EditorContext c, string id) =>
        c.Registry.TryGet(BaseKinds.Building, id, out var type) ? EntryOf(type, null) : id.Length == 0 ? Entries(c).FirstOrDefault(e => e.Id == id) : null;

    /// <summary>
    /// A building type's name in the player's language (the game's text of its <c>bp_setName</c>).
    /// </summary>
    internal static string NameOf(Sadk.Engine.Registry.RegistryEntry type) =>
        type.Definition is BuildingDef { Name.Length: > 0 } d ? Locale.Fetch(d.Name) : type.Key;

    /// <summary>
    /// The player's own type of the same name when the entry is another tribe's (<see cref="MapEditing.BuildingTypeFor"/>).
    /// </summary>
    public override ObjectEntry? ForPlayer(EditorContext c, ObjectEntry entry) =>
        c.Edit.TribeOf(c.Objects.Player) is { } tribe && entry.Entry is { } type
            ? MapEditing.BuildingTypeFor(tribe, type, c.Edit.Map.PlacementClasses) is { } own ? EntryOf(own, null) : null
            : Entries(c).FirstOrDefault();

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        int player = c.Objects.Player;
        if (!OnlyRemake(c)) return false;
        if (entry.Entry is not { } type)
        {
            c.Say(entry.Name);
            return false;
        }
        var old = replace && c.Edit.BuildingAt(at.Cell) is { Type: not null } there && (there.Type != type || there.Owner != player) ? there : null;
        if (old is not null) c.Edit.Remove(old.Id);
        var check = c.Edit.CheckBuilding(type, player, at.Cell);
        if (check == BuildingCheck.Ok && c.Edit.AddBuilding(type, player, at.Cell).IsValid)
        {
            placedIn = c.Edit.Open;
            return true;
        }
        // the new one does not fit: the old one stays
        if (old is not null) c.Edit.PutBuilding(old.Type!, old.Owner, old.Cell);
        if (placedIn is null || placedIn != c.Edit.Open) c.Say(Why(check, type, player));
        return false;
    }

    /// <summary>
    /// Whether the open map's format holds what only the Remake format does (<see cref="ObjectSection.RemakeOnly"/>), and the status
    /// bar's word when it does not.
    /// </summary>
    internal static bool OnlyRemake(EditorContext c)
    {
        if (c.Session.Format == MapFormat.Remake) return true;
        c.Say("!core.mapeditor.remakeonly");
        return false;
    }

    /// <summary>
    /// Why a building cannot stand there, for the status bar.
    /// </summary>
    internal static string Why(BuildingCheck check, Sadk.Engine.Registry.RegistryEntry type, int player) =>
        string.Format(Locale.Fetch($"!core.mapeditor.placed.building.{check.ToString().ToLowerInvariant()}"), NameOf(type), player + 1);

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only)
    {
        int n = 0;
        foreach (var b in c.Edit.Buildings.Where(b => b.FootprintCells.Any(area.Contains)).ToList())
            if (b.Type is { } type && only?.Invoke(type.Key) != false && c.Edit.Remove(b.Id)) n++;
        return n;
    }

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) =>
        c.Edit.BuildingAt(at.Cell) is { Type: { } type } b ? EntryOf(type, b.Owner) : null;

    public override Texture2D? Picture(EditorContext c, ObjectEntry entry) => ObjectIcons.Building(c, entry.Entry);

    public override (IReadOnlyList<MapPos> Cells, bool Fits)? Outline(EditorContext c, ObjectEntry entry, ObjectPlace at) =>
        entry.Entry is { Definition: BuildingDef d } type
            ? (c.Edit.Map.PlacementClasses.Footprint(at.Cell, d.Size).Append(HexGrid.Step(at.Cell, 1)).ToList(), c.Edit.CheckBuilding(type, c.Objects.Player, at.Cell) == BuildingCheck.Ok)
            : null;
}
