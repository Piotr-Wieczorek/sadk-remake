using Godot;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// The drawn parts of one building type on one building's node: the type's skeleton (bones at their rest pose, the
/// clips' targets) with the LOD part mesh instances bound to it. A building has one set, and a second for its upgrade's
/// target while one runs. Whole, they draw with the type's materials of the building's colour slot, shared by every building
/// in it (<see cref="BuildingPart.WholeWith"/>); cut, with copies of the cut materials of their own while the cut lasts. No
/// instance uniforms: Godot reserves 16 slots of its global shader buffer for every instance with one, and the
/// compatibility renderer's buffer holds 4096 (renderer.md §7.4).
/// </summary>
sealed class BuildingParts
{
    public BuildingVisual Visual { get; }
    public Node3D Holder { get; }
    public Skeleton3D? Skeleton { get; }
    public IReadOnlyList<MeshInstance3D> Lods => lods;

    readonly List<MeshInstance3D> lods = new();
    float colourOffset;
    float? cut;
    float cutSide = 1;
    // per LOD part the copies of its cut materials this building draws with while it is cut; null while it is whole
    Material[]?[]? cutCopies;

    /// <param name="visual">the type</param>
    /// <param name="holder">the node the parts go under (the building's node, or its upgrade holder)</param>
    public BuildingParts(BuildingVisual visual, Node3D holder)
    {
        Visual = visual;
        Holder = holder;
        // the parts hang under the skeleton (bound or not), so hiding it hides them; a type without one gets a plain node
        if (visual.Skeleton is { } s && !visual.Ruin)
        {
            var sk = new Skeleton3D { Name = BuildingNode.SkeletonName };
            foreach (var b in s.Bones)
            {
                // Godot needs unique bone names; a skeleton holding a name twice (six shipped ones do) keeps the first
                // under it, which is the one the original finds by name (clips, binds, MILFLAG), and the second as
                // "<name>#<index>", so the indices stay the file's
                int i = sk.AddBone(sk.FindBone(b.Name) < 0 ? b.Name : $"{b.Name}#{sk.GetBoneCount()}");
                if (b.Parent >= 0) sk.SetBoneParent(i, b.Parent);
                sk.SetBoneRest(i, BuildingVisuals.ToGodot(b.Local));
            }
            sk.ResetBonePoses();
            Skeleton = sk;
            Container = sk;
        }
        else Container = new Node3D { Name = "Parts" };
        holder.AddChild(Container);
        for (int i = 0; i < visual.Parts.Count; i++)
        {
            var part = visual.Parts[i];
            var mi = new MeshInstance3D
            {
                Name = i == 0 ? (visual.Ruin ? "Ruin" : "House") : $"LOD{i - 1}", Mesh = part.Mesh, Layers = RenderLayers.Buildings,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On, Visible = i == 0,
            };
            Container.AddChild(mi);
            if (part.Skin is not null && Skeleton is not null)
            {
                mi.Skin = part.Skin;
                mi.Skeleton = "..";
            }
            lods.Add(mi);
        }
        Apply();
    }

    /// <summary>
    /// Whether the parts cast shadows (the building layer's shadow mask bit, <c>ShadowCasters.Buildings</c>).
    /// </summary>
    public GeometryInstance3D.ShadowCastingSetting CastShadow
    {
        set
        {
            foreach (var mi in lods) mi.CastShadow = value;
        }
    }

    /// <summary>
    /// The node the parts hang under: the skeleton, or a plain node for a type without one.
    /// </summary>
    public Node3D Container { get; }

    /// <summary>
    /// The colour-map offset of the building's slot.
    /// </summary>
    public float ColourOffset
    {
        get => colourOffset;
        set
        {
            colourOffset = value;
            Apply();
        }
    }

    /// <summary>
    /// Whether the parts are drawn.
    /// </summary>
    public bool Visible
    {
        get => Container.Visible;
        set => Container.Visible = value;
    }

    /// <summary>
    /// Draws the parts whole (null) or cut at a height above the base in model space: <paramref name="side"/> 1 keeps
    /// what lies below the cut (a building rising), −1 what lies above (the old building of an upgrade).
    /// </summary>
    public void SetCut(float? height, float side)
    {
        if (cut == height && cutSide == side) return;
        bool switched = cut.HasValue != height.HasValue;
        cut = height;
        cutSide = side;
        if (switched) Apply();
        else SetUniforms();
    }

    /// <summary>
    /// The LOD switch: part 0 up to the start of part 1, and so on (<see cref="BuildingRules.LodStart"/>); a margin makes
    /// the switch keep its side over that distance (Godot's visibility range margins without a fade).
    /// </summary>
    public void SetLod(BuildingLodMode mode, float lodBias, float lodScale, float objectDetails, float margin)
    {
        for (int i = 0; i < lods.Count; i++)
        {
            var mi = lods[i];
            mi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
            float begin = 0, end = 0;
            bool on;
            switch (mode)
            {
                case BuildingLodMode.LastPart:
                    on = i == lods.Count - 1;
                    break;
                case BuildingLodMode.ByDistance or BuildingLodMode.ByDistanceSmooth:
                    begin = BuildingRules.LodStart(lodBias, lodScale, objectDetails, i);
                    end = i + 1 < lods.Count ? BuildingRules.LodStart(lodBias, lodScale, objectDetails, i + 1) : 0;
                    on = !float.IsPositiveInfinity(begin);
                    if (float.IsPositiveInfinity(end)) end = 0;
                    break;
                default:
                    on = i == 0;
                    break;
            }
            mi.Visible = on;
            mi.VisibilityRangeBegin = on ? begin : 0;
            mi.VisibilityRangeEnd = on ? end : 0;
            float m = mode == BuildingLodMode.ByDistanceSmooth ? margin : 0;
            mi.VisibilityRangeBeginMargin = begin > 0 ? m : 0;
            mi.VisibilityRangeEndMargin = end > 0 ? m : 0;
        }
    }

    // the surfaces' materials: the slot's shared ones while whole (a ruin's have no slot), the building's own copies while cut
    void Apply()
    {
        if (!cut.HasValue) cutCopies = null;
        for (int i = 0; i < lods.Count; i++)
        {
            var part = Visual.Parts[i];
            var set = cut.HasValue ? CutSet(i) : Visual.Ruin ? part.Whole : part.WholeWith(colourOffset);
            for (int s = 0; s < set.Length && s < lods[i].Mesh.GetSurfaceCount(); s++) lods[i].SetSurfaceOverrideMaterial(s, set[s]);
        }
        SetUniforms();
    }

    Material[] CutSet(int part)
    {
        cutCopies ??= new Material[]?[lods.Count];
        return cutCopies[part] ??= Visual.Parts[part].Cut.Select(m => m is ShaderMaterial sm ? (Material)sm.Duplicate() : m).ToArray();
    }

    // the cut copies' values: the slot's colour-map offset, the plane and the side kept
    void SetUniforms()
    {
        if (cut is not { } h || cutCopies is null) return;
        foreach (var set in cutCopies)
            foreach (var m in set ?? Array.Empty<Material>())
            {
                if (m is not ShaderMaterial sm) continue;
                if (!Visual.Ruin) sm.SetShaderParameter(ColourMapOffsetName, colourOffset);
                sm.SetShaderParameter(CutHeightName, h);
                sm.SetShaderParameter(CutSideName, cutSide);
            }
    }

    // the cut uniforms' names, made once: a rising building sets them as it grows, and a string passed as a StringName makes
    // a new native name per call
    static readonly StringName ColourMapOffsetName = "color_map_offset", CutHeightName = "cut_height", CutSideName = "cut_side";

    /// <summary>
    /// Takes the parts off the holder and frees them.
    /// </summary>
    public void Free()
    {
        if (GodotObject.IsInstanceValid(Container))
        {
            Container.GetParent()?.RemoveChild(Container);
            Container.QueueFree();
        }
        lods.Clear();
    }
}
