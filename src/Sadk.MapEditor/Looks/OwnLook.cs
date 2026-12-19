using System.Text;
using System.Text.RegularExpressions;
using Core.Game.Rendering.Terrain;
using Sadk.Engine;
using Sadk.Formats.Resources;

namespace Core.MapEditor.Content;

/// <summary>
/// A ground look of the map's own (docs/remake/map-editor.md §4.5): a terrain type of <c>shaders/terrain/types.xml</c> that the map's
/// content mod adds (<see cref="OwnContent"/>), made in Edit, Ground looks from a base look's shaders. It is a type part (the text the
/// author edits: <c>terrain_uv</c> and <c>terrain_surface</c>, renderer.md §10.6), a light part and the wrappers the editor writes around
/// them (<see cref="GroundLooks.Wrapper"/>). Its type is named, not numbered (<c>map.&lt;id&gt;.&lt;key&gt;</c>): the table gives it its
/// number when it is read, so the looks of two maps or mods never meet (<see cref="TerrainTypes"/>), and a texture of the map names it in
/// its <c>type</c> (<see cref="OwnTexture.Look"/>). The remake's own: the original's editor has no looks of a map's own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record OwnLook
{
    /// <summary>
    /// The look's own key in the map (letters, digits, <c>_</c>), fixed when it is made: its type's name is
    /// <c>&lt;mod id&gt;.&lt;key&gt;</c> (<see cref="OwnContent.KeyOf"/>).
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// What the lists show for it (the type's <c>title</c>); its key when empty.
    /// </summary>
    public string Title { get; init; } = "";

    /// <summary>
    /// The light part: a file of <c>shaders/terrain/light/</c> by its name (<c>diffuse</c>, <c>specular</c>, or a mod's).
    /// </summary>
    public string Light { get; init; } = "diffuse";

    /// <summary>
    /// The material gets the environment cube map (<c>environmentCube</c>, as the swamp's: <c>env_cube</c>, <c>has_env_cube</c>).
    /// </summary>
    public bool EnvironmentCube { get; init; }

    /// <summary>
    /// The look mirrors (<c>mirror</c>, as the ice): its wrappers include the planar reflection (<c>sadk/reflection_planar</c>) and have
    /// a screen-space pair (<c>sadk/reflection_ssr</c>), so the type part may call <c>sadk_reflect</c>.
    /// </summary>
    public bool Mirror { get; init; }

    /// <summary>
    /// The type part's text, as the author wrote it.
    /// </summary>
    public required string Part { get; init; }
}

/// <summary>
/// The passes a ground look's wrappers are written for (<see cref="GroundLooks.Wrapper"/>).
/// </summary>
[ModApi(Since = "0.3")]
public enum LookWrapper
{
    /// <summary>The opaque pass (<c>solid</c>).</summary>
    Solid,

    /// <summary>The blend pass (<c>blend</c>).</summary>
    Blend,

    /// <summary>The opaque pass with the screen-space reflection (a mirroring look's <c>&lt;Reflection mode="ScreenSpace"&gt;</c>).</summary>
    ScreenSpaceSolid,

    /// <summary>The blend pass with the screen-space reflection.</summary>
    ScreenSpaceBlend,
}

/// <summary>
/// What a ground look's shaders are made of (docs/remake/map-editor.md §4.5), without Godot: the wrappers around its type part, the test
/// shaders that hold the part itself (tried before the look is kept, so nothing is written for a try), and a new look's start from a
/// look of the table (its type part, light and flags read from its wrapper). Every include a look writes is a <c>vfs://</c> path, so its
/// files work wherever they lie.
/// </summary>
[ModApi(Since = "0.3")]
public static class GroundLooks
{
    /// <summary>
    /// The folder of the light parts.
    /// </summary>
    public const string LightFolder = "shaders/terrain/light";

    /// <summary>
    /// The terrain's shared part, which a type part includes first.
    /// </summary>
    public const string Common = "vfs://shaders/terrain/common.gdshaderinc";

    // an include line of a wrapper (made at run time, not by the regex generator: the repository's audit reads the editor
    // without its source generators)
    static readonly Regex IncludeLine = new("""^[ \t]*#include[ \t]+"([^"]*)"[ \t]*$""", RegexOptions.Multiline);

    /// <summary>
    /// The wrappers a look has: the solid and blend pass, and for a mirroring look their screen-space pair.
    /// </summary>
    public static IEnumerable<LookWrapper> WrappersOf(OwnLook look) =>
        look.Mirror ? [LookWrapper.Solid, LookWrapper.Blend, LookWrapper.ScreenSpaceSolid, LookWrapper.ScreenSpaceBlend] : [LookWrapper.Solid, LookWrapper.Blend];

    /// <summary>
    /// A wrapper's text: <c>shader_type</c> first (the terrain on the graphics processor defines <c>TERRAIN_GPU</c> after that line), the
    /// blend pass's render mode and define, the reflection of a mirroring look, then <paramref name="part"/> (an include line, or the
    /// part's own text for a test shader), the light part and the pass.
    /// </summary>
    public static string Wrapper(OwnLook look, LookWrapper wrapper, string part)
    {
        bool blend = wrapper is LookWrapper.Blend or LookWrapper.ScreenSpaceBlend;
        bool ssr = wrapper is LookWrapper.ScreenSpaceSolid or LookWrapper.ScreenSpaceBlend;
        var b = new StringBuilder("shader_type spatial;\n");
        if (blend) b.Append("render_mode blend_mix, depth_draw_never;\n#define TERRAIN_BLEND_PASS\n");
        // reading the screen moves an opaque pass into Godot's transparent one; it writes depth there (the ice's ssr wrapper)
        else if (ssr) b.Append("render_mode depth_draw_always;\n");
        b.Append("// A ground look of a map's own, written by the map editor (Edit, Ground looks): reflection, type part, light, pass.\n");
        if (look.Mirror) b.Append($"#include \"vfs://shaders/sadk/reflection_{(ssr ? "ssr" : "planar")}.gdshaderinc\"\n");
        b.Append(part.EndsWith('\n') ? part : part + "\n");
        b.Append($"#include \"vfs://{LightFolder}/{look.Light}.gdshaderinc\"\n");
        b.Append($"#include \"vfs://shaders/terrain/passes/{(blend ? "blend" : "solid")}.gdshaderinc\"\n");
        return b.ToString();
    }

    /// <summary>
    /// A test shader of a look: the wrapper with the type part's text in place of its include, the part's relative includes written
    /// against <paramref name="folder"/> (where its file is to lie, <c>vfs://…</c>), and <c>TERRAIN_GPU</c> defined for the terrain on the
    /// graphics processor. <see cref="TestShader.PartLine"/> is the line the part starts on, to name an error by the part's own line.
    /// </summary>
    public static TestShader Test(OwnLook look, LookWrapper wrapper, string folder, bool gpu)
    {
        var part = ShaderIncludeLines.MakeAbsolute(look.Part, folder, out _).Replace("\r\n", "\n");
        var text = Wrapper(look, wrapper, "@@PART@@");
        int at = text.IndexOf("@@PART@@", StringComparison.Ordinal);
        if (gpu)
        {
            int end = text.IndexOf('\n') + 1;
            text = text[..end] + "#define TERRAIN_GPU\n" + text[end..];
            at += "#define TERRAIN_GPU\n".Length;
        }
        int line = text[..at].Count(c => c == '\n') + 1;
        return new TestShader(text.Replace("@@PART@@", part.TrimEnd('\n')), line, part.TrimEnd('\n').Count(c => c == '\n') + 1, wrapper, gpu);
    }

    /// <summary>
    /// A new look started from a look of the table (<see cref="TerrainType"/>: its solid wrapper, its title and its flags): its type part
    /// (the include of the solid wrapper that is neither its light part, its pass nor a reflection; its relative includes made
    /// <c>vfs://</c> paths), its light part and its flags. <paramref name="read"/> gives a logical path's text, or null. Null with
    /// <paramref name="problem"/> when the wrapper or its part cannot be read.
    /// </summary>
    /// <param name="solidWrapper">the look's solid wrapper (a logical path)</param>
    /// <param name="title">the look's title</param>
    /// <param name="mirror">the look reads the mirror</param>
    /// <param name="environmentCube">the look reads the environment cube map</param>
    /// <param name="read">a logical path's text, or null</param>
    /// <param name="problem">what kept the look from being read</param>
    public static OwnLook? From(string solidWrapper, string title, bool mirror, bool environmentCube, Func<string, string?> read, out string? problem)
    {
        problem = null;
        if (read(solidWrapper) is not { } solid)
        {
            problem = $"{solidWrapper}: not found";
            return null;
        }
        string folder = "vfs://" + Dir(solidWrapper);
        string? light = null, part = null;
        foreach (Match m in IncludeLine.Matches(solid.Replace("\r\n", "\n")))
        {
            var path = m.Groups[1].Value;
            var full = TextResourcePaths.IsRelative(path) ? TextResourcePaths.Join(folder, path) : path;
            if (full is null || !full.StartsWith("vfs://", StringComparison.Ordinal)) continue;
            var logical = full["vfs://".Length..];
            var name = logical[(logical.LastIndexOf('/') + 1)..];
            if (logical.StartsWith(LightFolder + "/", StringComparison.Ordinal)) light ??= Path.GetFileNameWithoutExtension(name);
            else if (logical.Contains("/passes/", StringComparison.Ordinal) || name.StartsWith("reflection", StringComparison.Ordinal)) continue;
            else part ??= logical;
        }
        if (part is null || read(part) is not { } text)
        {
            problem = $"{solidWrapper}: no type part {(part is null ? "included" : part + " found")}";
            return null;
        }
        return new OwnLook
        {
            Key = "", Title = title, Light = light ?? "diffuse", EnvironmentCube = environmentCube, Mirror = mirror,
            Part = ShaderIncludeLines.MakeAbsolute(text, "vfs://" + Dir(part), out _),
        };
    }

    /// <summary>
    /// The light parts a look can choose: the files of <see cref="LightFolder"/> by name, ordered (<paramref name="files"/>: logical paths).
    /// </summary>
    public static List<string> Lights(IEnumerable<string> files) =>
        files.Where(f => f.StartsWith(LightFolder + "/", StringComparison.Ordinal) && f.EndsWith(".gdshaderinc", StringComparison.Ordinal)
                         && f.IndexOf('/', LightFolder.Length + 1) < 0)
            .Select(f => Path.GetFileNameWithoutExtension(f)).Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The light part a look's wrapper names, or null.
    /// </summary>
    public static string? LightOf(string wrapper)
    {
        foreach (Match m in IncludeLine.Matches(wrapper.Replace("\r\n", "\n")))
        {
            var p = m.Groups[1].Value;
            int at = p.IndexOf(LightFolder + "/", StringComparison.Ordinal);
            if (at >= 0) return Path.GetFileNameWithoutExtension(p[(at + LightFolder.Length + 1)..]);
        }
        return null;
    }

    // a look of the table
    internal static OwnLook? From(TerrainType type, Func<string, string?> read, out string? problem) =>
        From(type.Solid, type.Shown, type.Mirror, type.EnvironmentCube, read, out problem);

    static string Dir(string logical) => logical.LastIndexOf('/') is var i and > 0 ? logical[..i] : "";
}

/// <summary>
/// A look's test shader (<see cref="GroundLooks.Test"/>): its text, the line its type part starts on and how many lines it has.
/// </summary>
/// <param name="Code">the shader's text</param>
/// <param name="PartLine">the line (from 1) the type part starts on</param>
/// <param name="PartLines">the type part's lines</param>
/// <param name="Wrapper">the pass it is written for</param>
/// <param name="Gpu">compiled for the terrain on the graphics processor (<c>TERRAIN_GPU</c>)</param>
[ModApi(Since = "0.3")]
public sealed record TestShader(string Code, int PartLine, int PartLines, LookWrapper Wrapper, bool Gpu)
{
    /// <summary>
    /// The type part's line of a line of the test shader, or null when the line is outside the part.
    /// </summary>
    public int? PartLineOf(int line) => line >= PartLine && line < PartLine + PartLines ? line - PartLine + 1 : null;
}
