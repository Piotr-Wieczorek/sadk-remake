using Godot;

namespace Core.Game.Rendering.Goods;

/// <summary>
/// What a stack's slot transforms are computed from: the size of the item type that opens the stack (its mesh bounds), the
/// six offsets of the good's layout and the layouts' distance (<see cref="ItemSettings"/>).
/// </summary>
public readonly record struct PileShape(Vector3 Size, Vector3[] Offsets, float Distance);

/// <summary>
/// The goods lying at one flag (<c>ai::render::ItemPile</c>, 0x9b4 bytes, one per logic flag; world-objects-rendering.md
/// §3.2): six stacks around the flag, stack <c>d</c> in direction <c>d × 60°</c>, each holding up to six items of one good
/// in its six slots. Only the presentation: the simulation's flag stacks (<c>NNet::Flag</c>, streets-transport.md §2.2) are
/// another structure, and this one is driven by the order of the attach and detach events (<c>PackagePile</c>), as the
/// original's is by its callbacks. Items are keyed by a <c>long</c> (the layer's item id), their good by an <c>int</c> key.
/// <para>
/// The pile moves items only where the original writes their world matrix itself: <see cref="Remove"/> shifts the items
/// above down and gives the removed one the top slot's transform; every other placement is the caller's
/// (<see cref="SlotTransform"/>, <c>ApplySlotTransform</c> S 006ce970).
/// </para>
/// </summary>
public sealed class ItemPile
{
    /// <summary>
    /// Stacks per pile and slots per stack (S 006ce8d0).
    /// </summary>
    public const int Stacks = 6, Slots = ItemSettings.SlotsPerStack;

    /// <summary>
    /// A stack's direction step in radians: 60° (<c>AddItem</c> S 006cece0: π / 180 × 60 = 1.0471976).
    /// </summary>
    public const float DirectionStep = 1.0471976f;

    // a free stack's key (S 006ce8d0)
    const int Free = -1;

    readonly int[] keys = Enumerable.Repeat(Free, Stacks).ToArray();
    readonly long?[,] items = new long?[Stacks, Slots];
    readonly Transform3D[,] slotTransforms = new Transform3D[Stacks, Slots];
    readonly Dictionary<long, Transform3D> transforms = new();

    /// <summary>
    /// The flag's cell centre (<c>TerrainGrid::CellToWorldPos</c> S 00687790: the cell's centre vertex), Godot axes.
    /// </summary>
    public Vector3 Origin { get; }

    /// <summary>
    /// The ground height at a Godot (x, z) (<c>TerrainGrid::SampleHeightAndNormal</c>).
    /// </summary>
    public Func<float, float, float> Ground { get; }

    /// <summary>
    /// Added minus removed (<c>itemCount</c>, +0x08), counting items that found no place and removals of items in no stack, as
    /// the original does.
    /// </summary>
    public int ItemCount { get; private set; }

    /// <summary>
    /// The refined look: an item moved by <see cref="Merge"/> takes its new slot's transform. The original's merge removes the
    /// item from the later stack (which gives it that stack's top transform) and adds it to the earlier one without moving it,
    /// so it stays drawn where the later stack's top was (<c>MergeStacks</c> S 006cee50) [quirk: presentation only].
    /// </summary>
    public bool PlaceMergedItems { get; set; }

    /// <summary>
    /// An item's transform now (the layer's), which <see cref="Merge"/> hands to <see cref="Remove"/>; without it the item's
    /// slot transform.
    /// </summary>
    public Func<long, Transform3D?>? Current { get; set; }

    public ItemPile(Vector3 origin, Func<float, float, float> ground)
    {
        Origin = origin;
        Ground = ground;
    }

    /// <summary>
    /// The good key of a stack, -1 when free.
    /// </summary>
    public int KeyOf(int stack) => keys[stack];

    /// <summary>
    /// The item in a slot, or null.
    /// </summary>
    public long? ItemAt(int stack, int slot) => items[stack, slot];

    /// <summary>
    /// A slot's transform, computed when its stack was opened.
    /// </summary>
    public Transform3D SlotTransform(int stack, int slot) => slotTransforms[stack, slot];

    /// <summary>
    /// The transforms the pile wrote for its items (<see cref="Remove"/>): the caller reads and clears them.
    /// </summary>
    public IReadOnlyDictionary<long, Transform3D> Written => transforms;

    // the same, as the dictionary: enumerated without boxing its enumerator (the item layer after every pile change)
    internal Dictionary<long, Transform3D> WrittenMap => transforms;

    /// <summary>
    /// Forgets the written transforms.
    /// </summary>
    public void ClearWritten() => transforms.Clear();

    /// <summary>
    /// The stack and slot that hold an item (<c>FindItem</c>), or false.
    /// </summary>
    public bool TryFind(long item, out int stack, out int slot)
    {
        for (stack = 0; stack < Stacks; stack++)
            for (slot = 0; slot < Slots; slot++)
                if (items[stack, slot] == item) return true;
        stack = slot = -1;
        return false;
    }

    /// <summary>
    /// <c>ItemPile::AddItem(item, alreadyMerged)</c> S 006cece0: the first stack of the item's key whose slot 5 is empty takes it
    /// in its first empty slot; else the first free stack opens with it in slot 0 and its slot transforms are computed from
    /// <paramref name="shape"/> (<see cref="ComputeStackTransforms"/>); else, unless already merged, the stacks are merged
    /// (<see cref="Merge"/>) and the search repeats once. The item count grows in every case. Returns the stack's direction in
    /// radians (<c>d × 1.0471976</c>), 0 when it found no place.
    /// </summary>
    public float Add(long item, int key, Func<PileShape> shape, bool alreadyMerged = false) =>
        Add(item, key, static s => s(), shape, alreadyMerged);

    /// <summary>
    /// <see cref="Add(long, int, Func{PileShape}, bool)"/> with the shape worked out from a state (<c>shape(state)</c>, only when a
    /// stack opens): the item layer adds an item at every flag of its way, and a closure over the item would be made each time.
    /// </summary>
    public float Add<TState>(long item, int key, Func<TState, PileShape> shape, TState state, bool alreadyMerged = false)
    {
        while (true)
        {
            for (int d = 0; d < Stacks; d++)
            {
                if (keys[d] != key || items[d, Slots - 1] is not null) continue;
                for (int s = 0; s < Slots; s++)
                    if (items[d, s] is null)
                    {
                        items[d, s] = item;
                        ItemCount++;
                        return d * DirectionStep;
                    }
            }
            for (int d = 0; d < Stacks; d++)
            {
                if (keys[d] != Free) continue;
                keys[d] = key;
                items[d, 0] = item;
                ComputeStackTransforms(d, shape(state));
                ItemCount++;
                return d * DirectionStep;
            }
            if (alreadyMerged)
            {
                ItemCount++;
                return 0;
            }
            Merge(shape, state);
            alreadyMerged = true;
        }
    }

    /// <summary>
    /// <c>ItemPile::RemoveItem</c> S 006ceb50: in the first stack of the item's key that holds it, every item above moves down a
    /// slot and takes that slot's transform; slot 5 empties; the removed item takes the transform of the highest slot that was
    /// occupied, or keeps its own when it was the top one (<see cref="Written"/>); a stack with no item left is freed. The item
    /// count drops whether or not the item was found. Returns the stack's direction, 0 when the item was in no stack.
    /// </summary>
    public float Remove(long item, int key, Transform3D current)
    {
        ItemCount--;
        for (int d = 0; d < Stacks; d++)
        {
            if (keys[d] != key) continue;
            int slot = -1;
            for (int s = 0; s < Slots; s++)
                if (items[d, s] == item) { slot = s; break; }
            if (slot < 0) continue;
            var saved = current;
            for (int k = slot; k < Slots - 1; k++)
            {
                items[d, k] = items[d, k + 1];
                if (items[d, k] is { } moved)
                {
                    transforms[moved] = slotTransforms[d, k];
                    saved = slotTransforms[d, k + 1];
                }
            }
            items[d, Slots - 1] = null;
            transforms[item] = saved;
            bool empty = true;
            for (int s = 0; s < Slots; s++)
                if (items[d, s] is not null) { empty = false; break; }
            if (empty) keys[d] = Free;
            return d * DirectionStep;
        }
        return 0;
    }

    /// <summary>
    /// <c>ai::render::ItemPile::MergeStacks</c> S 006cee50: for each used stack whose slot 5 is empty, while a later stack of
    /// the same key exists, its slot-0 item moves into this one (removed, then added).
    /// </summary>
    public void Merge(Func<PileShape> shape) => Merge(static s => s(), shape);

    /// <summary>
    /// <see cref="Merge(Func{PileShape})"/> with the shape worked out from a state, as <see cref="Add{TState}"/> takes it.
    /// </summary>
    public void Merge<TState>(Func<TState, PileShape> shape, TState state)
    {
        for (int d = 0; d < Stacks; d++)
        {
            if (keys[d] == Free) continue;
            bool noDonor = false;
            while (items[d, Slots - 1] is null && !noDonor)
            {
                noDonor = true;
                for (int e = d + 1; e < Stacks; e++)
                {
                    if (keys[e] != keys[d] || items[e, 0] is not { } item) continue;
                    var at = transforms.TryGetValue(item, out var t) ? t : Current?.Invoke(item) ?? slotTransforms[e, 0];
                    Remove(item, keys[d], at);
                    Add(item, keys[d], shape, state);
                    if (PlaceMergedItems && TryFind(item, out int ns, out int nl)) transforms[item] = slotTransforms[ns, nl];
                    noDonor = false;
                    break;
                }
            }
        }
    }

    /// <summary>
    /// <c>ComputeStackTransforms</c> S 006ce9c0 for stack <paramref name="stack"/>, in the original's axes with <c>R</c> its
    /// rotation about y by <c>d × 60°</c> (factor 0.017453292): <c>base = cell + R (0, 0, distance + size.z)</c> on the
    /// ground, slot <c>i</c> = rotation <c>R</c> at <c>base + R (offset[i] ∘ size)</c>. In Godot's axes (z negated) the
    /// original's turn by <c>a</c> is a turn by <c>−a</c> and a vector's z is negated before it.
    /// </summary>
    public void ComputeStackTransforms(int stack, PileShape shape)
    {
        float angle = stack * 60 * 0.017453292f;
        var basis = new Basis(Vector3.Up, -angle);
        var size = shape.Size;
        var b = Origin + basis * new Vector3(0, 0, -(shape.Distance + size.Z));
        b.Y = Ground(b.X, b.Z);
        for (int i = 0; i < Slots; i++)
        {
            var o = i < shape.Offsets.Length ? shape.Offsets[i] : Vector3.Zero;
            slotTransforms[stack, i] = new Transform3D(basis, b + basis * new Vector3(o.X * size.X, o.Y * size.Y, -o.Z * size.Z));
        }
    }
}
