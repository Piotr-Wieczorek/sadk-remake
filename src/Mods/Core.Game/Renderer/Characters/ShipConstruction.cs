namespace Core.Game.Rendering.Characters;

/// <summary>
/// How the original draws a ship still on the slipway (sadk-resurrected docs/sim/animation-models.md §3.17, navy.md §3.3):
/// while either remaining-work value is above 0 the ship is unfinished (<c>S2CG::Ship +0xd4</c>, written each tick by
/// <c>Ship::Update</c> S 006a54c0). The frame mesh (<c>ships.xml &lt;Ship frame&gt;</c>) grows subset by subset with the frame
/// phase (<see cref="FrameStage"/>), drawn by <c>ShipMgr::RenderVisibleShips</c> S 00697e70 for each visible unfinished ship;
/// the hull rises out of the water with the main phase behind a horizontal clip plane (<see cref="Clip"/>,
/// <see cref="CutHeight"/>, <c>Ship::BeginRender</c> S 006a4ae0). No swell, no status mesh while unfinished
/// (<c>Ship::UpdateVisuals</c> S 006a5cc0). Presentation only: nothing here feeds the simulation.
/// </summary>
public static class ShipConstruction
{
    /// <summary>
    /// The count of frame subsets drawn (<c>Ship::GetFrameSubsetStart</c> S 006a4c20 picks
    /// <c>frameSubsetStart[k]</c> primitives, the cumulative primitive counts of the subsets before <c>k</c>, so subsets
    /// <c>0 .. k − 1</c> are drawn): <c>k = toInt((1 − remainingFrame) · subsetCount + 0.5)</c>, the difference stored as a
    /// float32 (S 006a4c47), the product and the 0.5 (the double at S 007d4a90) in extended precision, truncated
    /// (<c>__ftol2</c>). The value is read every frame, not eased. Held to <c>0 .. subsetCount</c> (the original's table has
    /// <c>subsetCount + 1</c> entries; the logic keeps <c>remainingFrame</c> in <c>0 .. 1</c>).
    /// </summary>
    public static int FrameStage(int subsetCount, float remainingFrame)
    {
        if (subsetCount <= 0) return 0;
        float built = 1f - remainingFrame;
        int k = (int)((double)built * subsetCount + 0.5);
        return Math.Clamp(k, 0, subsetCount);
    }

    /// <summary>
    /// The hull's fade value of a tick (<c>Ship::Update</c> S 006a54c0 writes <c>clipLerpTo = 1 − remainingMain</c>, the
    /// planking phase at <c>Construction +0x48</c>, while the ship is unfinished): 0 through the whole frame phase, so only the
    /// frame shows then.
    /// </summary>
    public static float Clip(float remainingMain) => 1f - remainingMain;

    /// <summary>
    /// The fade value between two ticks (<c>Ship::UpdateVisuals</c> S 006a5cc0: <c>from + (to − from) · (1 − (t − now) ·
    /// rate)</c>, <c>rate = 1 / tick length</c>, S 006a5222): from the previous tick's value to the new one over the tick after
    /// the write, the way the character layer moves a pose between its samples. <paramref name="alpha"/> is that fraction.
    /// </summary>
    public static float Ease(float previous, float current, float alpha) => previous + (current - previous) * Math.Clamp(alpha, 0f, 1f);

    /// <summary>
    /// The clip plane's height above the ship's origin in model space (<c>Ship::BeginRender</c> S 006a4ae0: the plane runs
    /// through <c>position.y + aabb.min.y + (aabb.size.y − 0.1) · clip / 0.9</c> with the normal <c>(0, −1, 0)</c>, 0.1 and 0.9
    /// float constants at S 007db630 and S 007ea340; the box is the hull mesh's as loaded with the ship's scale, S 00698cb0).
    /// With the hull mesh unscaled and the model scale <paramref name="scale"/> on the instance:
    /// <c>min + (scale · height − 0.1) · clip / (0.9 · scale)</c>. What lies above is cut away; <c>characters/ship.gdshader</c>
    /// computes the same per vertex.
    /// </summary>
    public static float CutHeight(float bottom, float height, float scale, float clip)
    {
        float s = Math.Max(scale, 1e-6f);
        return bottom + (s * height - 0.1f) * clip / (0.9f * s);
    }

    /// <summary>
    /// The instance value a ship on the slipway carries to <c>characters/ship.gdshader</c> (<c>INSTANCE_CUSTOM.w</c>):
    /// <c>−1 − clip</c>, so every value below 0 means "unfinished" and the finished ship's 1 (at rest) and 2 (under way)
    /// stay apart.
    /// </summary>
    public static float InstanceValue(float clip) => -1f - Math.Clamp(clip, 0f, 1f);

    /// <summary>
    /// The order in which the original merges the frame file's meshes into subsets (<c>CMesh::LoadMergedFromKFile</c>
    /// S 0076d3d0, animation-models.md §3.2 step 4): for <c>i = 0 .. meshCount − 1</c> the mesh named with the decimal text of
    /// <c>i</c>, when it exists; when no mesh at all is named so, the file order. The result indexes
    /// <paramref name="names"/>, one subset per entry.
    /// </summary>
    public static int[] SubsetOrder(IReadOnlyList<string> names)
    {
        var order = new List<int>();
        for (int i = 0; i < names.Count; i++)
        {
            string key = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            for (int m = 0; m < names.Count; m++)
                if (names[m] == key) { order.Add(m); break; }
        }
        return order.Count > 0 ? order.ToArray() : Enumerable.Range(0, names.Count).ToArray();
    }
}
