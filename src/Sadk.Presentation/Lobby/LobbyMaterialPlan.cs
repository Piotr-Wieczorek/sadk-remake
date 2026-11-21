namespace Sadk.Presentation.Lobby;

/// <summary>
/// The views a material of the faithful lobby shaders draws in (the <c>lobby_passes</c> uniform of
/// <c>shaders/lobby/lobby_common.gdshaderinc</c>).
/// </summary>
[Flags]
[Sadk.Engine.ModApi]
public enum LobbyPassMask
{
    None = 0,
    /// <summary>The main view (slot <c>std</c>).</summary>
    Main = 1,
    /// <summary>The mirror view (slot <c>mirror</c>).</summary>
    Mirror = 2,
    /// <summary>The shadow map (slot <c>shadow</c>).</summary>
    Shadow = 4,
}

/// <summary>
/// Which objects of a class a material draws (the <c>lobby_fade_part</c> uniform): a class without a fade draws every object
/// with the normal pair; a fading class draws its objects at opacity 1 with the normal pair and those fading with the
/// transparent pair (<c>GetMaterialTechniquePair</c> S 0050ba10: opacity &lt; 1 takes the transparent pair).
/// </summary>
[Sadk.Engine.ModApi]
public enum LobbyFadePart
{
    /// <summary>Every object (the class does not fade).</summary>
    All = 0,
    /// <summary>The objects at opacity 1.</summary>
    Opaque = 1,
    /// <summary>The objects that fade (0 &lt; opacity &lt; 1).</summary>
    Fading = 2,
}

/// <summary>
/// One material of a surface's chain: a technique, the views it draws in and the objects it draws.
/// </summary>
[Sadk.Engine.ModApi]
public sealed record LobbyPlannedPass(LobbyTechnique Technique, LobbyPassMask Passes, LobbyFadePart Part);

/// <summary>
/// How the faithful materials turn a surface's material table into Godot materials, apart from Godot so it can be tested.
/// Godot draws one material per surface and view, where the original picks a technique per view (§3.1): the surface gets a
/// chain of materials (<c>next_pass</c>), one per distinct technique, each drawing only in the views and for the objects
/// that pick it, folding its vertices away elsewhere. A technique that no slot picks is not in the chain, so "no pass, not
/// drawn" holds per view: no shadow slot, no shadow; no mirror slot, not reflected; no transparent pair, a fading object
/// vanishes.
/// </summary>
[Sadk.Engine.ModApi]
public static class LobbyMaterialPlan
{
    /// <summary>
    /// The tweakable <c>Lobby GfxSettings/enableInstancing</c>, 1 in the image (S 0087c965): an instanced mesh at opacity 1
    /// draws through the instanced variants. [known]
    /// </summary>
    public const bool EnableInstancing = true;

    /// <summary>
    /// The chain for a surface: the materials that draw into the shadow map first (Godot casts with them), then the main
    /// view's, then the mirror view's own. <paramref name="meshInstanced"/>: the class loads its mesh instanced
    /// (<c>instancing="true"</c>); a fading object draws through the non-instanced variants (§3.1 rule 1).
    /// </summary>
    public static IReadOnlyList<LobbyPlannedPass> Plan(LobbyMaterialVariants? variants, bool meshInstanced, bool fades, LobbyRenderOptions options)
    {
        var list = new List<LobbyPlannedPass>();
        if (variants is null) return list;
        bool pp = options.PerPixelLighting, shadows = options.Shadows;
        bool instanced = meshInstanced && EnableInstancing;
        void Add(LobbyTechnique? t, LobbyPassMask pass, LobbyFadePart part)
        {
            if (t is null) return;
            int i = list.FindIndex(p => p.Technique == t && p.Part == part);
            if (i >= 0) list[i] = list[i] with { Passes = list[i].Passes | pass };
            else list.Add(new LobbyPlannedPass(t, pass, part));
        }
        var opaquePart = fades ? LobbyFadePart.Opaque : LobbyFadePart.All;
        foreach (var (slot, pass) in new[] { (LobbyPassSlot.Shadow, LobbyPassMask.Shadow), (LobbyPassSlot.Std, LobbyPassMask.Main), (LobbyPassSlot.Mirror, LobbyPassMask.Mirror) })
        {
            if (slot == LobbyPassSlot.Shadow && !shadows) continue;
            Add(variants.Technique(slot, instanced, pp, shadows, fading: false), pass, opaquePart);
            if (fades) Add(variants.Technique(slot, false, pp, shadows, fading: true), pass, LobbyFadePart.Fading);
        }
        return list;
    }

    /// <summary>
    /// The logical path of a technique's Godot shader: <c>shaders/lobby/&lt;effect&gt;/&lt;technique&gt;.gdshader</c> for its
    /// first pass, <c>&lt;technique&gt;.&lt;n&gt;.gdshader</c> for pass n + 1 of a technique with several (the effect file's
    /// name without its extension, the technique as <c>materials.xml</c> spells it). A mod adds an effect or replaces a
    /// technique by shipping the file at that path.
    /// </summary>
    public static string ShaderPath(LobbyTechnique technique, int pass = 0) =>
        pass == 0 ? $"shaders/lobby/{technique.Effect}/{technique.Technique}.gdshader"
                  : $"shaders/lobby/{technique.Effect}/{technique.Technique}.{pass}.gdshader";
}
