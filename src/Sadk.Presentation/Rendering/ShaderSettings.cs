using Godot;
using Sadk.Presentation.Assets;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The render settings a shader compiles against (docs/remake/renderer.md §7.3): the code of the include
/// <c>shaders/sadk/settings.gdshaderinc</c>, written from the settings as <c>#define</c> lines, so a shader leaves out the
/// code of a feature that is switched off instead of running it with nothing to do. Godot compiles every shader that
/// includes the file anew when its code changes; the game's own lit shaders reach it through
/// <c>shaders/sadk/lit.gdshaderinc</c>, and a mod's shader includes it the same way:
/// <code><![CDATA[
/// #include "vfs://shaders/sadk/settings.gdshaderinc"
/// #ifdef SADK_NO_SHADOWS
/// render_mode shadows_disabled;
/// #endif
/// ]]></code>
/// <list type="table">
/// <item><term><c>SADK_NO_SHADOWS</c></term><description>defined while the sun casts no shadows
/// (<see cref="RenderSettings.Shadows"/> off)</description></item>
/// </list>
/// A setting belongs here only when a shader must be compiled differently for it (a render mode, code left out); a value a
/// shader reads is a global uniform (<see cref="RenderGlobals"/>), which costs no compilation when it changes.
/// </summary>
public static class ShaderSettings
{
    /// <summary>
    /// The include's logical path.
    /// </summary>
    public const string Include = "shaders/sadk/settings.gdshaderinc";

    // held so that the resource cache keeps the one include every shader resolves the path to
    static ShaderInclude? include;

    /// <summary>
    /// The include's code for the settings.
    /// </summary>
    public static string Code(RenderSettings settings)
    {
        var code = new System.Text.StringBuilder("// written by the engine from the render settings (Rendering/ShaderSettings.cs)\n");
        if (!settings.Shadows) code.Append("#define SADK_NO_SHADOWS\n");
        return code.ToString();
    }

    /// <summary>
    /// Writes the include's code for the settings when it differs from what the include holds (main thread). A world
    /// renderer calls it before its layers load their shaders and whenever its settings change; a change compiles the
    /// shaders that include the file anew, which takes a moment once.
    /// </summary>
    public static void Apply(RenderSettings settings)
    {
        // asked for each time: after the file system's layers changed the path may be another resource
        include = ResourceLoader.Load<ShaderInclude>(VfsResourceLoader.PathOf(Include));
        if (include is null) return;
        string code = Code(settings);
        if (include.Code != code) include.Code = code;
    }
}
