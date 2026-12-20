using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor.Objects;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// What the editor knows of a section of the map (docs/remake/map-editor.md §6, §6.4) whose content is no object of the object list:
/// its id (the section's), how many things it holds in the edited world, and what becomes of them when the map is set to the
/// Original format, which has no place for it: the line the dialog shows for it, and how they are taken off the map. The objects of
/// an <see cref="ObjectSection"/> need no entry here: its <see cref="ObjectSection.RemakeOnly"/> and <see cref="ObjectSection.Take"/> say
/// the same. A section with neither is listed by its id and left to its mod. An open registry: a mod adds its own section's.
/// <code><![CDATA[
/// ctx.Own(to.Register(MapSectionParts.Registry, new MapSectionPart("mymod.weather", 900, "!mymod.weather.dropped", e => Days(e).Count)
/// {
///     Drop = e => ClearDays(e),
/// }));
/// ]]></code>
/// </summary>
/// <param name="Id">the map section's id (<see cref="MapSectionType.Id"/>)</param>
/// <param name="Order">its place in the list</param>
/// <param name="Text">the line in File, Set map format (a text key; <c>{0}</c> the count): what it is and what becomes of it</param>
/// <param name="Count">how many things of it the edited world has</param>
[ModApi(Since = "0.3")]
public sealed record MapSectionPart(string Id, int Order, string Text, Func<MapEditing, int> Count) : IEditorEntry
{
    /// <summary>
    /// Takes what the section holds off the map, inside the open edit; null when it stays on an Original map because the editor
    /// keeps it in its own file there (the named points).
    /// </summary>
    public Action<MapEditing>? Drop { get; init; }
}

/// <summary>
/// A part of the open map that the Original format does not hold, as File, Set map format lists it: the line (a text key), how many
/// things it is, its name (the object list's heading, or the section's id) and the mod that owns it.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record SectionUse(string Text, int Count, string Name, string Owner);

/// <summary>
/// The sections of a map and the Original format (docs/remake/map-editor.md §6.4): what the open map's sections hold
/// (<see cref="Survey"/>) and taking it off the map (<see cref="Drop"/>), both over every section there is: the object list's
/// (<see cref="ObjectSection.RemakeOnly"/>), the registered ones (<see cref="Registry"/>), and those of mods that are not loaded
/// (<see cref="World.KeptSections"/>).
/// </summary>
[ModApi(Since = "0.3")]
public static class MapSectionParts
{
    /// <summary>
    /// What the editor knows of the sections that hold no objects of the object list.
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<MapSectionPart> Registry = EditorEntries.Key<MapSectionPart>("core.mapeditor.sectionParts");

    /// <summary>
    /// The lines of the parts nobody registered: an object section's, a loaded mod's, one of a mod that is not loaded, one newer
    /// than its mod.
    /// </summary>
    public const string ObjectsText = "!core.mapeditor.sections.objects", OtherText = "!core.mapeditor.sections.other",
        KeptText = "!core.mapeditor.sections.kept", NewerText = "!core.mapeditor.sections.newer";

    /// <summary>
    /// core.mapeditor's own entries, which it registers when it loads: core.game's sections.
    /// </summary>
    public static IReadOnlyList<MapSectionPart> Own { get; } =
    [
        new(MapPoints.SectionId, 100, "!core.mapeditor.sections.points", e => e.Points.All.Count),
        new(FixedTribes.SectionId, 200, "!core.mapeditor.sections.tribes", e => e.Map.Info.FixedTribeSlots.Count)
        {
            Drop = e =>
            {
                foreach (int slot in e.Map.Info.FixedTribeSlots.ToList()) e.SetTribeFixed(slot, false);
            },
        },
        new(MapDirections.SectionId, 300, "!core.mapeditor.sections.directions", e => e.World.System<MapDirections>().Turned.Count())
        {
            Drop = e =>
            {
                foreach (var o in e.World.System<MapDirections>().Turned.ToList()) e.Turn(o.Id, null);
            },
        },
    ];

    /// <summary>
    /// What the open map's sections hold that the Original format does not: the object sections by how many objects they have
    /// (<see cref="ObjectSection.Count"/>; only when the map has sections no entry of <see cref="Registry"/> answers for), the
    /// registered ones, the others by their id (those the objects' sections leave once their objects are taken off), and those
    /// nobody reads. Between edits.
    /// </summary>
    public static IReadOnlyList<SectionUse> Survey(EditorContext c)
    {
        var edit = c.Edit;
        var uses = new List<SectionUse>();
        var kept = edit.World.KeptSections;
        var others = c.Snapshot.Sections.Where(s => Registry.Get(s.Id) is null && kept.All(k => k.Id != s.Id)).ToList();
        if (others.Count > 0)
        {
            foreach (var section in ObjectParts.Sections.All())
                if (section.RemakeOnly && section.Unavailable is null && section.Count(c) is > 0 and var n)
                    uses.Add(new SectionUse(ObjectsText, n, section.Text, ""));
            edit.Begin("!core.mapeditor.format.title");
            try
            {
                TakeObjects(c);
                var left = new S2mMap();
                edit.World.ExportSections(left);
                others.RemoveAll(s => left.Sections.Find(s.Id) is null);
            }
            finally { edit.Undo(edit.End()); }
        }
        foreach (var part in Registry.All())
            if (part.Count(edit) is > 0 and var n) uses.Add(new SectionUse(part.Text, n, part.Id, ""));
        uses.AddRange(others.Select(s => new SectionUse(OtherText, s.Root.Elements().Count(), s.Id, s.Owner)));
        uses.AddRange(kept.Select(s => new SectionUse(edit.World.SectionOwner(s.Id) is null ? KeptText : NewerText, s.Root.Elements().Count(), s.Id, s.Owner)));
        return uses;
    }

    /// <summary>
    /// Takes what the Original format does not hold off the map, inside the open edit: the objects of the Remake-only object sections,
    /// the registered sections' (<see cref="MapSectionPart.Drop"/>) and the sections nobody reads. Returns how many things went.
    /// </summary>
    public static int Drop(EditorContext c)
    {
        var edit = c.Edit;
        int n = TakeObjects(c).Sum(t => t.Count);
        foreach (var part in Registry.All())
            if (part.Drop is { } drop && part.Count(edit) is > 0 and var had)
            {
                drop(edit);
                n += had;
            }
        foreach (var s in edit.World.KeptSections.ToList())
            if (edit.DropKeptSection(s.Id)) n++;
        return n;
    }

    // every object of the Remake-only object sections off the map, by section
    static List<(ObjectSection Section, int Count)> TakeObjects(EditorContext c)
    {
        var taken = new List<(ObjectSection, int)>();
        ObjectArea? all = null;
        foreach (var section in ObjectParts.Sections.All())
        {
            if (!section.RemakeOnly || section.Unavailable is not null) continue;
            all ??= new ObjectArea(Cells(c.Map));
            if (section.Take(c, all, null) is > 0 and var n) taken.Add((section, n));
        }
        return taken;
    }

    static IEnumerable<MapPos> Cells(MapSystem map)
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++) yield return new MapPos(x, y);
    }
}
