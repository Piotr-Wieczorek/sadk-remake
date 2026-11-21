using Sadk.Formats.Lobby;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The three views a lobby material can have a pass in, the slots of <c>materials.xml</c>'s pass names and the owner index
/// of <c>CGfxView</c> (lobby-rendering.md §2.1, §2.4).
/// </summary>
[Sadk.Engine.ModApi]
public enum LobbyPassSlot
{
    /// <summary>The main view (<c>std</c>).</summary>
    Std = 0,
    /// <summary>The shadow map (<c>shadow</c>).</summary>
    Shadow = 1,
    /// <summary>The water's reflection (<c>mirror</c>).</summary>
    Mirror = 2,
}

/// <summary>
/// An effect file and one of its techniques, as <c>materials.xml</c> names them (<c>lobby_shader.fx</c>, <c>Default_plm</c>).
/// </summary>
[Sadk.Engine.ModApi]
public sealed record LobbyTechnique(string Shader, string Technique)
{
    /// <summary>
    /// The effect file's name without its extension (<c>lobby_shader</c>), the folder of its techniques' Godot shaders.
    /// </summary>
    public string Effect
    {
        get
        {
            var s = Shader.Replace('\\', '/');
            s = s[(s.LastIndexOf('/') + 1)..];
            int dot = s.LastIndexOf('.');
            return dot > 0 ? s[..dot] : s;
        }
    }

    public override string ToString() => $"{Shader}/{Technique}";
}

/// <summary>
/// One pass slot of one variant (<c>MaterialPass</c>, 0x14 bytes): the technique drawn at opacity 1, the one drawn while the
/// object fades (stored only when both <c>transparent_shader</c> and <c>transparent_technique</c> are given), and
/// <c>alpha_sorting</c>. A null technique is the original's shader index −1: not drawn.
/// </summary>
[Sadk.Engine.ModApi]
public sealed record LobbyMaterialPassSlot(LobbyTechnique? Normal, LobbyTechnique? Transparent, bool AlphaSorting);

/// <summary>
/// A material's pass table as the original builds it from <c>materials.xml</c> (<c>CGfxShaderMgr::LoadMaterials</c>
/// S 0050c300) and picks from (<c>GetMaterialTechniquePair</c> S 0050ba10), apart from Godot so it can be tested:
/// 8 variants × 3 pass slots.
/// <list type="bullet">
/// <item>A <c>&lt;lod&gt;</c>'s variant is 4 · <c>instanced</c> + (<c>pplighting</c> ? 0 : 2) + (<c>shadow</c> ? 0 : 1), a missing
/// attribute reading as false; a <c>&lt;lod default="true"&gt;</c> is variant 0, and after its passes variant 0 is copied
/// into 1, 2 and 3 (over what an earlier lod put there). Later lods and passes overwrite earlier ones.</item>
/// <item>A <c>&lt;pass&gt;</c> fills every slot whose name its <c>name</c> contains as a substring (<c>std</c>, <c>shadow</c>,
/// <c>mirror</c>; <c>strstr</c>, so case-sensitive).</item>
/// </list>
/// [known] S 0050c300, S 0050ba10
/// </summary>
[Sadk.Engine.ModApi]
public sealed class LobbyMaterialVariants
{
    /// <summary>The number of variants.</summary>
    public const int VariantCount = 8;

    readonly LobbyMaterialPassSlot?[] slots = new LobbyMaterialPassSlot?[VariantCount * 3];

    /// <summary>
    /// The material these variants were built from.
    /// </summary>
    public LobbyMaterial Material { get; }

    LobbyMaterialVariants(LobbyMaterial material) => Material = material;

    /// <summary>
    /// The variant index of a combination: 4 · instanced + (per-pixel lighting ? 0 : 2) + (shadows ? 0 : 1).
    /// </summary>
    public static int VariantIndex(bool instanced, bool perPixelLighting, bool shadows) =>
        (instanced ? 4 : 0) + (perPixelLighting ? 0 : 2) + (shadows ? 0 : 1);

    /// <summary>
    /// Builds the table of one material.
    /// </summary>
    public static LobbyMaterialVariants Of(LobbyMaterial material)
    {
        var v = new LobbyMaterialVariants(material);
        foreach (var lod in material.Lods)
        {
            int variant = lod.IsDefault ? 0 : VariantIndex(lod.Instanced, lod.PerPixelLighting == true, lod.Shadow == true);
            foreach (var pass in lod.Passes)
            {
                var name = string.Join(",", pass.Names);
                var normal = new LobbyTechnique(pass.Shader, pass.Technique);
                var transparent = pass.TransparentShader is { } ts && pass.TransparentTechnique is { } tt ? new LobbyTechnique(ts, tt) : null;
                var slot = new LobbyMaterialPassSlot(normal, transparent, pass.AlphaSorting == true);
                if (name.Contains("std", StringComparison.Ordinal)) v.slots[variant * 3 + (int)LobbyPassSlot.Std] = slot;
                if (name.Contains("shadow", StringComparison.Ordinal)) v.slots[variant * 3 + (int)LobbyPassSlot.Shadow] = slot;
                if (name.Contains("mirror", StringComparison.Ordinal)) v.slots[variant * 3 + (int)LobbyPassSlot.Mirror] = slot;
            }
            if (lod.IsDefault)
                for (int copy = 1; copy <= 3; copy++)
                    for (int s = 0; s < 3; s++) v.slots[copy * 3 + s] = v.slots[s];
        }
        return v;
    }

    /// <summary>
    /// The slot of one variant, or null when the material has no pass there.
    /// </summary>
    public LobbyMaterialPassSlot? Slot(int variant, LobbyPassSlot slot) =>
        variant is >= 0 and < VariantCount ? slots[variant * 3 + (int)slot] : null;

    /// <summary>
    /// <c>GetMaterialTechniquePair</c>: the technique a submesh draws with in <paramref name="slot"/>, with the shader manager's
    /// flags and the item's opacity (below 1 the transparent pair). Null: not drawn there (no shadow cast, not reflected, or a
    /// fading object that vanishes). <paramref name="instanced"/> is the caller's: the mesh is instanced, the opacity is 1 and
    /// instancing is on (§3.1 rule 1).
    /// </summary>
    public LobbyTechnique? Technique(LobbyPassSlot slot, bool instanced, bool perPixelLighting, bool shadows, bool fading)
    {
        var s = Slot(VariantIndex(instanced, perPixelLighting, shadows), slot);
        return s is null ? null : fading ? s.Transparent : s.Normal;
    }
}
