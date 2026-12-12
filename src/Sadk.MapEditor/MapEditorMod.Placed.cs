using Core.MapEditor.Objects;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// The objects only the Remake format holds (docs/remake/map-editor.md §4.2, §6): Buildings, Ships and Chests in the object list,
/// and what a script flow or a mod needs to place objects without the mouse.
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadPlaced(List<IDisposable> registrations)
    {
        registrations.Add(ObjectParts.Sections.Register(new BuildingSection()));
        registrations.Add(ObjectParts.Sections.Register(new ShipSection()));
        registrations.Add(ObjectParts.Sections.Register(new ChestSection()));
        registrations.Add(PlacedChecks.Register());
    }

    /// <summary>
    /// <c>core.mapeditor.objects.place {section, entry, x, y, player?}</c>: an entry of the object list placed at a cell, as a click
    /// of Add does, one undo step; with <c>player</c> (1, 2, …) that player's. The entry stays chosen.
    /// </summary>
    [Handler("core.mapeditor.objects.place")]
    void PlaceObject(ObjectPlaceParams p)
    {
        if (View?.Context is not { } c || c.Edit.Open is not null || ObjectParts.Sections.Get(p.Section) is not { Unavailable: null } section) return;
        if (p.Player is { } player) c.Objects.Player = player - 1;
        if (section.Find(c, p.Entry) is not { } entry) return;
        c.Objects.Choose(section, entry);
        c.BeginEdit("!core.mapeditor.mode.add");
        section.Place(c, entry, ObjectPlace.OfCell(new MapPos(p.X, p.Y)), c.Objects.Replace);
        c.EndEdit();
    }

    /// <summary>
    /// <c>core.mapeditor.starts.tribe {player, tribe}</c>: the tribe of a player (1, 2, …) on the open map by the registry's key, as
    /// Start positions sets it, one undo step; refused while the player has buildings on the map.
    /// </summary>
    [Handler("core.mapeditor.starts.tribe")]
    void SetTribe(PlayerTribeParams p)
    {
        if (View?.Context is not { } c || c.Edit.Open is not null || !c.Registry.TryGet(BaseKinds.Tribe, p.Tribe, out var tribe)) return;
        c.BeginEdit("!core.mapeditor.starts.tribe");
        c.Edit.SetPlayerTribe(p.Player - 1, tribe.Id);
        c.EndEdit();
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.objects.place</c>: a section's and an entry's id, the cell, the player (1, 2, …).
/// </summary>
public sealed record ObjectPlaceParams(string Section, string Entry, int X, int Y, int? Player = null);

/// <summary>
/// The parameters of <c>core.mapeditor.starts.tribe</c>: the player (1, 2, …) and the tribe's key.
/// </summary>
public sealed record PlayerTribeParams(int Player, string Tribe);
