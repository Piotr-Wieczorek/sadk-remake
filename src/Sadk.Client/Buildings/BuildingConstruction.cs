using Godot;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A drawn building's construction (renderer.md §13; sadk-resurrected docs/sim/rendering.md §3.9): its construction frame,
/// an upgrade's target with its parts and frame, and the progress values the cut glides between from tick to tick
/// (<c>Building::Update</c> S 006abcf0 keeps the previous tick's logic value and the new one).
/// </summary>
internal sealed class BuildingConstruction
{
    // the building's own (constrProgress +0xcc) and the upgrade's (upgradeProgress +0xe0) previous and current logic values,
    // and when each was written
    float buildPrev, buildCur, upPrev, upCur;
    double buildWritten = double.NegativeInfinity, upWritten = double.NegativeInfinity;
    // the material last set on each frame, with the frame it was set on: asking the frame's surface for it each frame made a
    // wrapper of Godot's answer (its class name a new StringName) per frame and site
    (MeshInstance3D? Frame, Material? Material) frameShown, targetShown;

    /// <summary>
    /// The building's construction frame, or null for a type without one.
    /// </summary>
    public MeshInstance3D? Frame { get; set; }

    /// <summary>
    /// The upgrade's target type, its parts and its frame while an upgrade runs.
    /// </summary>
    public BuildingVisual? Target { get; private set; }

    public BuildingParts? TargetParts { get; private set; }
    public MeshInstance3D? TargetFrame { get; private set; }

    /// <summary>
    /// The building's <c>constrProgress</c> (<c>+0xcc</c>) as last written, without the glide between ticks (what
    /// <c>Building::GetConstructionClipPlaneStatic</c> S 006aad50 reads).
    /// </summary>
    public float BuildCurrent => buildCur;

    /// <summary>
    /// The first state: no glide from zero (previous = current).
    /// </summary>
    public void Begin(BuildingState s)
    {
        buildPrev = buildCur = s.Build;
        upPrev = upCur = s.Upgrade?.Build ?? 0;
    }

    /// <summary>
    /// A state of the tick: constrProgress (+0xcc) is written every tick while the building is under construction,
    /// upgradeProgress (+0xe0) every tick in which it is not and upgrades; each write puts the current value into the
    /// previous one. The states come only when something changed, so a value is written when it changes (a tick that writes
    /// the same value again ends the glide, as Interpolate's hold does), and neither is reset when an upgrade starts or ends
    /// (<c>BeginUpgrade</c> S 006ab5b0, <c>EndUpgrade</c> S 006ab710 leave them alone).
    /// </summary>
    public void Write(BuildingState state, double now)
    {
        if (state.UnderConstruction)
        {
            if (state.Build == buildCur) return;
            buildPrev = buildCur;
            buildCur = state.Build;
            buildWritten = now;
        }
        else if (state.Upgrade is { } up && up.Build != upCur)
        {
            upPrev = upCur;
            upCur = up.Build;
            upWritten = now;
        }
    }

    /// <summary>
    /// Whether the cut still moves: within one and a half ticks after a write.
    /// </summary>
    public bool Gliding(BuildingState s, double now, double tick) =>
        s.UnderConstruction && now - buildWritten <= tick * 1.5 || s.Upgrade is not null && now - upWritten <= tick * 1.5;

    /// <summary>
    /// The frame and the cut for this moment.
    /// </summary>
    public void Shape(BuildingNode n, BuildingParts parts, BuildingVisual visual, BuildingState s, double now, double tick)
    {
        // Building_HasClipProgress S 006aae30 on the last values written: whether the house is drawn cut
        // (BuildingRenderer::RenderInstances S 006a0380)
        bool clipped = BuildingRules.HasClipProgress(buildCur, upCur);
        if (s.UnderConstruction)
        {
            // the building's own construction: the frame follows the frame phase (RenderConstructionSites S 006a0180); the
            // house is drawn only with clip progress, cut at the plane of constrProgress (GetConstructionClipPlane
            // S 006aabe0), both sides (D3DCULL_NONE); without it nothing of the house is drawn
            n.FrameDone = s.Frame;
            n.Built = s.Build;
            SetStage(Frame, visual, s.Frame, n, ref frameShown);
            float h = BuildingRules.CutHeight(visual.ModelHeight, BuildingRules.Interpolate(buildPrev, buildCur, now - buildWritten, tick));
            parts.Visible = clipped;
            parts.SetCut(clipped ? h : null, 1);
            n.CutHeight = clipped ? h : -1;
            return;
        }
        if (Frame is not null) Frame.Visible = false;
        if (s.Upgrade is { } up && Target is { } target)
        {
            // the target's frame grows with the upgrade's frame phase; with clip progress (from the upgrade's start for any
            // finished building, BuildingRules.HasClipProgress) the old building is kept above the plane of upgradeProgress
            // and the target below it, both at the target's model height and both sides drawn: the plane stands at the base
            // through the frame phase and rises in the main phase; without clip progress the old building is drawn whole
            // and the target not at all
            n.FrameDone = up.Frame;
            n.Built = up.Build;
            SetStage(TargetFrame, target, up.Frame, n, ref targetShown);
            float h = BuildingRules.CutHeight(target.ModelHeight, BuildingRules.Interpolate(upPrev, upCur, now - upWritten, tick));
            parts.Visible = true;
            parts.SetCut(clipped ? h : null, -1);
            if (TargetParts is { } tp)
            {
                tp.Visible = clipped;
                tp.SetCut(clipped ? h : null, 1);
            }
            n.CutHeight = clipped ? h : -1;
            return;
        }
        n.FrameDone = n.Built = 1;
        n.Stage = 0;
        n.CutHeight = -1;
        parts.Visible = true;
        parts.SetCut(null, 1);
    }

    /// <summary>
    /// "Upgrade started" (S 006ab5b0): the target's parts and frame, made by the layer under their holder.
    /// </summary>
    public void BeginUpgrade(BuildingVisual target, BuildingParts parts, MeshInstance3D? frame)
    {
        EndUpgrade();
        Target = target;
        TargetParts = parts;
        TargetFrame = frame;
    }

    /// <summary>
    /// "Upgrade cancelled" or done (S 006ab710): the target is dropped; false when none ran.
    /// </summary>
    public bool EndUpgrade()
    {
        if (Target is null) return false;
        TargetParts?.Holder.QueueFree();
        TargetParts = null;
        TargetFrame = null;
        Target = null;
        return true;
    }

    /// <summary>
    /// The building is demolished: its frames and an upgrade's target go.
    /// </summary>
    public void Drop()
    {
        BuildingLayer.Free(Frame);
        Frame = null;
        TargetParts?.Free();
        TargetParts = null;
        BuildingLayer.Free(TargetFrame);
        TargetFrame = null;
        Target = null;
    }

    /// <summary>
    /// Whether and how the frames and the target cast shadows.
    /// </summary>
    public void SetCastShadow(GeometryInstance3D.ShadowCastingSetting c)
    {
        if (TargetParts is { } t) t.CastShadow = c;
        foreach (var mi in new[] { Frame, TargetFrame })
            if (mi is not null && GodotObject.IsInstanceValid(mi)) mi.CastShadow = c;
    }

    // the frame shows its first stages: the frame material's copy for that stage (BuildingVisual.FrameAt)
    static void SetStage(MeshInstance3D? frame, BuildingVisual visual, float done, BuildingNode n,
        ref (MeshInstance3D? Frame, Material? Material) shown)
    {
        int stage = BuildingRules.Stage(visual.StageCount, done);
        n.Stage = stage;
        if (frame is null) return;
        frame.Visible = stage > 0;
        if (visual.FrameAt(stage) is not { } m || ReferenceEquals(shown.Frame, frame) && ReferenceEquals(shown.Material, m)) return;
        frame.SetSurfaceOverrideMaterial(0, m);
        shown = (frame, m);
    }
}
