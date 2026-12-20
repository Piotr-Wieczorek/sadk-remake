using Core.Game.Chests;
using Core.Game.Editing;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// Chests (docs/remake/map-editor.md §4.2, §6): an entry per ware, as the original's Chests tool lists its tribe's wares
/// (S 00608160 mode 19), and the amount in the panel (the original's literal is 10, S 00604dd0). Add is that tool: a chest of the
/// ware on a walkable cell without one (<see cref="MapEditing.CanPlaceChest"/>); the right button takes the chest of the cell away,
/// which the original's tool cannot. Only the Remake format holds them (<see cref="MapChests"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class ChestSection() : RegistrySection(SectionId, "!core.mapeditor.objects.chests", 1100, BaseKinds.Good)
{
    public const string SectionId = "core.mapeditor.objects.chests";

    /// <summary>
    /// The most the panel's slider puts into a chest.
    /// </summary>
    const int MostInAChest = 100;

    public override bool OnePerClick => true;
    public override bool RemakeOnly => true;

    protected override bool Lists(RegistryEntry e) => e.Definition is GoodDef { Type: GoodType.Ware };

    protected override string? NameOf(RegistryEntry e) => (e.Definition as GoodDef)?.Name is { Length: > 0 } name ? Locale.Fetch(name) : null;

    /// <summary>
    /// The wares, one that shares its name with another tribe's (coal, salt) with its key.
    /// </summary>
    public override IEnumerable<ObjectEntry> Entries(EditorContext c) => base.Entries(c).GroupBy(e => e.Name)
        .SelectMany(g => g.Skip(1).Any() ? g.Select(e => e with { Name = $"{e.Name} ({e.Id})" }) : g);

    public override Control? Options(EditorContext c) =>
        OptionRows.Slider("!core.mapeditor.option.amount", 1, MostInAChest, () => c.Objects.ChestAmount, v => c.Objects.ChestAmount = v);

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (entry.Entry is not { } good || !BuildingSection.OnlyRemake(c)) return false;
        int amount = c.Objects.ChestAmount;
        if (c.Edit.ChestAt(at.Cell) is { } old)
        {
            if (!replace || old.GoodId == good.Id && old.GoodCount == amount) return false;
            c.Edit.Remove(old.Id);
        }
        return c.Edit.AddChest(good, amount, at.Cell).IsValid;
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only)
    {
        int n = 0;
        foreach (var chest in c.Edit.Chests.Where(x => area.Contains(x.Cell)).ToList())
            if (only?.Invoke(GoodOf(c, chest)?.Key ?? "") != false && c.Edit.Remove(chest.Id)) n++;
        return n;
    }

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) =>
        c.Edit.ChestAt(at.Cell) is { } chest && EntryOf(c, GoodOf(c, chest)) is { } e ? e with { Amount = chest.GoodCount } : null;

    public override Texture2D? Picture(EditorContext c, ObjectEntry entry) => ObjectIcons.Good(c, entry.Entry);

    public override (IReadOnlyList<MapPos> Cells, bool Fits)? Outline(EditorContext c, ObjectEntry entry, ObjectPlace at) =>
        ([at.Cell], c.Edit.CanPlaceChest(at.Cell));

    internal static RegistryEntry? GoodOf(EditorContext c, Chest chest) =>
        c.Registry.TryGetById(BaseKinds.Good, chest.GoodId, out var good) ? good : null;

    /// <summary>
    /// What a chest holds, for the status bar and the lists: "Boards × 10".
    /// </summary>
    internal static string ContentOf(EditorContext c, Chest chest) =>
        $"{(GoodOf(c, chest)?.Definition is GoodDef { Name.Length: > 0 } d ? Locale.Fetch(d.Name) : "?")} × {chest.GoodCount}";
}
