namespace Core.Game.Rendering.Buildings;

/// <summary>
/// The colour-map variation slots of the building renderer (sadk-resurrected docs/sim/rendering.md §3.9 "Colour
/// variation"): each building takes a 1-based slot of the renderer's instance pool when it is added; a removed building's
/// slot goes to a free list, and a new building takes the slot freed last, else a new one at the end [known: LIFO, 1-based:
/// <c>RemoveBuildingInstance</c> S 006a17a0 calls <c>HandlePool_Free</c> S 0076b180, which pushes the handle on top of the free
/// stack; <c>AddBuilding</c> S 006a2bf0 pops the top, else appends <c>count + 1</c>]. So an upgrade's completion, a removal followed by an addition in the same tick, keeps the
/// slot and the variation. The slot follows the session's creation order and is no logic value.
/// </summary>
public sealed class VariationSlots
{
    readonly Stack<int> free = new();
    readonly HashSet<int> taken = new();
    int next = 1;

    /// <summary>
    /// The slots in use.
    /// </summary>
    public int InUse => taken.Count;

    /// <summary>
    /// The slot for a new building: the one freed last, else the next new one.
    /// </summary>
    public int Take()
    {
        int slot = free.Count > 0 ? free.Pop() : next++;
        taken.Add(slot);
        return slot;
    }

    /// <summary>
    /// A removed building's slot returns to the free list.
    /// </summary>
    public void Return(int slot)
    {
        if (!taken.Remove(slot)) throw new ArgumentException($"slot {slot} is not in use", nameof(slot));
        free.Push(slot);
    }

    /// <summary>
    /// The colour map's u offset of a slot: <c>(instanceId mod numVariations) * (1 / numVariations)</c>, an unsigned
    /// modulo (S 0069fb10); 0 for fewer than two variations.
    /// </summary>
    public static float Offset(int slot, int variations) =>
        variations <= 1 ? 0f : (uint)slot % (uint)variations * (1f / variations);
}

/// <summary>
/// The building renderer's formulas (sadk-resurrected docs/sim/rendering.md §3.9), without Godot.
/// </summary>
public static class BuildingRules
{
    /// <summary>
    /// The door stays open this long after the last trigger (<c>doorCloseTime = now + 0.6</c>, S 006aa640).
    /// </summary>
    public const double DoorHoldSeconds = 0.6;

    /// <summary>
    /// The demolition's progress per second (<c>demolishProgress + dt * 0.35</c>, S 006aaab0).
    /// </summary>
    public const float DemolitionRate = 0.35f;

    /// <summary>
    /// The construction frame's stage (<c>Building::GetConstructionStageIndex</c> S 006aa1b0): the subsets
    /// <c>"0" .. stage − 1</c> of the frame mesh are drawn. <paramref name="built"/> is <c>1 − remainingB</c> (the form that
    /// holds where the device has user clip planes, as every device the remake targets has). The disassembly multiplies
    /// <c>stageCount + 1</c> (FILD) by the float <c>built</c>, adds the double 0.5 (S 007d4a90) and truncates
    /// (<c>__ftol2</c>, S 006f2af0) on the x87 at 24-bit precision (<see cref="CutHeight"/>): float arithmetic, so
    /// <c>5 · 0.7f</c> rounds to 3.5 and stage 4 begins at <c>built = 0.7f</c>.
    /// </summary>
    public static int Stage(int stageCount, float built)
    {
        if (stageCount <= 0) return 0;
        float x = 0.5f + (stageCount + 1) * Math.Max(0f, built);
        return Math.Min(stageCount, (int)x);
    }

    /// <summary>
    /// The height of the rising building's cut above the building's base, in model space
    /// (<c>Building::GetConstructionClipPlane</c> S 006aabe0: <c>planeY = worldPos.y + (modelHeight − 0.1) · p / 0.9</c>).
    /// The disassembly subtracts and divides by doubles that hold the float values 0.1f and 0.9f (S 007db630
    /// <c>0x3FB99999A0000000</c>, S 007ea340 <c>0x3FECCCCCC0000000</c>) on the x87, whose precision control the game sets
    /// to 24 bits every frame (<c>Fpu_SetDefaultControlWord</c> S 0057b9b0: <c>_controlfp(_PC_24, _MCW_PC)</c>; the device
    /// is made with <c>D3DCREATE_FPU_PRESERVE</c>, <c>CGraphicDevice::CreateDevice</c> S 004d5bf0, so Direct3D leaves it):
    /// every step rounds as float arithmetic does. The original's plane is in world space; the building turns only about
    /// the vertical axis, so model space has the same plane, and a model anywhere on the map is cut alike (the original
    /// adds <c>worldPos.y</c> before its last rounding, a difference below one float step).
    /// </summary>
    public static float CutHeight(float modelHeight, float progress) => (modelHeight - 0.1f) * progress / 0.9f;

    /// <summary>
    /// Whether the building is drawn cut (<c>Building_HasClipProgress</c> S 006aae30: <c>constrProgress &gt; 0 ||
    /// upgradeProgress &gt; 0</c>, the last values written, <see cref="Interpolate"/>'s <c>current</c>). In pass
    /// <c>RenderHouse</c> (<c>BuildingRenderer::RenderInstances</c> S 006a0380) a building under construction is drawn only
    /// then, and an upgrading one gets both cut draws (the old type kept above the plane, the target below it) only then,
    /// both with the cull mode <c>D3DCULL_NONE</c>. A building created finished has <c>constrProgress</c> 1
    /// (<c>Building::ctor</c> S 006ac810) and one finished in the match keeps the last value written in its main phase, so
    /// an upgrade is drawn cut from its start, its plane at the base while the target's frame grows.
    /// </summary>
    public static bool HasClipProgress(float constrProgress, float upgradeProgress) => constrProgress > 0 || upgradeProgress > 0;

    /// <summary>
    /// A progress value between two ticks (S 006aabe0: <c>p = prev + (cur − prev) · (1 − (tNext − now) · rate)</c>, with
    /// <c>tNext</c> the next tick's time at the write and <c>rate = 1 / tick length</c>): it runs from the previous tick's
    /// value to the new one over the tick after the write. <paramref name="sinceWrite"/> is the time since the write; the
    /// factor is held at 1 once the next tick is due (the original leaves it unclamped, but writes a new value each
    /// tick).
    /// </summary>
    public static float Interpolate(float previous, float current, double sinceWrite, double tickSeconds)
    {
        // the factor is stored as a float, then (cur − prev) · factor + prev, each step at 24-bit precision (disassembly
        // S 006aac2d..S 006aac5a)
        float f = (float)(tickSeconds > 0 ? Math.Clamp(sinceWrite / tickSeconds, 0, 1) : 1);
        return (current - previous) * f + previous;
    }

    /// <summary>
    /// The camera distance from which LOD part <paramref name="part"/> is drawn (<c>BuildingRenderer::Update</c>
    /// S 0069ff70: <c>lod = toInt(0.05 · (1 − objectDetails) · (lodBias + lodScale · d) + 0.5)</c>): the least
    /// <c>d</c> with <c>lod ≥ part</c>, <c>((20 · part − 10) / (1 − objectDetails) − lodBias) / lodScale</c>; infinity
    /// at the top quality preset (<c>objectDetails</c> 1), where every building draws part 0.
    /// </summary>
    public static float LodStart(float lodBias, float lodScale, float objectDetails, int part = 1)
    {
        if (part <= 0) return 0;
        float detail = 1 - objectDetails;
        if (detail <= 0 || lodScale <= 0) return float.PositiveInfinity;
        return ((20f * part - 10f) / detail - lodBias) / lodScale;
    }

    /// <summary>
    /// One construction progress (0 to 1 of the whole work) as the two phases the original builds in: the frame phase
    /// takes the first <c>frameUnits / (frameUnits + costUnits)</c> of the work, the main phase the rest, each in equal
    /// steps per unit of material (village-buildings.md §3.4: one unit is <c>4 × 30 + 1</c> strokes of
    /// <c>1 / (units × 120)</c>). For sources that know only one number, such as the building gallery.
    /// </summary>
    public static (float Frame, float Build) SplitProgress(float progress, int frameUnits, int costUnits)
    {
        float p = Math.Clamp(progress, 0, 1);
        if (p >= 1) return (1, 1);
        int total = Math.Max(0, frameUnits) + Math.Max(0, costUnits);
        if (total == 0) return (1, p);
        float work = p * total;
        float frame = frameUnits > 0 ? Math.Min(1, work / frameUnits) : 1;
        float build = costUnits > 0 ? Math.Clamp((work - Math.Max(0, frameUnits)) / costUnits, 0, 1) : (frame >= 1 ? 1 : 0);
        return (frame, build);
    }

    /// <summary>
    /// <c>NVillage::Military::HasMilitaryFlag</c> S 0055fd00: a type with a territory range above 0 and a soldier limit, or the
    /// headquarters type (<c>depot</c>, <c>casern</c> and <c>territoryBuilding</c> set). Only such buildings get a flag
    /// (<c>CMilitaryFlagRenderer::DrawFlags</c> S 006d2820).
    /// </summary>
    public static bool HasMilitaryFlag(Sadk.Engine.Content.BuildingDef type) =>
        IsMilitaryBuilding(type) || type.Depot && type.Military.Casern && type.Military.TerritoryBuilding;

    /// <summary>
    /// <c>NVillage::Military::IsMilitaryBuilding</c> S 0055fb80: a soldier limit and a territory range above 0. The flag's
    /// texture follows the zone only for such a building.
    /// </summary>
    public static bool IsMilitaryBuilding(Sadk.Engine.Content.BuildingDef type) => type.Military.SoldierLimit != 0 && type.Military.TerritoryRange > 0;

    /// <summary>
    /// The military flag's state of a building of a type from its render inputs (<see cref="Sadk.Engine.Simulation.BuildingRenderInputs"/>,
    /// what <c>DrawFlags</c> S 006d2820 reads of the logic each frame, handed over with the tick records), or null for a type
    /// without one: the full flag (<see cref="MilitaryFlagState.Active"/>) once the building is occupied
    /// (<c>Building::IsOccupied</c> S 0055c400) and its territory updater active, else the bare pole
    /// (<c>MilitaryFlagInactive</c>); its soldier count (S 0055fd40), the wanted kind (<c>Military+0x68</c>) and the zone
    /// (S 0055fbb0). Whether the building's own construction is done is the layer's test.
    /// </summary>
    public static MilitaryFlagState? FlagOf(Sadk.Engine.Content.BuildingDef type, Sadk.Engine.Simulation.BuildingRenderInputs inputs) =>
        HasMilitaryFlag(type)
            ? new MilitaryFlagState(inputs.Occupied && inputs.TerritoryActive, inputs.FlagSoldiers, inputs.SoldierKind, IsMilitaryBuilding(type), inputs.Zone)
            : null;

    /// <summary>
    /// The military flag's mesh index (S 006d2a13 .. S 006d2a2b): 0 for the inactive flag, else the first mesh of the
    /// soldier kind's flag plus <c>n</c>, the soldiers present (capped at 10 by S 0055fd40) and at the kind's last mesh
    /// (<see cref="BuildingLooks.FlagKind"/>; the base game's: <c>1 + n</c> for sword soldiers, <c>12 + n</c> for bowmen). A
    /// kind without meshes of its own shows the document's default kind's flag; −1 when there is none. The original tests
    /// only whether the kind is not 0 (<c>Military+0x68</c>), so any further kind would show the bowmen's flag.
    /// </summary>
    public static int FlagMesh(MilitaryFlagState flag, BuildingLooks looks) =>
        !flag.Active ? 0 : looks.FlagKind(flag.SoldierKind) is { } k ? k.First + Math.Clamp(flag.Soldiers, 0, k.Count - 1) : -1;

    /// <summary>
    /// The military flag's texture index (S 006d2ec0, <c>MilitaryFlag&lt;i + 1&gt;.dds</c>): 0 unless the building is a military
    /// building, else <c>max(0, zone)</c>.
    /// </summary>
    public static int FlagTexture(MilitaryFlagState flag) => flag.Military ? Math.Max(0, flag.Zone) : 0;

    /// <summary>
    /// The fire points that burn (<c>Building::UpdateFireEffects</c> S 006abbb0):
    /// <c>toInt((1 − hitpointRatio) · firePointCount + 0.5)</c>, truncated.
    /// </summary>
    public static int BurningFires(float health, int firePoints)
    {
        if (firePoints <= 0) return 0;
        float x = (1 - Math.Clamp(health, 0, 1)) * firePoints + 0.5f;
        return Math.Min(firePoints, (int)x);
    }

    /// <summary>
    /// The effect of a burning fire point (the string in <c>Building::UpdateFireEffects</c> S 006abbb0).
    /// </summary>
    public const string FireEffect = "BuildingFire";

    /// <summary>
    /// The seed of the fallback fire points' generator (S 006ac6ec: <c>RandomGenerator(0x5432ace0)</c> at S 0088da38).
    /// </summary>
    public const uint FireStreamSeed = 0x5432ace0;

    /// <summary>
    /// The fire points' node names (<c>Building::InitFirePoints</c> S 006ac510, disassembly S 006ac54f .. S 006ac6c1): the
    /// counter starts at 0 and grows by 3 before each lookup, so <c>FIRE_03</c>, <c>FIRE_06</c>, <c>FIRE_09</c>, ... up to the
    /// first that the model lacks; <c>FIRE_00</c> and the names between are never fire points.
    /// </summary>
    public static IEnumerable<string> FireBoneNames(Func<string, bool> has)
    {
        for (int i = 3; ; i += 3)
        {
            var name = $"FIRE_{i:00}";
            if (!has(name)) yield break;
            yield return name;
        }
    }

    /// <summary>
    /// The fallback fire points of a building whose model has no <c>FIRE_xx</c> node (<c>InitFirePoints</c> S 006ac510): five
    /// points at the height of the centre of its world bounds, spread over 80 % of their width and depth, each with two draws
    /// of the presentation's own stream (seed 0x5432ace0, rendering.md §3.9): <c>x = centre.x + (2r − 1) · 0.4 · size.x</c>,
    /// <c>z = centre.z + (2r − 1) · 0.4 · size.z</c> in the original's axes. The points are in Godot's (z negated).
    /// </summary>
    public static Godot.Vector3[] FallbackFirePoints(Godot.Aabb worldBounds, Func<float> unit)
    {
        var c = worldBounds.GetCenter();
        var h = worldBounds.Size * 0.4f;
        var points = new Godot.Vector3[5];
        for (int i = 0; i < points.Length; i++)
        {
            float x = c.X + (2 * unit() - 1) * h.X;
            float z = -(-c.Z + (2 * unit() - 1) * h.Z);
            points[i] = new Godot.Vector3(x, c.Y, z);
        }
        return points;
    }

    /// <summary>
    /// The demolition's dust (<c>Building::StartDemolition</c> S 006ab840): <c>DemolitionDust</c> when bit 0x4 of the type's
    /// <c>size</c> mask (<c>BuildingProperty +0x3c</c>, <c>bp_setSize</c>: the type fits a large plot) is set, else
    /// <c>SmallDemolitionDust</c> (mines, harbours). The dust is the placement classes' (<see cref="BuildMode.PlotLookSet.Dust"/>,
    /// the lowest class that names one; <paramref name="looks"/> null: the base game's classes alone, the large class's dust).
    /// </summary>
    public static string DemolitionDust(int sizeMask, BuildMode.PlotLookSet? looks = null) => (looks ?? BuildMode.PlotLooks.For(null)).Dust(sizeMask);

    /// <summary>
    /// How far a demolished building has sunk below its base (S 006aaab0: <c>worldPos.y = terrain − modelHeight ·
    /// progress²</c>).
    /// </summary>
    public static float DemolitionDepth(float modelHeight, float progress) => modelHeight * progress * progress;
}
