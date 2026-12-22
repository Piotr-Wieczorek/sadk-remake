using Core.Game.Rendering.Objects;
using Godot;

namespace Core.Game.Rendering.Goods;

/// <summary>
/// One batch of goods (renderer.md §4.2, §14): a rendering-server MultiMesh of one item type in one region with dense slots
/// (<see cref="DenseSlots{TKey}"/>), drawn by one instance in the renderer's scenario. The instance data is the transform
/// alone. Changes mark it dirty; <see cref="Flush"/> uploads the whole buffer once per frame and sets the box, which only
/// grows while the batch lives.
/// </summary>
public sealed class ItemBatch
{
    const int Stride = 12;

    readonly DenseSlots<long> slots = new();
    readonly Rid multimesh;
    Rid instance;
    float[] buffer = Array.Empty<float>();
    int capacity;
    bool dirty, reallocate;
    Aabb box;
    bool hasBox;
    // the fog of war (renderer.md §4.5): how a place finds its blocks, the blocks its items lay on, whether the batch is hidden
    readonly Func<Vector3, FogOfWar.FogBlockSpan>? blocksOf;
    FogOfWar.FogBlockSpan blocks;
    bool fogHidden;

    public ItemVisual Visual { get; }
    public (int X, int Y) Region { get; private set; }

    /// <summary>
    /// The items in a slot.
    /// </summary>
    public int Count => slots.Count;

    /// <summary>
    /// The terrain blocks its items lay on since it was made, by the fog of war's block rule (renderer.md §4.5).
    /// </summary>
    public FogOfWar.FogBlockSpan Blocks => blocks;

    /// <summary>
    /// Whether <see cref="Blocks"/> grew since the fog of war last decided the batch.
    /// </summary>
    public bool FogStale { get; private set; }

    /// <summary>
    /// Whether the fog of war hides the whole batch.
    /// </summary>
    public bool FogHidden => fogHidden;

    /// <summary>
    /// Hides the batch from every view, shadows included, or shows it again (the rendering server's instance visibility); within
    /// a shown batch the item shader hides each item by its own block.
    /// </summary>
    public void SetFogHidden(bool hidden)
    {
        FogStale = false;
        if (hidden == fogHidden) return;
        fogHidden = hidden;
        if (instance.IsValid) RenderingServer.InstanceSetVisible(instance, !hidden);
    }

    public ItemBatch(ItemVisual visual, (int X, int Y) region, Func<Vector3, FogOfWar.FogBlockSpan>? blocksOf = null)
    {
        this.blocksOf = blocksOf;
        Visual = visual;
        Region = region;
        multimesh = RenderingServer.MultimeshCreate();
        RenderingServer.MultimeshSetMesh(multimesh, visual.Mesh);
    }

    public void Add(long id, Transform3D t)
    {
        int slot = slots.Add(id);
        if (slots.Count > capacity)
        {
            capacity = Math.Max(16, capacity * 2);
            Array.Resize(ref buffer, capacity * Stride);
            reallocate = true;
        }
        Write(slot, t);
        dirty = true;
    }

    public void Remove(long id)
    {
        var r = slots.Remove(id);
        dirty = true;
        if (r.MovedFrom >= 0) Array.Copy(buffer, r.MovedFrom * Stride, buffer, r.Slot * Stride, Stride);
    }

    public void SetTransform(long id, Transform3D t)
    {
        if (!slots.TryGetSlot(id, out int slot)) return;
        Write(slot, t);
        dirty = true;
    }

    /// <summary>
    /// Uploads a changed batch; makes its drawing instance on first use. True when it uploaded.
    /// </summary>
    public bool Flush(Rid scenario)
    {
        if (!instance.IsValid)
        {
            instance = RenderingServer.InstanceCreate2(multimesh, scenario);
            RenderingServer.InstanceSetLayerMask(instance, RenderLayers.Objects);
            // items are shadow casters of the scene (rendering.md §4.1 step 9)
            RenderingServer.InstanceGeometrySetCastShadowsSetting(instance, RenderingServer.ShadowCastingSetting.On);
            if (fogHidden) RenderingServer.InstanceSetVisible(instance, false);
        }
        if (!dirty) return false;
        dirty = false;
        if (reallocate)
        {
            RenderingServer.MultimeshAllocateData(multimesh, capacity, RenderingServer.MultimeshTransformFormat.Transform3D);
            reallocate = false;
        }
        RenderingServer.MultimeshSetBuffer(multimesh, buffer);
        RenderingServer.MultimeshSetVisibleInstances(multimesh, slots.Count);
        if (hasBox) RenderingServer.MultimeshSetCustomAabb(multimesh, box);
        return true;
    }

    /// <summary>
    /// The emptied batch is set aside for its visual's next region (<see cref="Reuse"/>): hidden, with no place of its own.
    /// It keeps its multimesh and its instance, since freeing an instance between two frames makes the renderer bring every
    /// changed instance up to date first, which costs a frame's worth of time in a busy match.
    /// </summary>
    public void Park()
    {
        blocks = default;
        box = default;
        hasBox = false;
        FogStale = false;
        fogHidden = false;
        if (instance.IsValid) RenderingServer.InstanceSetVisible(instance, false);
    }

    /// <summary>
    /// A parked batch takes a region; its items follow (<see cref="Add"/>).
    /// </summary>
    public void Reuse((int X, int Y) region)
    {
        Region = region;
        if (instance.IsValid) RenderingServer.InstanceSetVisible(instance, true);
    }

    public void Free()
    {
        if (instance.IsValid) RenderingServer.FreeRid(instance);
        RenderingServer.FreeRid(multimesh);
        instance = default;
    }

    void Write(int slot, Transform3D t)
    {
        int o = slot * Stride;
        var b = t.Basis;
        buffer[o] = b.X.X; buffer[o + 1] = b.Y.X; buffer[o + 2] = b.Z.X; buffer[o + 3] = t.Origin.X;
        buffer[o + 4] = b.X.Y; buffer[o + 5] = b.Y.Y; buffer[o + 6] = b.Z.Y; buffer[o + 7] = t.Origin.Y;
        buffer[o + 8] = b.X.Z; buffer[o + 9] = b.Y.Z; buffer[o + 10] = b.Z.Z; buffer[o + 11] = t.Origin.Z;
        if (blocksOf is not null && blocks.Add(blocksOf(t.Origin))) FogStale = true;
        var w = WorldBoxes.Transformed(t, Visual.Bounds);
        box = hasBox ? box.Merge(w) : w;
        hasBox = true;
    }
}
