using Core.Game.Entities;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Objects;

/// <summary>
/// A section whose entries are the registry entries of one kind (the converted installation's and the mods'), named by their
/// display names; the common part of core.mapeditor's sections.
/// </summary>
[ModApi(Since = "0.3")]
public abstract class RegistrySection : ObjectSection
{
    static readonly HashSet<string> NoBiomes = new();

    protected RegistrySection(string id, string text, int order, string kind) : base(id, text, order) => Kind = kind;

    /// <summary>
    /// The registry kind of the entries.
    /// </summary>
    public string Kind { get; }

    /// <summary>
    /// Whether an entry of the kind belongs to the section.
    /// </summary>
    protected virtual bool Lists(RegistryEntry e) => true;

    /// <summary>
    /// The entry's display name (the original's name, or a text key such as a mod's <c>!mod.key</c>, which is looked up), its key
    /// when it has none.
    /// </summary>
    protected abstract string? NameOf(RegistryEntry e);

    // the list offers no obsolete entry (ObjectData.Obsolete); Find and EntryOf still know one, so a map's own is picked and removed
    public override IEnumerable<ObjectEntry> Entries(EditorContext c) =>
        c.Registry.Entries(Kind).Where(e => Lists(e) && !c.ObjectData.IsObsolete(Kind, e.Key)).Select(e => Entry(c, e))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase);

    public override ObjectEntry? Find(EditorContext c, string id) => c.Registry.TryGet(Kind, id, out var e) ? EntryOf(c, e) : null;

    /// <summary>
    /// The list's entry of a registry entry, or null when the section does not list it.
    /// </summary>
    protected ObjectEntry? EntryOf(EditorContext c, RegistryEntry? e) => e is not null && e.Kind.Name == Kind && Lists(e) ? Entry(c, e) : null;

    ObjectEntry Entry(EditorContext c, RegistryEntry e)
    {
        string name = NameOf(e) is { Length: > 0 } n ? Sadk.Engine.Text.Locale.Localize(n) : e.Key;
        return new ObjectEntry(Id, e.Key, name, e) { Biomes = HasBiomes ? c.ObjectData.BiomesOf(Kind, e.Key, name) : NoBiomes };
    }

    /// <summary>
    /// Takes the entities of a kind in the area away whose type the section lists and <paramref name="only"/> accepts: by their
    /// vertex when the section places on vertices (<see cref="ObjectArea.Contains(MapPos, FinePos, bool)"/>).
    /// </summary>
    protected int TakeEntities(EditorContext c, EntityKind kind, ObjectArea area, Predicate<string>? only)
    {
        int n = 0;
        if (area.Bounds.IsEmpty) return 0;
        foreach (var o in c.Edit.ObjectsIn(kind, area.Bounds))
        {
            if (!area.Contains(o.Cell, o.FinePos, OnVertices) || o.Type is not { } type || !Lists(type) || only?.Invoke(type.Key) == false) continue;
            if (c.Edit.Remove(o.Id)) n++;
        }
        return n;
    }

    // whether an object's type is the entry's
    protected static bool Same(IEntityView o, ObjectEntry e) => o.Type is { } t && t == e.Entry;

    /// <summary>
    /// The entry of the section's kind a copied object names (<see cref="CopyKeys.Entry"/>).
    /// </summary>
    public override RegistryEntry? TypeOf(Sadk.Engine.Registry.Registry registry, CopyObject o) => CopyKeys.Entry(registry, Kind, o.Key);
}

/// <summary>
/// Deposits (map-editor.md §4.2): trees, stones and the other deposits settlers harvest. Add is the original editor's Trees and
/// Stones tools (<c>HandleToolClick</c> S 00604dd0 modes 2, 3, map-editor-devtools.md §3.4): a full deposit
/// (<c>CreateDeposit(&amp;sel, C, true)</c>) where <c>GameQuery::CanPlaceDepositAt</c> S 0052eb10 allows it; their right
/// button removes the deposit on the cell (<c>RemoveResourceAt</c>). The original lists only the deposits of wood and stone;
/// the remake lists every deposit.
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class DepositSection() : RegistrySection(SectionId, "!core.mapeditor.objects.deposits", 100, BaseKinds.Deposit)
{
    public const string SectionId = "core.mapeditor.objects.deposits";

    public override bool HasBiomes => true;

    protected override string? NameOf(RegistryEntry e) => (e.Definition as DepositDef)?.Name;

    /// <summary>
    /// Whether trees and stones go on any land, the mountains and the coast too, or only where the original editor puts them
    /// (<see cref="EditorSettings.DepositsOnAnyLand"/>).
    /// </summary>
    public override Control? Options(EditorContext c) =>
        OptionRows.Check("!core.mapeditor.objects.deposits.anyland", c.Edit.DepositsOnAnyLand, on =>
        {
            c.Edit.DepositsOnAnyLand = on;
            EditorSettings.Put(c.Mod.Settings, EditorSettings.DepositsOnAnyLand, on);
        });

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (entry.Entry is not { } type || !c.Map.InMap(at.Cell)) return false;
        if (c.Edit.DepositAt(at.Cell) is { } old)
        {
            if (!replace || Same(old, entry)) return false;
            c.Edit.Remove(old.Id);
        }
        if (!c.Edit.CanPlaceDeposit(at.Cell, type)) return false;
        c.Edit.AddDeposit(type, at.Cell);
        return true;
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only) => TakeEntities(c, EntityKind.Deposit, area, only);

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) => EntryOf(c, c.Edit.DepositAt(at.Cell)?.Type);
}

/// <summary>
/// Ground resources (map-editor.md §4.2): the goods of <c>mapeditor/objects.xml</c>. Add puts the chosen amount
/// (<see cref="ObjectChoice.Amount"/>, the panel's slider, <see cref="Options"/>) on every empty cell that may hold the good; a
/// cell that holds a resource, the same one with another amount too, is skipped unless "allow replacements" is on. The right
/// click empties the cells of the good at once (the maintainer's tester, 2026-12-12). The original's Resources tool
/// (S 00604dd0 mode 7) adds 2 a click (<c>MapEditor_AddResourceAtCell</c> S 006010f0, <c>AddResourceAtCell</c> S 006745e0) and
/// its right button takes one unit (<c>ConsumeResourceAtCell</c> S 00674650).
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class ResourceSection() : RegistrySection(SectionId, "!core.mapeditor.objects.resources", 200, BaseKinds.Good)
{
    public const string SectionId = "core.mapeditor.objects.resources";

    /// <summary>
    /// The amount a cell gets: 1 to the most a cell holds (<see cref="GroundResources.Cap"/>).
    /// </summary>
    public override Control? Options(EditorContext c) =>
        OptionRows.Slider("!core.mapeditor.option.amount", 1, GroundResources.Cap, () => c.Objects.Amount, v => c.Objects.Amount = v);

    /// <summary>
    /// The resource's colour as a swatch (the same colour as the overlays', <see cref="ObjectData.ColourOf"/>).
    /// </summary>
    public override Texture2D? Picture(EditorContext c, ObjectEntry entry)
    {
        if (entry.Entry is not { } good) return null;
        var colour = MapDataLayers.ResourceColour(c, good.Id);
        return ObjectPictures.Swatch(new Rgba((byte)colour.R8, (byte)colour.G8, (byte)colour.B8, 255));
    }

    public override bool IsObject => false;

    public override bool Pickable => false;

    protected override string? NameOf(RegistryEntry e) => (e.Definition as GoodDef)?.Name;

    public override IEnumerable<ObjectEntry> Entries(EditorContext c)
    {
        foreach (var key in c.ObjectData.Resources)
            if (c.Registry.TryGet(Kind, key, out var e) && EntryOf(c, e) is { } entry) yield return entry;
    }

    // Find and At ask the source of Entries (ObjectData.Resources), so the section accepts only the goods it lists: a brush entry of
    // any other good does not resolve here but to the section that does list it
    public override ObjectEntry? Find(EditorContext c, string id) =>
        c.Registry.TryGet(Kind, id, out var e) && c.ObjectData.Resources.Contains(e.Key) ? EntryOf(c, e) : null;

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        return entry.Entry is { } good && c.Edit.PutResource(at.Cell, good.Id, c.Objects.Amount, replace);
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only)
    {
        int n = 0;
        foreach (var cell in area.Cells)
        {
            if (!c.Map.InMap(cell)) continue;
            var r = c.Map.ResourceAt(cell);
            if (r.Type == -1 || !c.Registry.TryGetById(Kind, r.Type, out var good) || only?.Invoke(good.Key) == false) continue;
            if (c.Edit.ClearResource(cell)) n++;
        }
        return n;
    }

    public override ObjectEntry? At(EditorContext c, ObjectPlace at)
    {
        if (!c.Map.InMap(at.Cell) || c.Map.ResourceAt(at.Cell).Type is var t && t == -1) return null;
        return c.Registry.TryGetById(Kind, t, out var good) && c.ObjectData.Resources.Contains(good.Key) ? EntryOf(c, good) : null;
    }
}

/// <summary>
/// Ground textures (map-editor.md §4.2): every pattern. Add paints them as the original's pattern brush (<c>PaintPatternBrush</c>
/// S 00601920: <c>SetCellPattern(cell, id)</c> on every cell of the disc; the pattern's bits follow it and a changed bit empties
/// the ground resource); a texture always replaces and is never removed. The original's right button paints the literal
/// <c>pattern_meadow</c>; the remake has no such default (Add's right click removes objects, map-editor.md §4.3).
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class TextureSection() : RegistrySection(SectionId, "!core.mapeditor.objects.textures", 300, BaseKinds.Pattern)
{
    public const string SectionId = "core.mapeditor.objects.textures";

    public override bool HasBiomes => true;
    public override bool IsObject => false;

    protected override string? NameOf(RegistryEntry e) => (e.Definition as PatternDef)?.Name;

    /// <summary>
    /// The textures, after "New texture…", which makes one of the map's own (map-editor.md §4.4, <see cref="Content.OwnEntries"/>).
    /// </summary>
    public override IEnumerable<ObjectEntry> Entries(EditorContext c) => base.Entries(c).Prepend(Content.OwnEntries.New(this));

    public override ObjectEntry? Find(EditorContext c, string id) => id.Length == 0 ? Content.OwnEntries.New(this) : base.Find(c, id);

    /// <summary>
    /// "New texture…" opens its dialog.
    /// </summary>
    public override void Preview(EditorContext c, ObjectEntry entry) => Content.OwnEntries.Preview(c, this, entry);

    /// <summary>
    /// Change and Remove for a texture of the map's own.
    /// </summary>
    public override Control? Options(EditorContext c) => Content.OwnEntries.Options(c, this);

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (entry.Entry is not { } pattern || !c.Map.InMap(at.Cell) || c.Map.PatternAt(at.Cell) == pattern.Id) return false;
        c.Edit.SetPattern(at.Cell, pattern.Id);
        return true;
    }

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) =>
        c.Map.InMap(at.Cell) && c.Registry.TryGetById(Kind, c.Map.PatternAt(at.Cell), out var p) ? EntryOf(c, p) : null;

    public override Texture2D? Picture(EditorContext c, ObjectEntry entry) => entry.Entry is { } p ? c.Pictures.Ground(p) : null;

    /// <summary>
    /// What can be built on the texture, as the game's construction icons (the maintainer, 2026-12-11): a house where buildings
    /// may stand (<c>pa_setForBuilding</c>), a pickaxe for mines (<c>pa_setForMining</c>), an anchor for ship ground
    /// (<c>pa_setForShip</c> on a pattern neither for building nor blocked: the cell's bit 0x20000 a shipyard needs,
    /// <c>RefreshBit17FromPattern</c> S 0067b650, <c>IsBuildingFootprintFree</c> S 0052f460) and a flag where flags and streets
    /// may go (not <c>pa_setBlocked</c>, <c>CanPlaceFlagAt</c> S 0052f8a0). The slope and the objects on a cell still decide.
    /// </summary>
    public override IEnumerable<(Texture2D Icon, string Tip)> Badges(EditorContext c, ObjectEntry entry)
    {
        if (entry.Entry?.Definition is not PatternDef p) yield break;
        int first = Core.Game.Rendering.BuildMode.ConstructionIcons.FirstRow;
        var shown = new List<(int Icon, string Tip)>();
        if (p.ForBuilding) shown.Add((first + 2, "!core.mapeditor.objects.builds.buildings"));
        if (p.ForMining) shown.Add((first + 3, "!core.mapeditor.objects.builds.mines"));
        if (p.ForShip && !p.ForBuilding && !p.Blocked) shown.Add((first + 4, "!core.mapeditor.objects.builds.shipyards"));
        if (!p.Blocked) shown.Add((first + 5, "!core.mapeditor.objects.builds.flags"));
        foreach (var (icon, tip) in shown)
            if (c.Pictures.ConstructionIcon(icon) is { } texture) yield return (texture, tip);
    }
}

/// <summary>
/// Doodads (map-editor.md §4.2): non-blocking doodads on the detailed grid, or blocking doodads on the cells (the
/// <paramref name="blocking"/> one). Add is the original's Doodads tool (S 00604dd0 mode 8): where no doodad stands on the vertex
/// and, for a blocking type, none of its type on the cell's sample vertex (<see cref="Core.Game.Editing.MapEditing.CanPlaceDoodad"/>),
/// <c>AddDoodadAtFinePos</c> S 00544e00; its right button removes the doodad on the vertex.
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class DoodadSection(bool blocking) : RegistrySection(blocking ? BlockingId : SectionId,
    blocking ? "!core.mapeditor.objects.blockingdoodads" : "!core.mapeditor.objects.doodads", blocking ? 500 : 400, BaseKinds.Doodad)
{
    public const string SectionId = "core.mapeditor.objects.doodads";
    public const string BlockingId = "core.mapeditor.objects.blockingdoodads";

    public override bool OnVertices => !blocking;
    public override bool HasBiomes => true;

    protected override bool Lists(RegistryEntry e) => e.Definition is DoodadDef d && d.Blocking == blocking;

    protected override string? NameOf(RegistryEntry e) => (e.Definition as DoodadDef)?.Name;

    // a blocking doodad stands on its cell's sample vertex (AddDoodadAtFinePos snaps it there)
    FinePos VertexOf(ObjectPlace at) => blocking ? at.Cell.SampleVertex : at.Vertex;

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (entry.Entry is not { } type) return false;
        var v = VertexOf(at);
        if (c.Edit.DoodadAt(v) is { } old)
        {
            if (!replace || Same(old, entry)) return false;
            c.Edit.Remove(old.Id);
        }
        if (!c.Edit.CanPlaceDoodad(type, v)) return false;
        c.Edit.AddDoodad(type, v);
        return true;
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only) => TakeEntities(c, EntityKind.Doodad, area, only);

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) => EntryOf(c, c.Edit.DoodadAt(VertexOf(at))?.Type);
}

/// <summary>
/// Spawn points (map-editor.md §4.2): the caves (<paramref name="animals"/>: the spawn-point types that make animals, what spawns
/// there) or the other spawn points. Add is the original's Spawnpoints tool (S 00604dd0 mode 17): where
/// <c>Map_IsCellFreeForSpawn</c> S 0052e4e0 allows it, <c>LogicSpawnSystem::AddSpawn</c> S 0052cf50; its right button removes the
/// spawn point on the cell (<c>RemoveSpawnAt</c> S 0052ce80).
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class SpawnSection(bool animals) : RegistrySection(animals ? CavesId : SectionId,
    animals ? "!core.mapeditor.objects.caves" : "!core.mapeditor.objects.spawns", animals ? 600 : 1200, BaseKinds.SpawnPointType)
{
    public const string CavesId = "core.mapeditor.objects.caves";
    public const string SectionId = "core.mapeditor.objects.spawns";

    public override bool HasBiomes => animals;

    protected override bool Lists(RegistryEntry e) => e.Definition is SpawnPointTypeDef d && (d.Type == SpawnType.Animal) == animals;

    protected override string? NameOf(RegistryEntry e) => (e.Definition as SpawnPointTypeDef)?.Name;

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (entry.Entry is not { } type || !c.Map.InMap(at.Cell)) return false;
        if (c.Edit.SpawnAt(at.Cell) is { } old)
        {
            if (!replace || Same(old, entry)) return false;
            c.Edit.Remove(old.Id);
        }
        // A deposit on the cell (a tree, which does not block the cell, as much as a stone) is overwritten only with "allow
        // replacements" (the maintainer's tester, issue #8); the original's rule (Map_IsCellFreeForSpawn S 0052e4e0) asks only that
        // the cell be walkable, so its editor puts a cave into a tree.
        if (c.Edit.DepositAt(at.Cell) is { } deposit)
        {
            if (!replace) return false;
            c.Edit.Remove(deposit.Id);
        }
        return c.Edit.CanPlaceSpawn(at.Cell) && c.Edit.AddSpawn(type, at.Cell).IsValid;
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only) => TakeEntities(c, EntityKind.SpawnPoint, area, only);

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) => EntryOf(c, c.Edit.SpawnAt(at.Cell)?.Type);
}

/// <summary>
/// Animals (map-editor.md §4.2). Add is the original's Animals tool (S 00604dd0 mode 10): on a walkable cell without an animal,
/// <c>NResources::System::SpawnAnimal</c> S 00540f40; its right button removes the first animal on the cell.
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class AnimalSection() : RegistrySection(SectionId, "!core.mapeditor.objects.animals", 700, BaseKinds.Animal)
{
    public const string SectionId = "core.mapeditor.objects.animals";

    protected override string? NameOf(RegistryEntry e) => (e.Definition as AnimalDef)?.Name;

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (entry.Entry is not { } type || !c.Map.InMap(at.Cell)) return false;
        if (replace)
            while (c.Edit.AnimalAt(at.Cell) is { } old && !Same(old, entry))
                if (!c.Edit.Remove(old.Id)) break;
        if (!c.Edit.CanPlaceAnimal(at.Cell)) return false;
        c.Edit.AddAnimal(type, at.Cell);
        return true;
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only) => TakeEntities(c, EntityKind.Animal, area, only);

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) => EntryOf(c, c.Edit.AnimalAt(at.Cell)?.Type);
}

/// <summary>
/// Ambient sound sources (map-editor.md §4.2): every sound of the type Ambient (the original's Ambients mode lists the sounds of
/// type 0, S 00608160). Add is its tool (S 00604dd0 mode 13): on a cell without one, <c>NLogic::Ambients::Add</c> S 00536f40;
/// its right button removes the ambient on the cell (<c>RemoveAt</c> S 00536970).
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class AmbientSection() : RegistrySection(SectionId, "!core.mapeditor.objects.ambients", 800, BaseKinds.Sound)
{
    public const string SectionId = "core.mapeditor.objects.ambients";

    protected override bool Lists(RegistryEntry e) => e.Definition is SoundDef { Type: SoundType.Ambient };

    /// <summary>
    /// The ambient sounds, after "New sound…", which makes one of the map's own (map-editor.md §4.2, <see cref="Content.OwnEntries"/>).
    /// </summary>
    public override IEnumerable<ObjectEntry> Entries(EditorContext c) => base.Entries(c).Prepend(Content.OwnEntries.New(this));

    public override ObjectEntry? Find(EditorContext c, string id) => id.Length == 0 ? Content.OwnEntries.New(this) : base.Find(c, id);

    /// <summary>
    /// A click on an ambient sound in the list plays it (the maintainer, 2026-12-10); "New sound…" opens its dialog.
    /// </summary>
    public override void Preview(EditorContext c, ObjectEntry entry)
    {
        if (entry.Entry is { } sound) SoundPreview.Play(c, sound.Id);
        else Content.OwnEntries.Preview(c, this, entry);
    }

    /// <summary>
    /// Change and Remove for a sound of the map's own.
    /// </summary>
    public override Control? Options(EditorContext c) => Content.OwnEntries.Options(c, this);

    protected override string? NameOf(RegistryEntry e) => (e.Definition as SoundDef)?.Name;

    /// <summary>
    /// A sound shows the editor's sound icon (<see cref="ObjectPictures.SoundIcon"/>).
    /// </summary>
    public override Texture2D? Picture(EditorContext c, ObjectEntry entry) => entry.Entry is not null ? EditorIcons.Load(c, ObjectPictures.SoundIcon) : null;

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (entry.Entry is not { } sound || !c.Map.InMap(at.Cell)) return false;
        if (AmbientAt(c, at.Cell) is { } old)
        {
            if (!replace || old == sound.Id) return false;
            c.Edit.RemoveAmbientAt(at.Cell);
        }
        if (!c.Edit.CanPlaceAmbient(at.Cell)) return false;
        c.Edit.AddAmbient(sound.Id, at.Cell);
        return true;
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only)
    {
        int n = 0;
        foreach (var cell in area.Cells)
            while (AmbientAt(c, cell) is { } sound && (only is null || (c.Registry.TryGetById(Kind, sound, out var e) && only(e.Key))))
            {
                if (!c.Edit.RemoveAmbientAt(cell)) break;
                n++;
            }
        return n;
    }

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) =>
        AmbientAt(c, at.Cell) is { } sound && c.Registry.TryGetById(Kind, sound, out var e) ? EntryOf(c, e) : null;

    // the sound of the first ambient on the cell (NLogic::Ambients::FindAt S 00536590)
    static int? AmbientAt(EditorContext c, MapPos cell)
    {
        foreach (var a in c.Edit.Ambients)
            if (a.Cell == cell) return a.Sound;
        return null;
    }
}
