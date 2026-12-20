using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Core.MapEditor.Resize;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// The kinds of a map's content (docs/remake/map-editor.md §6.4, docs/remake/mods.md §14.5): what a map's cells, vertices and
/// objects use of the registry, by kind. Every place that goes over a map's content by kind goes over this registry: the format
/// survey and its replacement (<see cref="RemakeOnly"/>), the mod uses of a map (<see cref="ModUses"/>), Check map's original
/// rules (<see cref="OriginalChecks.Entries"/>), the status bar's Objects field, Resize's carry-over and what its edge cuts off
/// (<see cref="Resize.MapResize"/>) and the DnG import (<see cref="Import.DngImport"/>). A mod whose map objects lie in a registry kind
/// of its own registers a kind for it:
/// <code><![CDATA[
/// ctx.Register(MapContentKinds.Registry, new MapContentKind("mymod.beacons", 900, "mymod.beacon", new EntityKind("mymod.beacon")));
/// ]]></code>
/// Of two kinds of one registry kind the later in the order stands (<see cref="All"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class MapContentKinds
{
    /// <summary>
    /// The registry of the kinds, in their order (<see cref="MapContentKind.Order"/>).
    /// </summary>
    public static readonly RegistryKey<MapContentKind> Registry = EditorEntries.Key<MapContentKind>("core.mapeditor.contentKinds");

    /// <summary>The ids of core.mapeditor's kinds.</summary>
    public const string Patterns = "core.mapeditor.content.patterns", Resources = "core.mapeditor.content.resources",
        Deposits = "core.mapeditor.content.deposits", Doodads = "core.mapeditor.content.doodads", Animals = "core.mapeditor.content.animals",
        Spawns = "core.mapeditor.content.spawns", Ambients = "core.mapeditor.content.ambients", Harbours = "core.mapeditor.content.harbours";

    /// <summary>
    /// The registered kinds in their order; of two of one registry kind the later one.
    /// </summary>
    public static IReadOnlyList<MapContentKind> All()
    {
        var all = Registry.All();
        return all.Where((k, i) => !all.Skip(i + 1).Any(o => o.RegistryKind == k.RegistryKind)).ToList();
    }

    /// <summary>
    /// The kind of a registry kind's entries, or null.
    /// </summary>
    public static MapContentKind? Of(string registryKind) => All().FirstOrDefault(k => k.RegistryKind == registryKind);

    /// <summary>
    /// core.mapeditor's kinds: the cells' patterns and ground resources, the deposits, doodads, animals, spawn points, ambient sounds
    /// and harbours, in the order the format survey lists them.
    /// </summary>
    public static IReadOnlyList<MapContentKind> Own { get; } =
    [
        new PatternContent(), new ResourceContent(), new DepositContent(), new DoodadContent(), new AnimalContent(), new SpawnContent(),
        new AmbientContent(), new HarbourContent(),
    ];
}

/// <summary>
/// One object of a kind as a map file stores it (<see cref="MapContentKind.Objects"/>): its type's property id, its cell (a doodad's:
/// the cell nearest its vertex), its vertex (a cell's object: the cell's sample vertex) and the file's record.
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct MapFileObject(int Type, MapPos Cell, FinePos Vertex, object? Source = null);

/// <summary>
/// A kind of a map's content (<see cref="MapContentKinds"/>): its id and order, the registry kind of its types, the entity kind its
/// objects are found under in the world (null: on the cells, not entities), and what the editor's tools do with it. The defaults
/// suit a kind of entities that no map file holds (a mod's, kept in a section of its own): the survey counts its objects, a
/// replacement takes an object away and puts the new one down through <see cref="Add"/>, and Resize and the import leave it to the
/// section that keeps it.
/// </summary>
/// <param name="id">the kind's id</param>
/// <param name="order">its place among the kinds</param>
/// <param name="registryKind">the registry kind of its types</param>
/// <param name="entities">the entity kind its objects are found under, or null</param>
[ModApi(Since = "0.4")]
public class MapContentKind(string id, int order, string registryKind, EntityKind? entities = null) : IEditorEntry
{
    /// <inheritdoc/>
    public string Id => id;

    /// <inheritdoc/>
    public int Order => order;

    /// <summary>
    /// The registry kind of the kind's types.
    /// </summary>
    public string RegistryKind => registryKind;

    /// <summary>
    /// The entity kind the kind's objects are found under in the world; null: they are not entities.
    /// </summary>
    public EntityKind? Entities => entities;

    /// <summary>
    /// The kind's short name in reports (the DnG import's counts): the last part of its id.
    /// </summary>
    public virtual string Name => Id[(Id.LastIndexOf('.') + 1)..];

    /// <summary>
    /// Whether a use of a mod's entry must be replaced by a base one before the map is set to Original (a texture: every cell has
    /// one) rather than removed.
    /// </summary>
    public virtual bool NeedsReplacement => false;

    /// <summary>
    /// Whether the objects are placed on the vertices (the doodads): Resize and the import put them down vertex by vertex, in an edit
    /// of their own after the objects of the cells.
    /// </summary>
    public virtual bool OnVertices => false;

    /// <summary>
    /// The kind's place in Resize's carry-over and the import, among the kinds of the cells or of the vertices.
    /// </summary>
    public virtual int CarryOrder => Order;

    /// <summary>
    /// Whether the DnG import carries the map file's objects of the kind (<see cref="Put"/>).
    /// </summary>
    public virtual bool Imported => false;

    /// <summary>
    /// Whether Resize carries the kind's objects (<see cref="Carry"/>) and counts those its edge cuts off; false for what it carries
    /// by rules of its own: the cells' patterns and ground resources, the harbours with their routes.
    /// </summary>
    public virtual bool Carries => true;

    /// <summary>
    /// Every use of an entry on the edited map, once per object or cell (the format survey, <see cref="RemakeOnly.Survey"/>): the
    /// world's objects under <see cref="Entities"/>.
    /// </summary>
    public virtual void Uses(MapEditing edit, Action<RegistryEntry> use)
    {
        if (Entities is not { } ek) return;
        foreach (var v in edit.ObjectsIn(ek, edit.Map.All))
            if (v.Type is { } t) use(t);
    }

    /// <summary>
    /// The objects of the kind a map file holds, in its order (Check map's original rules, the mod uses, Resize, the import). None:
    /// the original's map file has no place for a mod's kind.
    /// </summary>
    public virtual IEnumerable<MapFileObject> Objects(S2mMap map) => [];

    /// <summary>
    /// Whether <paramref name="by"/> may replace a use of <paramref name="use"/> (both of the kind; <see cref="RemakeOnly.Replacements"/>).
    /// </summary>
    public virtual bool Replaces(RegistryEntry use, RegistryEntry by) => true;

    /// <summary>
    /// Replaces the uses inside the open edit (<see cref="RemakeOnly.Replace"/>): each object of a type in <paramref name="swaps"/>
    /// taken away (<see cref="Remove"/>) and its replacement put on the same place (<see cref="Add"/>, through the game's placement
    /// rule); a null replacement removes it. Returns how many places changed.
    /// </summary>
    public virtual int Replace(MapEditing edit, IReadOnlyDictionary<RegistryEntry, RegistryEntry?> swaps)
    {
        if (Entities is not { } ek) return 0;
        int changed = 0;
        foreach (var v in edit.ObjectsIn(ek, edit.Map.All))
        {
            if (v.Type is not { } t || !swaps.TryGetValue(t, out var to)) continue;
            var (cell, fine) = (v.Cell, v.FinePos);
            if (!Remove(edit, v.Id)) continue;
            changed++;
            if (to is not null) Add(edit, to, cell, fine);
        }
        return changed;
    }

    /// <summary>
    /// Puts an object of a type down on a place inside the open edit (a replacement); none by default.
    /// </summary>
    public virtual EntityId Add(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) => EntityId.None;

    /// <summary>
    /// Takes an object away inside the open edit.
    /// </summary>
    public virtual bool Remove(MapEditing edit, EntityId id) => edit.Remove(id);

    /// <summary>
    /// Puts an object of a map file down on a place of the world being made (Resize's carry-over, the DnG import), as the placer's
    /// rule says (<see cref="MapPlacer.Rule"/>); whether it was put down. None by default.
    /// </summary>
    public virtual bool Put(MapPlacer placer, RegistryEntry type, MapFileObject from, MapPos cell, FinePos vertex) => false;

    /// <summary>
    /// Resize's carry-over of the kind (<see cref="MapCarry"/>): by default each object of the old map file
    /// (<see cref="Objects"/>) to its new place (<see cref="MapCarry.Objects(MapContentKind)"/>).
    /// </summary>
    public virtual void Carry(MapCarry carry) => carry.Objects(this);
}

/// <summary>
/// How a <see cref="MapPlacer"/> puts the objects of a map file down.
/// </summary>
[ModApi(Since = "0.4")]
public enum PlaceRule
{
    /// <summary>Where the file has them, as the map's author put them (Resize placed freely).</summary>
    AsGiven,

    /// <summary>Only where the editor's tools would place them (Resize stretched).</summary>
    Checked,

    /// <summary>Where no object of the kind stands on exactly the place yet (the DnG import).</summary>
    WhereFree,
}

/// <summary>
/// Puts the objects of a map file down in a world in set-up mode (Resize's carry-over, the DnG import), one at a time
/// (<see cref="MapContentKind.Put"/>), by its rule; an object put down takes the direction the file gives it on its old place.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MapPlacer(MapEditing edit, Registry registry, PlaceRule rule, GivenDirections? directions = null)
{
    /// <summary>The world being made, in set-up mode, with an edit open.</summary>
    public MapEditing Edit => edit;

    /// <summary>The registry the types come from.</summary>
    public Registry Registry => registry;

    /// <summary>How the objects are put down.</summary>
    public PlaceRule Rule => rule;

    /// <summary>
    /// Whether the placer's rule lets an object stand where the editor's tool says <paramref name="allowed"/>: always unless the rule
    /// is <see cref="PlaceRule.Checked"/>.
    /// </summary>
    public bool Allows(bool allowed) => rule != PlaceRule.Checked || allowed;

    /// <summary>
    /// An object put down keeps the direction the file gives an object of its kind and type on its old place (x, y: the cell or
    /// vertex the direction is kept under); whether it was put down.
    /// </summary>
    public bool Keep(EntityId made, EntityKind kind, RegistryEntry type, int x, int y)
    {
        if (made.IsValid && directions?.Find(kind, type.Key, x, y) is { } d) edit.Turn(made, d);
        return made.IsValid;
    }
}

// ── core.mapeditor's kinds ───────────────────────────────────────────────────────────────────────────────────────────────

sealed class PatternContent() : MapContentKind(MapContentKinds.Patterns, 100, BaseKinds.Pattern)
{
    public override string Name => "textures";

    public override bool NeedsReplacement => true;

    // the cells' patterns; Resize moves the grids, the import converts them itself
    public override bool Carries => false;

    public override void Uses(MapEditing edit, Action<RegistryEntry> use)
    {
        var grid = edit.Map;
        var registry = edit.World.Registry;
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
                if (registry?.TryGetById(RegistryKind, grid.PatternAt(new MapPos(x, y)), out var e) == true) use(e);
    }

    public override IEnumerable<MapFileObject> Objects(S2mMap map)
    {
        for (int i = 0; i < map.Patterns.Length; i++)
        {
            var c = new MapPos(i % map.Width, i / map.Width);
            yield return new MapFileObject(map.Patterns[i], c, c.SampleVertex);
        }
    }

    public override int Replace(MapEditing edit, IReadOnlyDictionary<RegistryEntry, RegistryEntry?> swaps)
    {
        var byId = swaps.Where(kv => kv.Key.Kind.Name == RegistryKind).ToDictionary(kv => kv.Key.Id, kv => kv.Value);
        if (byId.Count == 0) return 0;
        int changed = 0;
        var grid = edit.Map;
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
            {
                var c = new MapPos(x, y);
                if (byId.GetValueOrDefault(grid.PatternAt(c)) is { } p)
                {
                    edit.SetPattern(c, p.Id);
                    changed++;
                }
            }
        return changed;
    }
}

sealed class ResourceContent() : MapContentKind(MapContentKinds.Resources, 200, BaseKinds.Good)
{
    public override string Name => "resources";

    // the cells' ground resources; Resize carries them by their fields, the import converts them itself
    public override bool Carries => false;

    public override void Uses(MapEditing edit, Action<RegistryEntry> use)
    {
        var grid = edit.Map;
        var registry = edit.World.Registry;
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
                if (grid.ResourceAt(new MapPos(x, y)) is { Amount: > 0 } r && registry?.TryGetById(RegistryKind, r.Type, out var e) == true) use(e);
    }

    public override IEnumerable<MapFileObject> Objects(S2mMap map)
    {
        for (int i = 0; i < map.GroundResources.Length; i++)
            if (map.GroundResources[i] is { Amount: > 0 } r)
            {
                var c = new MapPos(i % map.Width, i / map.Width);
                yield return new MapFileObject(r.Type, c, c.SampleVertex, r);
            }
    }

    public override int Replace(MapEditing edit, IReadOnlyDictionary<RegistryEntry, RegistryEntry?> swaps)
    {
        var byId = swaps.Where(kv => kv.Key.Kind.Name == RegistryKind).ToDictionary(kv => kv.Key.Id, kv => kv.Value);
        if (byId.Count == 0) return 0;
        int changed = 0;
        var grid = edit.Map;
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
            {
                var c = new MapPos(x, y);
                if (grid.ResourceAt(c) is { Amount: > 0 } r && byId.TryGetValue(r.Type, out var g))
                {
                    edit.SetResource(c, g is null ? CellResource.None : new CellResource(r.Amount, g.Id));
                    changed++;
                }
            }
        return changed;
    }
}

sealed class DepositContent() : MapContentKind(MapContentKinds.Deposits, 300, BaseKinds.Deposit, EntityKind.Deposit)
{
    public override bool Imported => true;

    public override IEnumerable<MapFileObject> Objects(S2mMap map) =>
        map.Deposits.Select(d => new MapFileObject(d.PropertyId, MapDataLayers.Pos(d.Cell), MapDataLayers.Pos(d.Cell).SampleVertex, d));

    public override EntityId Add(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) => edit.AddDeposit(type, cell);

    public override bool Put(MapPlacer placer, RegistryEntry type, MapFileObject from, MapPos cell, FinePos vertex)
    {
        var edit = placer.Edit;
        if (!placer.Allows(edit.CanPlaceDeposit(cell, type)) || from.Source is not Sadk.Formats.Map.Deposit d) return false;
        if (placer.Rule == PlaceRule.WhereFree && edit.DepositAt(cell) is not null) return false;
        return placer.Keep(edit.AddDeposit(type, cell, d.Growth >= 1), EntityKind.Deposit, type, d.Cell.X, d.Cell.Y);
    }
}

sealed class DoodadContent() : MapContentKind(MapContentKinds.Doodads, 400, BaseKinds.Doodad, EntityKind.Doodad)
{
    public override bool OnVertices => true;

    public override bool Imported => true;

    /// <summary>
    /// A doodad by one of its class (blocking or not), so a replacement stands where the old one stood.
    /// </summary>
    public override bool Replaces(RegistryEntry use, RegistryEntry by) =>
        use.Definition is not DoodadDef d || by.Definition is DoodadDef od && od.Blocking == d.Blocking;

    public override IEnumerable<MapFileObject> Objects(S2mMap map) =>
        map.Doodads.SelectMany(l => l).Select(d => new MapFileObject(d.PropertyId, MapDataLayers.DoodadCell(map, d), new FinePos(d.FinePos.X, d.FinePos.Y), d));

    public override EntityId Add(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) => edit.AddDoodad(type, vertex);

    public override bool Put(MapPlacer placer, RegistryEntry type, MapFileObject from, MapPos cell, FinePos vertex)
    {
        var edit = placer.Edit;
        if (!placer.Allows(edit.CanPlaceDoodad(type, vertex))) return false;
        if (placer.Rule == PlaceRule.WhereFree && edit.DoodadAt(vertex) is not null) return false;
        return placer.Keep(edit.AddDoodad(type, vertex), EntityKind.Doodad, type, from.Vertex.X, from.Vertex.Y);
    }
}

sealed class AnimalContent() : MapContentKind(MapContentKinds.Animals, 500, BaseKinds.Animal, EntityKind.Animal)
{
    public override bool Imported => true;

    public override IEnumerable<MapFileObject> Objects(S2mMap map) =>
        map.Animals.Select(a => new MapFileObject(a.PropertyId, MapDataLayers.Pos(a.Home), MapDataLayers.Pos(a.Home).SampleVertex, a));

    public override EntityId Add(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) => edit.AddAnimal(type, cell);

    // an animal's direction is kept under the cell it stands on
    public override bool Put(MapPlacer placer, RegistryEntry type, MapFileObject from, MapPos cell, FinePos vertex) =>
        placer.Allows(placer.Edit.CanPlaceAnimal(cell)) && from.Source is Sadk.Formats.Map.Animal a
        && placer.Keep(placer.Edit.AddAnimal(type, cell), EntityKind.Animal, type, a.CurrentCell.X, a.CurrentCell.Y);
}

sealed class SpawnContent() : MapContentKind(MapContentKinds.Spawns, 600, BaseKinds.SpawnPointType, EntityKind.SpawnPoint)
{
    // before the animals, as the resize has always carried them
    public override int CarryOrder => 350;

    public override IEnumerable<MapFileObject> Objects(S2mMap map) =>
        map.Spawns.Select(s => new MapFileObject(s.PropertyId, MapDataLayers.Pos(s.Cell), MapDataLayers.Pos(s.Cell).SampleVertex, s));

    public override EntityId Add(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) => edit.AddSpawn(type, cell);

    public override bool Put(MapPlacer placer, RegistryEntry type, MapFileObject from, MapPos cell, FinePos vertex) =>
        placer.Allows(placer.Edit.CanPlaceSpawn(cell)) && placer.Keep(placer.Edit.AddSpawn(type, cell), EntityKind.SpawnPoint, type, from.Cell.X, from.Cell.Y);
}

sealed class AmbientContent() : MapContentKind(MapContentKinds.Ambients, 700, BaseKinds.Sound)
{
    public override bool Imported => true;

    public override void Uses(MapEditing edit, Action<RegistryEntry> use)
    {
        var registry = edit.World.Registry;
        foreach (var a in edit.Ambients)
            if (registry?.TryGetById(RegistryKind, a.Sound, out var e) == true) use(e);
    }

    /// <summary>
    /// A sound by one of its type (an ambient sound by an ambient sound).
    /// </summary>
    public override bool Replaces(RegistryEntry use, RegistryEntry by) =>
        use.Definition is not SoundDef sd || by.Definition is SoundDef os && os.Type == sd.Type;

    public override IEnumerable<MapFileObject> Objects(S2mMap map) =>
        map.Ambients.Select(a => new MapFileObject(a.Type, MapDataLayers.Pos(a.Cell), MapDataLayers.Pos(a.Cell).SampleVertex, a));

    public override int Replace(MapEditing edit, IReadOnlyDictionary<RegistryEntry, RegistryEntry?> swaps)
    {
        var byId = swaps.Where(kv => kv.Key.Kind.Name == RegistryKind).ToDictionary(kv => kv.Key.Id, kv => kv.Value);
        if (byId.Count == 0) return 0;
        int changed = 0;
        foreach (var a in edit.Ambients.ToList())
        {
            if (!byId.TryGetValue(a.Sound, out var s) || !edit.RemoveAmbientAt(a.Cell)) continue;
            changed++;
            if (s is not null) edit.AddAmbient(s.Id, a.Cell);
        }
        return changed;
    }

    public override bool Put(MapPlacer placer, RegistryEntry type, MapFileObject from, MapPos cell, FinePos vertex)
    {
        if (!placer.Allows(placer.Edit.CanPlaceAmbient(cell))) return false;
        placer.Edit.AddAmbient(type.Id, cell);
        return true;
    }
}

sealed class HarbourContent() : MapContentKind(MapContentKinds.Harbours, 800, BaseKinds.Harbour, EntityKind.Harbour)
{
    public override IEnumerable<MapFileObject> Objects(S2mMap map) =>
        map.Harbors.Select(h => new MapFileObject(unchecked((int)h.PropertyId), MapDataLayers.Pos(h.Cell), MapDataLayers.Pos(h.Cell).SampleVertex, h));

    public override bool Remove(MapEditing edit, EntityId id) => edit.RemoveHarbour(id);

    public override EntityId Add(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) => edit.AddHarbour(type, cell);

    // with their routes: Resize carries them first, by its own rules (MapResize)
    public override bool Carries => false;
}
