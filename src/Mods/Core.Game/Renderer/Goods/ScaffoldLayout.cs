using Godot;

namespace Core.Game.Rendering.Goods;

/// <summary>
/// The material pile of a construction site (<c>ai::render::BuildingScaffold</c>, world-objects-rendering.md §3.3), as the
/// original lays it out. The pile stands at the building's anchor x and halfway between the anchor's and the entrance
/// flag's cell centres in z, on the ground, with no rotation (<c>S2CG::Building::Update</c> S 006abcf0: <c>0.5 × (anchor +
/// flag)</c>, then x replaced by the anchor's, disassembly S 006abdec–S 006abe1a; <c>BuildingScaffold::SetPosition</c>
/// S 006d7d70). It is rebuilt whenever the site's stock changes (<c>RebuildIfSourceChanged</c> S 006d82f0): one stack per
/// good with a count above 0 in the stock map's order (<c>BuildStacks</c> S 006d8240), each of <c>count</c> items.
/// </summary>
public static class ScaffoldLayout
{
    /// <summary>
    /// The items per column (<c>LayoutItems</c> S 006d8070: the eighth item of a column starts the next).
    /// </summary>
    public const int ColumnHeight = 8;

    /// <summary>
    /// The spacing factor on an item type's size (S 006d8070: 1.05).
    /// </summary>
    public const float Spacing = 1.05f;

    /// <summary>
    /// The pile's origin in Godot's axes from the anchor's and the entrance flag's cell centres: the anchor's x, the middle of
    /// both in z (the original's y is replaced by the ground anyway).
    /// </summary>
    public static Vector3 Origin(Vector3 anchor, Vector3 flag) => new(anchor.X, 0.5f * (anchor.Y + flag.Y), 0.5f * (anchor.Z + flag.Z));

    /// <summary>
    /// <c>BuildingScaffold::LayoutItems</c> S 006d8070: per stack (a good's size and count) the positions of its items. A stack
    /// starts on the ground at <c>pos</c>; items 1 to 7 of a column each rise by <c>step.y</c> (<c>step</c> = size × 1.05);
    /// after the eighth <c>pos.x</c> moves back by <c>step.x</c> and only the item's x follows it, so the next column starts at
    /// the height of the previous column's top item; after each stack <c>pos.x</c> moves back once more, and the next stack
    /// starts on the ground again. Positions are Godot's (the original's x is Godot's x).
    /// </summary>
    public static List<Vector3[]> Layout(Vector3 origin, IReadOnlyList<(Vector3 Size, int Count)> stacks, Func<float, float, float> ground)
    {
        var result = new List<Vector3[]>(stacks.Count);
        var pos = origin;
        foreach (var (size, count) in stacks)
        {
            var step = size * Spacing;
            pos.Y = ground(pos.X, pos.Z);
            var item = pos;
            var items = new Vector3[Math.Max(0, count)];
            int inColumn = 0;
            for (int i = 0; i < items.Length; i++)
            {
                items[i] = item;
                if (inColumn < ColumnHeight - 1)
                {
                    inColumn++;
                    item.Y += step.Y;
                }
                else
                {
                    inColumn = 0;
                    pos.X -= step.X;
                    pos.Y = ground(pos.X, pos.Z);
                    item.X = pos.X;
                }
            }
            pos.X -= step.X;
            result.Add(items);
        }
        return result;
    }
}
