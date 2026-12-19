using Core.Game.Entities;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Objects;

/// <summary>
/// An entry of the object list (docs/remake/map-editor.md §4.2): what a section places, by the id the section knows it by (a
/// registry entry's key), its name in the list (the original's display name), the registry entry when it is one, and the biomes
/// it belongs to (<see cref="ObjectData.BiomesOf"/>; empty for a section without biomes).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record ObjectEntry(string Section, string Id, string Name, RegistryEntry? Entry = null)
{
    /// <summary>
    /// The biomes the entry belongs to (ids of <see cref="ObjectData.Biomes"/>).
    /// </summary>
    public IReadOnlySet<string> Biomes { get; init; } = new HashSet<string>();

    /// <summary>
    /// Whether the entry counts in its section's number (false for an entry that makes a new object of the section, such as
    /// "New named point").
    /// </summary>
    public bool Counted { get; init; } = true;

    /// <summary>
    /// Whether the entry is offered only for a map in the Remake format (an entry that makes a texture or sound of the map's own,
    /// map-editor.md §4.4): greyed out for one in the Original format, as a section's <see cref="ObjectSection.RemakeOnly"/>.
    /// </summary>
    public bool RemakeOnly { get; init; }

    /// <summary>
    /// The player slot of the object an entry was taken from (<see cref="ObjectSection.At"/>), whose player the choice then is;
    /// null for an entry of the list.
    /// </summary>
    public int? Player { get; init; }

    /// <summary>
    /// How much is in the chest an entry was taken from (<see cref="ObjectSection.At"/>), which is the choice's then
    /// (<see cref="ObjectChoice.ChestAmount"/>); null for an entry of the list.
    /// </summary>
    public int? Amount { get; init; }
}

/// <summary>
/// A place a section's object goes to: the cell (the logical grid) and the vertex (the detailed grid). A section on cells
/// places at the cell (its vertex is the cell's sample vertex); a section on vertices at the vertex (its cell is the nearest).
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct ObjectPlace(MapPos Cell, FinePos Vertex)
{
    public static ObjectPlace OfCell(MapPos cell) => new(cell, cell.SampleVertex);
}

/// <summary>
/// The places a removal reaches. A cell area (the selection, a fill) takes every object whose cell is among its cells. A vertex
/// area (<see cref="OfVertices"/>: the removing tools' disc on the detailed grid, where Add places a section on vertices) takes
/// an object on vertices (a doodad that does not block) whose vertex is among its vertices, and an object on cells whose cell is
/// the nearest cell of one of them (<see cref="Cells"/>), so a small disc takes one doodad, not every doodad of its cell.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ObjectArea
{
    public ObjectArea(IEnumerable<MapPos> cells)
    {
        foreach (var c in cells)
            if (Cells.Add(c)) Bounds = Bounds.Include(c.X, c.Y);
    }

    ObjectArea(HashSet<FinePos> vertices, IEnumerable<MapPos> cells) : this(cells) => Vertices = vertices;

    /// <summary>
    /// The area of vertices of a map of <paramref name="width"/> × <paramref name="height"/> cells; its cells are the vertices'
    /// nearest cells (<see cref="HexGrid.NearestCell"/>).
    /// </summary>
    public static ObjectArea OfVertices(IEnumerable<FinePos> vertices, int width, int height)
    {
        var set = vertices.ToHashSet();
        return new ObjectArea(set, set.Select(v => HexGrid.NearestCell(v, width, height)));
    }

    public HashSet<MapPos> Cells { get; } = new();

    /// <summary>
    /// The vertices of a vertex area; null for a cell area.
    /// </summary>
    public HashSet<FinePos>? Vertices { get; }

    /// <summary>
    /// The rectangle around the cells (for one area query per kind).
    /// </summary>
    public GridRect Bounds { get; } = GridRect.Empty;

    public bool Contains(MapPos c) => Cells.Contains(c);

    /// <summary>
    /// Whether an object is in the area: by its vertex when it stands on vertices (<paramref name="onVertices"/>) and the area is
    /// one of vertices, else by its cell.
    /// </summary>
    public bool Contains(MapPos cell, FinePos vertex, bool onVertices) =>
        onVertices && Vertices is { } v ? v.Contains(vertex) : Cells.Contains(cell);
}

/// <summary>
/// A section of the object list (docs/remake/map-editor.md §4.2: Deposits, Resources, Textures, …): its entries, and how the modes
/// place, find and take away its objects (Add, Remove, Brushes, Fill; §4.3). Every placement goes through the open edit
/// (<see cref="EditorContext.Edit"/>), so it is undone exactly, and through the game's own placement rules, so a map the editor
/// accepts is one the game runs. The sections are an open registry (<see cref="ObjectParts.Sections"/>): a mod adds one for its
/// own kind of object.
/// <code><![CDATA[
/// ctx.Own(to.Register(ObjectParts.Sections, new BeaconSection()));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public abstract class ObjectSection : IEditorEntry
{
    protected ObjectSection(string id, string text, int order)
    {
        Id = id;
        Text = text;
        Order = order;
    }

    public string Id { get; }

    /// <summary>
    /// The section's heading (a text key).
    /// </summary>
    public string Text { get; }

    public int Order { get; }

    /// <summary>
    /// Whether its objects lie on the detailed grid (vertices: non-blocking doodads) rather than on cells.
    /// </summary>
    public virtual bool OnVertices => false;

    /// <summary>
    /// Whether the biome drop-down narrows the section (textures and objects of a landscape); the others always show.
    /// </summary>
    public virtual bool HasBiomes => false;

    /// <summary>
    /// Whether its objects belong to a player (the drop-down of the player, map-editor.md §4.2: Buildings, Ships).
    /// </summary>
    public virtual bool HasPlayer => false;

    /// <summary>
    /// Whether a click places one object at the cursor's cell whatever the radius and the probability (named points: one place,
    /// one name); Fill does not place such entries.
    /// </summary>
    public virtual bool OnePerClick => false;

    /// <summary>
    /// Whether Remove takes its objects away (not for textures, which are only replaced, or ground resources).
    /// </summary>
    public virtual bool IsObject => true;

    /// <summary>
    /// Whether only the Remake format holds its objects (a section of the map beside the <c>.s2m</c>, map-editor.md §6, §6.4:
    /// buildings, ships, chests, a mod's own kind).
    /// </summary>
    public virtual bool RemakeOnly => false;

    /// <summary>
    /// Whether Add's Shift + press takes what the section has under the cursor (<see cref="ObjectTools.Pick"/>): not for ground
    /// resources, which lie unseen under what the user points at (the maintainer's tester, 2026-12-11).
    /// </summary>
    public virtual bool Pickable => true;

    /// <summary>
    /// Why its entries cannot be placed yet (a text key), or null: the entries are listed and shown disabled.
    /// </summary>
    public virtual string? Unavailable => null;

    /// <summary>
    /// The entries, in the section's order.
    /// </summary>
    public abstract IEnumerable<ObjectEntry> Entries(EditorContext c);

    /// <summary>
    /// Places an entry at a place inside the open edit when the game's rule allows it; with <paramref name="replace"/> an object
    /// of the section already there is taken away first (map-editor.md §4.3, Add: allow replacements). False when nothing was
    /// placed.
    /// </summary>
    public abstract bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace);

    /// <summary>
    /// Takes the section's objects in the area away inside the open edit: all, or those whose entry id <paramref name="only"/>
    /// accepts. Returns how many went.
    /// </summary>
    public virtual int Take(EditorContext c, ObjectArea area, Predicate<string>? only) => 0;

    /// <summary>
    /// The entry of the section's object at a place (Add's Shift + press), or null.
    /// </summary>
    public virtual ObjectEntry? At(EditorContext c, ObjectPlace at) => null;

    /// <summary>
    /// The entry's picture in the list, or null (<see cref="ObjectPictures"/>); asked when its section is opened in the list. By
    /// default a registry entry's object drawn by the game's renderer (<see cref="ObjectPictures.Model"/>).
    /// </summary>
    public virtual Texture2D? Picture(EditorContext c, ObjectEntry entry) => entry.Entry is { } e ? c.Pictures.Model(e) : null;

    /// <summary>
    /// Small pictures shown after the entry's name in the list, each with its tooltip (a text key), none at first; asked with
    /// <see cref="Picture"/>. The textures show what can be built on them (<see cref="ObjectPictures.ConstructionIcon"/>).
    /// </summary>
    public virtual IEnumerable<(Texture2D Icon, string Tip)> Badges(EditorContext c, ObjectEntry entry) => [];

    /// <summary>
    /// The entry was clicked in the list (the Ambient Sounds section plays the sound, <see cref="SoundPreview"/>).
    /// </summary>
    public virtual void Preview(EditorContext c, ObjectEntry entry) { }

    /// <summary>
    /// The section's own options in the panels of Add and Fill while one of its entries is chosen (<see cref="OptionRows"/>), or
    /// null: the ground resources' amount.
    /// </summary>
    public virtual Control? Options(EditorContext c) => null;

    /// <summary>
    /// What the chosen entry becomes when another player is chosen (<see cref="ObjectChoice.Player"/>; <see cref="HasPlayer"/>): the
    /// entry itself at first; a section whose entries depend on the player gives that player's, or null for none.
    /// </summary>
    public virtual ObjectEntry? ForPlayer(EditorContext c, ObjectEntry entry) => entry;

    /// <summary>
    /// The cells an entry of one object per click (<see cref="OnePerClick"/>) takes at a place and whether it may stand there, for
    /// Add's cursor (in the mode's colour or red); null at first: the cursor's cell.
    /// </summary>
    public virtual (IReadOnlyList<MapPos> Cells, bool Fits)? Outline(EditorContext c, ObjectEntry entry, ObjectPlace at) => null;

    /// <summary>
    /// The entry of an id, or null.
    /// </summary>
    public virtual ObjectEntry? Find(EditorContext c, string id) => Entries(c).FirstOrDefault(e => e.Id == id);
}

/// <summary>
/// The object list's parts (docs/remake/map-editor.md §4.2): its sections, an open registry like <see cref="MapEditorParts"/>.
/// </summary>
[ModApi(Since = "0.3")]
public static class ObjectParts
{
    /// <summary>
    /// The sections of the object list, in their order.
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<ObjectSection> Sections = EditorEntries.Key<ObjectSection>("core.mapeditor.objectSections");
}

/// <summary>
/// What the object list has chosen (docs/remake/map-editor.md §4.2): the section and the entry that Add and Fill place, the player
/// of Buildings and Ships, the biome the list shows, and Add's option "allow replacements". Choosing an entry sets
/// <see cref="EditorPick.Entry"/> as well.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ObjectChoice
{
    readonly EditorPick pick;

    internal ObjectChoice(EditorPick pick) => this.pick = pick;

    public ObjectSection? Section { get; private set; }
    public ObjectEntry? Entry { get; private set; }

    /// <summary>
    /// How much of its good a new chest holds; at first 10, the original's (S 00604dd0 mode 19).
    /// </summary>
    public int ChestAmount { get; set => field = Math.Max(1, value); } = 10;

    /// <summary>
    /// The player whose buildings and ships are placed (0-based).
    /// </summary>
    public int Player
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// The biome the object list and the brush list show, or null for all (<see cref="BiomeChanged"/>).
    /// </summary>
    public string? Biome
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            BiomeChanged?.Invoke();
        }
    }

    /// <summary>
    /// The biome changed (the Objects tab's, the Brushes tab's or the brush editor's choice), so every list shows the new one.
    /// </summary>
    public event Action? BiomeChanged;

    /// <summary>
    /// Add's option: an object already on the place is replaced (without it the place is skipped).
    /// </summary>
    public bool Replace { get; set; }

    /// <summary>
    /// How much of a ground resource a cell gets, 1 to the most a cell holds, at first the most (<see cref="GroundResources.Cap"/>).
    /// </summary>
    public int Amount { get; set => field = Math.Clamp(value, 1, GroundResources.Cap); } = GroundResources.Cap;

    /// <summary>
    /// The choice changed.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Chooses an entry of a section (null: none).
    /// </summary>
    public void Choose(ObjectSection? section, ObjectEntry? entry)
    {
        if (entry?.Player is { } player) Player = player;
        if (entry?.Amount is { } amount) ChestAmount = amount;
        entry = entry is null ? null : entry with { Player = null, Amount = null };
        if (section == Section && entry == Entry) return;
        Section = section;
        Entry = entry;
        pick.Entry = entry?.Entry;
        Changed?.Invoke();
    }
}
