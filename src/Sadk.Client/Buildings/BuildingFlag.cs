using Godot;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A drawn building's military flag (<c>CMilitaryFlagRenderer::DrawFlags</c> S 006d2820): made on first use at the
/// <c>MILFLAG</c> bone, else turned 90° at <c>(centre.x + 0.33 · size.x, 0, centre.z − 0.55 · size.z)</c> of the type's bounds
/// in the original's axes; mesh and texture by the flag's state, the cloth in the owner's colour.
/// </summary>
internal sealed class BuildingFlag
{
    Node3D? holder;
    MeshInstance3D? flag;
    // the flag mesh's unit scale (visuals.FlagMesh), which its material takes
    float unit = 1;

    /// <summary>
    /// Shows the flag of a state (null: none, hidden) on the building.
    /// </summary>
    public void Set(BuildingNode n, BuildingParts parts, BuildingVisual visual, BuildingVisuals? visuals, MilitaryFlagState? state,
        Color colour, GeometryInstance3D.ShadowCastingSetting cast)
    {
        if (state is null || visuals is null)
        {
            if (holder is not null) holder.Visible = false;
            n.FlagMesh = n.FlagTexture = -1;
            return;
        }
        int meshIndex = BuildingRules.FlagMesh(state, visuals.Looks), texIndex = BuildingRules.FlagTexture(state);
        if (holder is null)
        {
            if (visual.FlagBone is { } bone && parts.Skeleton is { } sk)
            {
                var at = new BoneAttachment3D { Name = "MilitaryFlag", BoneName = bone };
                sk.AddChild(at);
                holder = at;
            }
            else
            {
                // S 006d2820 without the bone: RotationY(90°) and the offset from the type's bounds, in the original's
                // axes (Godot's z is its negation)
                var b = visual.Parts[0].Bounds;
                var c = b.GetCenter();
                holder = new Node3D
                {
                    Name = "MilitaryFlag",
                    Transform = new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2), new Vector3(c.X + 0.33f * b.Size.X, 0, c.Z + 0.55f * b.Size.Z)),
                };
                n.AddChild(holder);
            }
            flag = new MeshInstance3D { Name = "Flag", Layers = RenderLayers.Objects, CastShadow = cast };
            holder.AddChild(flag);
        }
        holder.Visible = true;
        if (n.FlagMesh != meshIndex || n.FlagTexture != texIndex)
        {
            flag!.Mesh = visuals.FlagMesh(meshIndex, out unit);
            n.FlagMesh = meshIndex;
            n.FlagTexture = texIndex;
        }
        // the owner's colour: the flag material's copy of that colour
        flag!.MaterialOverride = flag.Mesh is null ? null : visuals.FlagMaterial(texIndex, unit, colour);
    }

    /// <summary>
    /// Whether and how the flag casts a shadow.
    /// </summary>
    public void SetCastShadow(GeometryInstance3D.ShadowCastingSetting c)
    {
        if (flag is not null && GodotObject.IsInstanceValid(flag)) flag.CastShadow = c;
    }

    /// <summary>
    /// The flag goes (the building is demolished).
    /// </summary>
    public void Drop()
    {
        holder?.QueueFree();
        holder = null;
        flag = null;
    }
}
