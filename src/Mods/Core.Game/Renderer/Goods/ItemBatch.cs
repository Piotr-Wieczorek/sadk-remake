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

    public ItemVisual Visual { get; }
    public (int X, int Y) Region { get; }

    /// <summary>
    /// The items in a slot.
    /// </summary>
    public int Count => slots.Count;

    public ItemBatch(ItemVisual visual, (int X, int Y) region)
    {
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
        var w = t * Visual.Bounds;
        box = hasBox ? box.Merge(w) : w;
        hasBox = true;
    }
}
