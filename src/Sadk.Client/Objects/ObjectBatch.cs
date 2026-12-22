using System.Buffers;
using Godot;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// One batch (docs/remake/renderer.md §4.2): a rendering-server MultiMesh of one visual's mesh in one region, drawn
/// by one instance in the renderer's scenario. Slots are dense (<see cref="DenseSlots{TKey}"/>): adding takes the next
/// slot, removing moves the last instance into the freed slot. Changes only mark the batch dirty; <see cref="Flush"/>
/// uploads the whole buffer once per frame (region batches are small), draws exactly the used slots and sets the
/// batch's box, so Godot never recomputes it from the instances.
/// <para>
/// Its <see cref="Members"/> are the objects of its visual and region; only those in view hold a slot (renderer.md §4.7),
/// so <see cref="Count"/> can be smaller, and the batch lives as long as it has members.
/// </para>
/// <para>
/// Instance layout (renderer.md §7.4): the 3 × 4 transform, <c>COLOR</c> (rgb owner colour, a level fade; white by
/// default, which leaves the vertex colour as it is) and <c>INSTANCE_CUSTOM</c> (x growth, y fall angle or sway phase,
/// z flags, w free).
/// </para>
/// <para>
/// The far picture (renderer.md §12 "Impostors", <see cref="SetImpostor"/>): a second MultiMesh of the element's picture quad
/// draws the same instances from the same buffer. Godot's visibility ranges (<c>visibility_range_begin/end</c>, measured from
/// the camera to the batch's box centre) leave out the mesh where all of the batch lies beyond its objects' band and the
/// picture where all of it lies nearer; within, the shaders cross-fade each object (<c>objects/common.gdshaderinc</c>,
/// <c>object_far</c>: the band scales with the element's texel size and each object's scale, which the batch keeps the
/// least and the most of).
/// </para>
/// </summary>
public sealed class ObjectBatch
{
    const int Stride = 12 + 4 + 4;

    readonly DenseSlots<ObjectId> slots = new();
    readonly Rid multimesh;
    readonly Rid mesh;
    readonly Aabb meshBounds;
    Rid instance;
    float[] buffer = Array.Empty<float>();
    int capacity;
    bool dirty, reallocate;
    Aabb box;
    bool hasBox;
    // the far picture: its quad mesh, radius and texel size, its MultiMesh and drawing instance, the band's scale and width
    // (sadk_impostor_range), and the least and most scale of the batch's objects
    Rid farMesh, farMultimesh, farInstance;
    float farRadius, farTexel;
    (float Scale, float Width) band;
    float minScale = float.MaxValue, maxScale;
    // the longest of its objects' three axes: how far a far picture's quad reaches (it follows the model's own scales)
    float maxAxis;
    bool rangesDirty;
    // the fog of war (renderer.md §4.5): the blocks its objects stand on, how a place finds them, whether they grew since the
    // batch was last tested, whether the batch is hidden by it, and whether the far picture's range is on
    readonly Func<Vector3, FogOfWar.FogBlockSpan>? blocksOf;
    FogOfWar.FogBlockSpan blocks;
    bool fogHidden, farOn;

    public ObjectVisual Visual { get; }
    public (int X, int Y) Region { get; }

    /// <summary>
    /// A shadow-only copy of a blended element (renderer.md §12, "Blended foliage").
    /// </summary>
    public bool ShadowOnly { get; }

    /// <summary>
    /// The objects in a slot: those drawn now.
    /// </summary>
    public int Count => slots.Count;

    /// <summary>
    /// The objects of the batch's visual and region, drawn or not (renderer.md §4.7).
    /// </summary>
    public int Members { get; private set; }

    /// <summary>
    /// A blended batch got an instance since its last sort, which went to the end of its order.
    /// </summary>
    public bool AddedSinceSort { get; private set; }

    /// <summary>
    /// The world bounds of the batch's instances (it only grows while the batch lives).
    /// </summary>
    public Aabb Box => box;

    /// <summary>
    /// The object in a slot, in drawing order.
    /// </summary>
    public ObjectId this[int slot] => slots[slot];

    /// <summary>
    /// Whether the map objects cast shadows at the shadow quality level (<c>ShadowCasters.Objects</c>, bit 0x4 of the original's
    /// shadow mask: <c>MapObjLayer::RenderWithExternalEffect</c> from <c>CMapRenderer::RenderWithExternalEffect</c> S 006884a0).
    /// Off, a batch casts nothing and a shadow-only copy draws nothing.
    /// </summary>
    public bool ShadowsAllowed
    {
        get => shadowsAllowed;
        set
        {
            if (value == shadowsAllowed) return;
            shadowsAllowed = value;
            if (instance.IsValid) RenderingServer.InstanceGeometrySetCastShadowsSetting(instance, CastSetting);
            if (farInstance.IsValid) RenderingServer.InstanceGeometrySetCastShadowsSetting(farInstance, CastSetting);
        }
    }

    bool shadowsAllowed = true;

    RenderingServer.ShadowCastingSetting CastSetting =>
        !shadowsAllowed ? RenderingServer.ShadowCastingSetting.Off
        : ShadowOnly ? RenderingServer.ShadowCastingSetting.ShadowsOnly
        : Visual.CastsShadow ? RenderingServer.ShadowCastingSetting.On : RenderingServer.ShadowCastingSetting.Off;

    /// <summary>
    /// The batch's render layers: the objects', and the minimap overview's when its element is drawn there
    /// (<see cref="ObjectVisual.InOverview"/>; a shadow-only copy never, the overview has no shadows).
    /// </summary>
    public uint LayerMask => RenderLayers.Objects | (!ShadowOnly && Visual.InOverview ? RenderLayers.Overview : 0u);

    public ObjectBatch(ObjectVisual visual, (int X, int Y) region, bool shadowOnly,
        Func<Vector3, FogOfWar.FogBlockSpan>? blocksOf = null)
    {
        this.blocksOf = blocksOf;
        Visual = visual;
        Region = region;
        ShadowOnly = shadowOnly;
        mesh = shadowOnly ? visual.ShadowMesh : visual.Mesh;
        meshBounds = visual.Bounds;
        multimesh = RenderingServer.MultimeshCreate();
        RenderingServer.MultimeshSetMesh(multimesh, mesh);
    }

    /// <summary>
    /// Whether the batch draws its element's far picture beside its mesh.
    /// </summary>
    public bool HasImpostor => farMultimesh.IsValid;

    /// <summary>
    /// The terrain blocks its objects stood on since it was made (renderer.md §4.5): the block rule of the fog of war at each
    /// place an object joined, was added or moved to. Empty without a way to find them.
    /// </summary>
    public FogOfWar.FogBlockSpan Blocks => blocks;

    /// <summary>
    /// Whether <see cref="Blocks"/> grew since the fog of war last decided the batch (<see cref="SetFogHidden"/>).
    /// </summary>
    public bool FogStale { get; private set; }

    /// <summary>
    /// Whether the fog of war hides the whole batch: no block it covers is drawn as revealed (renderer.md §4.5).
    /// </summary>
    public bool FogHidden => fogHidden;

    /// <summary>
    /// Hides the batch from every view (the main one, the shadows, the mirror, the overview) or shows it again, mesh and far
    /// picture alike, through the rendering server's instance visibility: a hidden batch is not culled, sorted or drawn.
    /// Within a shown batch the shaders hide each object by its own block.
    /// </summary>
    public void SetFogHidden(bool hidden)
    {
        FogStale = false;
        if (hidden == fogHidden) return;
        fogHidden = hidden;
        if (instance.IsValid) RenderingServer.InstanceSetVisible(instance, !hidden);
        if (farInstance.IsValid) RenderingServer.InstanceSetVisible(farInstance, farOn && !hidden);
    }

    /// <summary>
    /// Draws the batch's instances as the element's far picture too (renderer.md §12 "Impostors"): <paramref name="quad"/> is
    /// the picture's mesh (its material holds the atlas), <paramref name="radius"/> how far its quad reaches from the model's
    /// origin in model units (the batch's box grows by it for the picture), <paramref name="texel"/> the model units one
    /// texel of the picture covers.
    /// </summary>
    public void SetImpostor(Rid quad, float radius, float texel)
    {
        if (farMultimesh.IsValid) return;
        farMesh = quad;
        farRadius = radius;
        farTexel = texel;
        farMultimesh = RenderingServer.MultimeshCreate();
        RenderingServer.MultimeshSetMesh(farMultimesh, farMesh);
        reallocate = dirty = rangesDirty = true;
    }

    /// <summary>
    /// The band over which the far picture takes over (the global <c>sadk_impostor_range</c>): an object of scale s changes
    /// from <paramref name="scale"/> × texel × s to <paramref name="width"/> times that; a scale of 0 draws the mesh only. The
    /// ranges are set on the next <see cref="Flush"/>.
    /// </summary>
    public void SetBand(float scale, float width)
    {
        if (band == (scale, width)) return;
        band = (scale, width);
        rangesDirty = true;
    }

    /// <summary>
    /// Counts an object among the batch's members; its box grows to hold it, drawn or not.
    /// </summary>
    public void Join(Transform3D transform)
    {
        Members++;
        Grow(transform);
    }

    /// <summary>
    /// Takes an object out of the members (its slot, if it holds one, is removed separately).
    /// </summary>
    public void Leave() => Members--;

    /// <summary>
    /// Gives an object a slot at the end; returns the slot.
    /// </summary>
    public int Add(ObjectId id, Transform3D transform, Color colour, Color custom)
    {
        int slot = slots.Add(id);
        if (Visual.Blended && !ShadowOnly) AddedSinceSort = true;
        if (slots.Count > capacity)
        {
            capacity = Math.Max(16, capacity * 2);
            Array.Resize(ref buffer, capacity * Stride);
            reallocate = true;
        }
        Write(slot, transform, colour, custom);
        Grow(transform);
        dirty = true;
        return slot;
    }

    /// <summary>
    /// Removes an object; the last instance moves into its slot. Returns the moved object, if any.
    /// </summary>
    public ObjectId? Remove(ObjectId id)
    {
        var r = slots.Remove(id);
        dirty = true;
        if (r.MovedFrom < 0) return null;
        Array.Copy(buffer, r.MovedFrom * Stride, buffer, r.Slot * Stride, Stride);
        return slots[r.Slot];
    }

    /// <summary>
    /// Changes an object's transform and instance data in place.
    /// </summary>
    public void Update(ObjectId id, Transform3D transform, Color colour, Color custom)
    {
        if (!slots.TryGetSlot(id, out int slot)) throw new KeyNotFoundException($"{id} is not in this batch");
        Write(slot, transform, colour, custom);
        Grow(transform);
        dirty = true;
    }

    public bool Contains(ObjectId id) => slots.Contains(id);

    /// <summary>
    /// Orders the instances back to front along a horizontal view direction (Godot x, z), so overlapping blended
    /// instances of one batch blend in the right order (a MultiMesh draws its instances in buffer order). The order
    /// depends only on the direction, not on the position: far objects first along the view direction is back to front
    /// for the map camera's views.
    /// </summary>
    public void SortBackToFront(Vector2 direction)
    {
        if (slots.Count < 2)
        {
            AddedSinceSort = false;
            return;
        }
        // rented: while the view moves, the batches that got instances back are sorted in every frame
        int n = slots.Count;
        var order = ArrayPool<(float Depth, int Slot)>.Shared.Rent(n);
        var ids = ArrayPool<ObjectId>.Shared.Rent(n);
        var copy = ArrayPool<float>.Shared.Rent(n * Stride);
        BackToFront(buffer.AsSpan(0, n * Stride), direction, order.AsSpan(0, n));
        for (int i = 0; i < n; i++)
        {
            ids[i] = slots[order[i].Slot];
            Array.Copy(buffer, order[i].Slot * Stride, copy, i * Stride, Stride);
        }
        Array.Copy(copy, buffer, n * Stride);
        slots.Clear();
        for (int i = 0; i < n; i++) slots.Add(ids[i]);
        ArrayPool<float>.Shared.Return(copy);
        ArrayPool<ObjectId>.Shared.Return(ids);
        ArrayPool<(float Depth, int Slot)>.Shared.Return(order);
        dirty = true;
        AddedSinceSort = false;
    }

    /// <summary>
    /// The slots of <paramref name="instances"/> (the batch's instance layout) back to front along a horizontal view direction
    /// into <paramref name="order"/>, one entry per instance: the largest depth first, equal depths in slot order.
    /// </summary>
    public static void BackToFront(ReadOnlySpan<float> instances, Vector2 direction, Span<(float Depth, int Slot)> order)
    {
        for (int s = 0; s < order.Length; s++)
            order[s] = (instances[s * Stride + 3] * direction.X + instances[s * Stride + 11] * direction.Y, s);
        order.Sort(static (a, b) => b.Depth.CompareTo(a.Depth) is var c && c != 0 ? c : a.Slot.CompareTo(b.Slot));
    }

    /// <summary>
    /// Uploads a changed batch; makes its drawing instance in the scenario on first use. True when it uploaded.
    /// </summary>
    public bool Flush(Rid scenario)
    {
        if (!instance.IsValid)
        {
            instance = RenderingServer.InstanceCreate2(multimesh, scenario);
            RenderingServer.InstanceSetLayerMask(instance, LayerMask);
            RenderingServer.InstanceGeometrySetCastShadowsSetting(instance, CastSetting);
            if (fogHidden) RenderingServer.InstanceSetVisible(instance, false);
        }
        if (farMultimesh.IsValid && !farInstance.IsValid)
        {
            farInstance = RenderingServer.InstanceCreate2(farMultimesh, scenario);
            RenderingServer.InstanceSetLayerMask(farInstance, RenderLayers.Objects);
            RenderingServer.InstanceGeometrySetCastShadowsSetting(farInstance, CastSetting);
            RenderingServer.InstanceSetVisible(farInstance, farOn && !fogHidden);
        }
        if (dirty)
        {
            if (reallocate)
            {
                RenderingServer.MultimeshAllocateData(multimesh, capacity, RenderingServer.MultimeshTransformFormat.Transform3D, true, true);
                if (farMultimesh.IsValid)
                    RenderingServer.MultimeshAllocateData(farMultimesh, capacity, RenderingServer.MultimeshTransformFormat.Transform3D, true, true);
                reallocate = false;
            }
            RenderingServer.MultimeshSetBuffer(multimesh, buffer);
            RenderingServer.MultimeshSetVisibleInstances(multimesh, slots.Count);
            if (hasBox) RenderingServer.MultimeshSetCustomAabb(multimesh, box);
            if (farMultimesh.IsValid)
            {
                RenderingServer.MultimeshSetBuffer(farMultimesh, buffer);
                RenderingServer.MultimeshSetVisibleInstances(farMultimesh, slots.Count);
                if (hasBox) RenderingServer.MultimeshSetCustomAabb(farMultimesh, box.Grow(farRadius * maxAxis));
            }
        }
        if (rangesDirty) SetRanges();
        bool uploaded = dirty;
        dirty = false;
        return uploaded;
    }

    // what the visibility ranges add to the box's half diagonal: the mirror's camera, which measures from below the water,
    // finds the objects farther than the main camera, which places the band (the remake's own)
    const float RangeSlack = 60f;

    // Godot's visibility ranges for the mesh and the picture (renderer.md §12 "Impostors"): measured from the camera to the box
    // centre, so widened by the box's half diagonal, within which every object's own distance lies
    void SetRanges()
    {
        rangesDirty = false;
        if (!instance.IsValid) return;
        bool on = farInstance.IsValid && band.Scale > 0f && farTexel > 0f && maxScale > 0f;
        float reach = (hasBox ? box.Size.Length() * 0.5f : 0f) + RangeSlack;
        float start = band.Scale * farTexel * minScale, end = band.Scale * farTexel * maxScale * band.Width;
        RenderingServer.InstanceGeometrySetVisibilityRange(instance, 0f, on ? end + reach : 0f, 0f, 0f,
            RenderingServer.VisibilityRangeFadeMode.Disabled);
        farOn = on;
        if (!farInstance.IsValid) return;
        RenderingServer.InstanceSetVisible(farInstance, on && !fogHidden);
        if (on)
            RenderingServer.InstanceGeometrySetVisibilityRange(farInstance, MathF.Max(0f, start - reach), 0f, 0f, 0f,
                RenderingServer.VisibilityRangeFadeMode.Disabled);
    }

    /// <summary>
    /// Frees the batch's rendering-server resources.
    /// </summary>
    public void Free()
    {
        if (instance.IsValid) RenderingServer.FreeRid(instance);
        RenderingServer.FreeRid(multimesh);
        instance = default;
        if (farInstance.IsValid) RenderingServer.FreeRid(farInstance);
        if (farMultimesh.IsValid) RenderingServer.FreeRid(farMultimesh);
        farInstance = farMultimesh = default;
    }

    void Write(int slot, Transform3D t, Color colour, Color custom)
    {
        int o = slot * Stride;
        var b = t.Basis;
        buffer[o] = b.X.X; buffer[o + 1] = b.Y.X; buffer[o + 2] = b.Z.X; buffer[o + 3] = t.Origin.X;
        buffer[o + 4] = b.X.Y; buffer[o + 5] = b.Y.Y; buffer[o + 6] = b.Z.Y; buffer[o + 7] = t.Origin.Y;
        buffer[o + 8] = b.X.Z; buffer[o + 9] = b.Y.Z; buffer[o + 10] = b.Z.Z; buffer[o + 11] = t.Origin.Z;
        buffer[o + 12] = colour.R; buffer[o + 13] = colour.G; buffer[o + 14] = colour.B; buffer[o + 15] = colour.A;
        buffer[o + 16] = custom.R; buffer[o + 17] = custom.G; buffer[o + 18] = custom.B; buffer[o + 19] = custom.A;
    }

    // The batch's box only grows: an object that moves or goes keeps it (never too small, rebuilt with the batch).
    void Grow(Transform3D t)
    {
        if (blocksOf is not null && blocks.Add(blocksOf(t.Origin))) FogStale = true;
        float scale = MathF.Max(t.Basis.X.Length(), t.Basis.Y.Length());
        maxAxis = MathF.Max(maxAxis, MathF.Max(scale, t.Basis.Z.Length()));
        if (scale < minScale || scale > maxScale)
        {
            minScale = MathF.Min(minScale, scale);
            maxScale = MathF.Max(maxScale, scale);
            rangesDirty = true;
        }
        var b = WorldBoxes.Transformed(t, meshBounds);
        if (hasBox && box.Encloses(b)) return;
        box = hasBox ? box.Merge(b) : b;
        hasBox = true;
        rangesDirty = true;
    }
}
