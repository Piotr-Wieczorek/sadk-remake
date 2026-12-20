using System.Globalization;
using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Goods;

/// <summary>
/// One <c>&lt;Item name mesh&gt;</c> of <c>items.xml</c> (<c>ItemTypeDesc</c>, world-objects-rendering.md §2.1): the good name
/// it draws and its mesh. Its index in <see cref="ItemSettings.Types"/> is the original's type index.
/// </summary>
public sealed record ItemType(int Index, string Name, string Mesh);

/// <summary>
/// The goods' presentation document <c>game/settings/items.xml</c> as the original reads it (<c>ItemTypes_LoadXml</c>
/// S 0069d650, <c>ItemPileLayoutTable::LoadXml</c> S 006d0eb0; world-objects-rendering.md §3.1, §3.2):
/// <list type="bullet">
/// <item><description><c>&lt;ItemDefinitions&gt;</c>: the item types in file order; a good is drawn with the first type of its exact
/// name (<c>ItemTypes_FindByName</c> S 0069c5c0, case-sensitive).</description></item>
/// <item><description><c>&lt;StackLayouts count distance&gt;</c>: <c>count + 1</c> layouts; layout 0 is built in, the vertical stack
/// <c>(0, i, 0)</c>; layouts 1.. are the child elements in order (the element name is not tested): every attribute whose
/// name starts with <c>offset</c> gives the next of six offsets (three floats), every attribute whose name starts with
/// <c>good</c> binds the goods of that name to the layout (a later binding replaces an earlier one, <c>std::map</c>'s
/// <c>operator[]</c>, <c>MapGoodToLayout</c> S 006d0d80). A good without a binding uses layout 0.</description></item>
/// <item><description><c>&lt;DonkeyItems&gt;</c>: read by the original from the children of <c>&lt;AnimatedItems&gt;</c> instead (S 0069d650,
/// disassembly at S 0069d995), which in the install hold only a comment, so no type gets a donkey mesh; kept as the
/// original reads it.</description></item>
/// </list>
/// What the original's loader would overrun (more than six offsets, more layouts than <c>count</c>) is reported and left out.
/// </summary>
public sealed class ItemSettings
{
    /// <summary>
    /// The path the original reads (<c>[data]\settings\items.xml</c>).
    /// </summary>
    public const string Path = "game/settings/items.xml";

    /// <summary>
    /// The slots of a stack (<c>ItemPileSlotOffsets</c>: six float[3]).
    /// </summary>
    public const int SlotsPerStack = 6;

    readonly List<ItemType> types = new();
    readonly Dictionary<string, int> layoutOfGood = new(StringComparer.Ordinal);
    readonly List<Vector3[]> layouts = new();

    /// <summary>
    /// The item types in file order.
    /// </summary>
    public IReadOnlyList<ItemType> Types => types;

    /// <summary>
    /// The stack layouts, layout 0 the built-in vertical stack.
    /// </summary>
    public IReadOnlyList<Vector3[]> Layouts => layouts;

    /// <summary>
    /// <c>&lt;StackLayouts distance&gt;</c> (<c>ItemPileLayoutTable+4</c>): how far beyond the item's depth a stack lies from the
    /// flag; null when the document gives none (reported).
    /// </summary>
    public float? Distance { get; private set; }

    /// <summary>
    /// Donkey meshes by item type index, as the original reads them (none in the install).
    /// </summary>
    public IReadOnlyDictionary<int, string> DonkeyMeshes => donkeyMeshes;

    readonly Dictionary<int, string> donkeyMeshes = new();

    /// <summary>
    /// What the document lacks or what the original would read past its tables.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The item type that draws a good, by the good's name (<c>gp_setName</c>), or null: the original indexes its table with
    /// -1 then (world-objects-rendering.md §3.1); the remake skips the visual.
    /// </summary>
    public ItemType? TypeOf(string goodName)
    {
        // a loop, not FirstOrDefault with a lambda over the name: that made a closure and a delegate for every package added
        foreach (var t in types)
            if (string.Equals(t.Name, goodName, StringComparison.Ordinal)) return t;
        return null;
    }

    /// <summary>
    /// The six slot offsets of a good's stacks (<c>ItemPileLayoutTable::GetSlotOffsets</c> S 006d0cb0): its bound layout,
    /// else layout 0.
    /// </summary>
    public Vector3[] LayoutOf(string goodName) => layouts[layoutOfGood.TryGetValue(goodName, out int i) && i < layouts.Count ? i : 0];

    /// <summary>
    /// Reads the document (null: everything is missing and reported).
    /// </summary>
    public static ItemSettings Parse(XDocument? doc)
    {
        var s = new ItemSettings();
        // layout 0, the built-in vertical stack (S 006d0eb0)
        s.layouts.Add(Enumerable.Range(0, SlotsPerStack).Select(i => new Vector3(0, i, 0)).ToArray());
        if (doc?.Root is not { } root)
        {
            s.Problems.Add($"{Path}: missing; goods are not drawn");
            return s;
        }
        if (root.Element("ItemDefinitions") is { } defs)
            foreach (var e in defs.Elements("Item"))
                if (e.Attribute("name")?.Value is { } name && e.Attribute("mesh")?.Value is { } mesh)
                    s.types.Add(new ItemType(s.types.Count, name, mesh));
        // <DonkeyItems> read from the first child of <AnimatedItems> (S 0069d650): a child whose references name no <Item> is
        // skipped
        if (root.Element("AnimatedItems") is { } animated)
            foreach (var e in animated.Elements())
                if (e.Attribute("references")?.Value is { } r && s.TypeOf(r) is { } t && e.Attribute("mesh")?.Value is { } m)
                    s.donkeyMeshes[t.Index] = m;
        if (root.Element("StackLayouts") is not { } stacks)
        {
            s.Problems.Add($"{Path}: no <StackLayouts>; every good stacks vertically, and the stack distance is missing");
            return s;
        }
        s.Distance = Float(stacks.Attribute("distance")?.Value);
        if (s.Distance is null) s.Problems.Add($"{Path}: <StackLayouts distance> missing; goods at flags are not drawn");
        int count = int.TryParse(stacks.Attribute("count")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) ? c : 0;
        int index = 1;
        foreach (var e in stacks.Elements())
        {
            if (index > count)
            {
                // the original writes past its table of count + 1 layouts (ItemPileLayoutTable::LoadXml S 006d0eb0); a known
                // divergence: the remake leaves those children out
                s.Problems.Add($"{Path}: <StackLayouts> has more children than count=\"{count}\": {e.Name.LocalName} {index} left out");
                break;
            }
            // offsets not given stay zero [known]: ItemPileSlotOffsets_ctor S 006d0c70 zeroes all six vec3 offsets (FLDZ, then
            // FST/FSTP over +0x00..+0x44), vector-constructed for every one of the count + 1 layouts (S 006d0eb0)
            var offsets = new Vector3[SlotsPerStack];
            int next = 0;
            foreach (var a in e.Attributes())
            {
                var name = a.Name.LocalName;
                if (name.StartsWith("offset", StringComparison.Ordinal))
                {
                    var f = a.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Float).ToArray();
                    // a known divergence: the original does not bound the slot pointer, so a seventh offset writes into the next
                    // layout's slot 0, or past the table for the last layout (S 006d0eb0); the remake leaves it out
                    if (next >= SlotsPerStack) { s.Problems.Add($"{Path}: layout {index}: more than six offsets, {name} left out"); continue; }
                    offsets[next++] = new Vector3(f.ElementAtOrDefault(0) ?? 0, f.ElementAtOrDefault(1) ?? 0, f.ElementAtOrDefault(2) ?? 0);
                }
                else if (name.StartsWith("good", StringComparison.Ordinal)) s.layoutOfGood[a.Value] = index;
            }
            s.layouts.Add(offsets);
            index++;
        }
        // layouts the count announces without a child: zero offsets, as the table's constructor leaves them [known:
        // ItemPileSlotOffsets_ctor S 006d0c70, vector-constructed for all count + 1 entries in S 006d0eb0]
        while (s.layouts.Count < count + 1) s.layouts.Add(new Vector3[SlotsPerStack]);
        return s;
    }

    static float? Float(string? s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : null;
}
