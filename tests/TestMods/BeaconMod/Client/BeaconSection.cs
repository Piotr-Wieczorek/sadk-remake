using Core.MapEditor;
using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Beacons.Client;

/// <summary>
/// The mod's part of the map editor: the beacons in its object list and their marks on every edited map. A registration goes to
/// <c>ctx.Own</c>, so it leaves with the mod.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx)
    {
        ctx.Own(Register());
        Action<EditorContext> opened = c => _ = new BeaconMarks(c);
        MapEditorParts.Opened += opened;
        ctx.Own(new Unsubscribe(() => MapEditorParts.Opened -= opened));
    }

    /// <summary>
    /// The beacons' section of the object list.
    /// </summary>
    public static IDisposable Register() => ObjectParts.Sections.Register(new BeaconSection());

    sealed class Unsubscribe(Action off) : IDisposable
    {
        public void Dispose() => off();
    }
}

/// <summary>
/// The beacons in the editor's object list: a small and a great one. Add, Fill, Remove and Select work them like every other
/// object through <see cref="Place"/>, <see cref="Take"/> and <see cref="At"/>. <see cref="RemakeOnly"/> is all the Original format
/// needs to know: its maps have no place for them, so they are greyed out there, and Set map format counts them and takes them off.
/// </summary>
public sealed class BeaconSection() : ObjectSection("beacons.section", "!beacons.section", 1200)
{
    static readonly (string Id, int Range)[] Kinds = [("small", 6), ("great", 12)];

    public override bool RemakeOnly => true;

    public override IEnumerable<ObjectEntry> Entries(EditorContext c) => Kinds.Select(k => Entry(k.Id));

    ObjectEntry Entry(string id) => new(Id, id, Locale.Fetch("!beacons." + id));

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (RangeAt(c, at.Cell) is not null && !replace) return false;
        // the rule of the editor: what it accepts is what a match can use
        if (c.Map.HasBits(at.Cell, GridBits.Water)) return false;
        return c.Edit.SetBeacon(at.Cell, Kinds.First(k => k.Id == entry.Id).Range);
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only) =>
        Beacons(c).Where(b => area.Contains(b.Key) && (only is null || only(KindOf(b.Value)))).ToList()
            .Count(b => c.Edit.SetBeacon(b.Key, null));

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) => RangeAt(c, at.Cell) is { } range ? Entry(KindOf(range)) : null;

    internal static Dictionary<MapPos, int> Beacons(EditorContext c) => c.Edit.World.System<BeaconSystem>().Beacons;

    static int? RangeAt(EditorContext c, MapPos cell) => Beacons(c).TryGetValue(cell, out int range) ? range : null;

    static string KindOf(int range) => Kinds.LastOrDefault(k => k.Range <= range).Id ?? Kinds[0].Id;
}

/// <summary>
/// The beacons drawn on the edited map: a glowing cell each, drawn again after every edit.
/// </summary>
sealed class BeaconMarks
{
    readonly EditorContext c;
    readonly Node3D node = new() { Name = "Beacons" };

    public BeaconMarks(EditorContext c)
    {
        this.c = c;
        c.Marks.AddChild(node);
        c.MapEdited += _ => Draw();
        Draw();
    }

    void Draw()
    {
        foreach (var child in node.GetChildren()) child.QueueFree();
        var beacons = BeaconSection.Beacons(c);
        if (beacons.Count > 0)
            node.AddChild(GroundMarks.CellHexagons(c, beacons.Select(b => (b.Key, new Color(1f, 0.5f, 0.1f, b.Value > 6 ? 0.9f : 0.6f)))));
    }
}
