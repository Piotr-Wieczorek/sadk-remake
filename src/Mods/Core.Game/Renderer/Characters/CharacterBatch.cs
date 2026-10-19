using Core.Game.Rendering.Objects;
using Godot;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// One batch of characters (docs/remake/renderer.md §4.2, §9): a rendering-server MultiMesh of one look's mesh at one level
/// of detail in one region, drawn by one instance in the renderer's scenario, with dense slots (<see cref="DenseSlots{TKey}"/>):
/// a character in view holds a slot, one out of view none (§4.7). Its <see cref="Members"/> are the characters of its look,
/// level and region, drawn or not; it lives as long as it has members. Changes mark it dirty; <see cref="Flush"/> uploads the
/// whole buffer once per frame and sets the box, which only grows while the batch lives.
/// <para>
/// Instance layout: the 3 × 4 transform, <c>COLOR</c> and <c>INSTANCE_CUSTOM</c> (<see cref="CharacterInstance"/>).
/// </para>
/// </summary>
public sealed class CharacterBatch
{
    const int Stride = 12 + 4 + 4;

    readonly DenseSlots<long> slots = new();
    readonly Rid multimesh;
    Rid instance;
    float[] buffer = Array.Empty<float>();
    int capacity;
    bool dirty, reallocate;
    Aabb box;
    bool hasBox;

    public CharacterLook Look { get; }
    public ArrayMesh Mesh { get; }
    public int Level { get; }
    public (int X, int Y) Region { get; }

    /// <summary>
    /// The characters in a slot: those drawn now.
    /// </summary>
    public int Count => slots.Count;

    /// <summary>
    /// The characters of the batch's look, level and region, drawn or not.
    /// </summary>
    public int Members { get; private set; }

    /// <summary>
    /// The world box Godot culls the batch by.
    /// </summary>
    public Aabb Box => box;

    public CharacterBatch(CharacterLook look, ArrayMesh mesh, int level, (int X, int Y) region)
    {
        Look = look;
        Mesh = mesh;
        Level = level;
        Region = region;
        multimesh = RenderingServer.MultimeshCreate();
        RenderingServer.MultimeshSetMesh(multimesh, mesh.GetRid());
    }

    /// <summary>
    /// Counts a character among the members.
    /// </summary>
    public void Join() => Members++;

    /// <summary>
    /// Takes a character out of the members (its slot, if it holds one, is removed separately).
    /// </summary>
    public void Leave() => Members--;

    /// <summary>
    /// Gives a character a slot at the end; returns the slot.
    /// </summary>
    public int Add(long id, in Transform3D transform, Color colour, Color custom)
    {
        int slot = slots.Add(id);
        if (slots.Count > capacity)
        {
            capacity = Math.Max(16, capacity * 2);
            Array.Resize(ref buffer, capacity * Stride);
            reallocate = true;
        }
        WriteTransform(slot, transform);
        WriteData(slot, colour, custom);
        dirty = true;
        return slot;
    }

    /// <summary>
    /// Removes a character; the last instance moves into its slot.
    /// </summary>
    public void Remove(long id)
    {
        var r = slots.Remove(id);
        dirty = true;
        if (r.MovedFrom >= 0) Array.Copy(buffer, r.MovedFrom * Stride, buffer, r.Slot * Stride, Stride);
    }

    public bool Contains(long id) => slots.Contains(id);

    /// <summary>
    /// Changes a character's transform in place.
    /// </summary>
    public void SetTransform(long id, in Transform3D transform)
    {
        if (!slots.TryGetSlot(id, out int slot)) return;
        WriteTransform(slot, transform);
        dirty = true;
    }

    /// <summary>
    /// Changes a character's instance data in place.
    /// </summary>
    public void SetData(long id, Color colour, Color custom)
    {
        if (!slots.TryGetSlot(id, out int slot)) return;
        WriteData(slot, colour, custom);
        dirty = true;
    }

    /// <summary>
    /// Grows the box to hold a world box (a member's, wherever it goes).
    /// </summary>
    public void Grow(Aabb b)
    {
        if (hasBox && box.Encloses(b)) return;
        box = hasBox ? box.Merge(b) : b;
        hasBox = true;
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
            RenderingServer.InstanceSetLayerMask(instance, RenderLayers.Characters);
            RenderingServer.InstanceGeometrySetCastShadowsSetting(instance, RenderingServer.ShadowCastingSetting.On);
        }
        if (!dirty) return false;
        dirty = false;
        if (reallocate)
        {
            RenderingServer.MultimeshAllocateData(multimesh, capacity, RenderingServer.MultimeshTransformFormat.Transform3D, true, true);
            reallocate = false;
        }
        if (capacity > 0) RenderingServer.MultimeshSetBuffer(multimesh, buffer);
        RenderingServer.MultimeshSetVisibleInstances(multimesh, slots.Count);
        if (hasBox) RenderingServer.MultimeshSetCustomAabb(multimesh, box);
        return true;
    }

    /// <summary>
    /// Frees the batch's rendering-server resources.
    /// </summary>
    public void Free()
    {
        if (instance.IsValid) RenderingServer.FreeRid(instance);
        RenderingServer.FreeRid(multimesh);
        instance = default;
    }

    void WriteTransform(int slot, in Transform3D t)
    {
        int o = slot * Stride;
        var b = t.Basis;
        var buf = buffer;
        buf[o] = b.X.X; buf[o + 1] = b.Y.X; buf[o + 2] = b.Z.X; buf[o + 3] = t.Origin.X;
        buf[o + 4] = b.X.Y; buf[o + 5] = b.Y.Y; buf[o + 6] = b.Z.Y; buf[o + 7] = t.Origin.Y;
        buf[o + 8] = b.X.Z; buf[o + 9] = b.Y.Z; buf[o + 10] = b.Z.Z; buf[o + 11] = t.Origin.Z;
    }

    void WriteData(int slot, Color colour, Color custom)
    {
        int o = slot * Stride + 12;
        var buf = buffer;
        buf[o] = colour.R; buf[o + 1] = colour.G; buf[o + 2] = colour.B; buf[o + 3] = colour.A;
        buf[o + 4] = custom.R; buf[o + 5] = custom.G; buf[o + 6] = custom.B; buf[o + 7] = custom.A;
    }
}
