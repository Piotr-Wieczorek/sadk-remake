using Godot;

namespace Core.MapEditor.Content;

/// <summary>
/// One error of a shader's compilation: the file Godot names (empty for the shader's own text), its line and what it says.
/// </summary>
/// <param name="File">the file the error is in: an include's path, or empty for the shader's own text</param>
/// <param name="Line">the line (from 1) in that file</param>
/// <param name="Text">what the compiler says</param>
internal sealed record ShaderError(string File, int Line, string Text);

/// <summary>
/// A shader compiled from text with what Godot's compiler says about it (docs/remake/map-editor.md §4.5): Godot reports a shader's errors
/// only to its log, so a logger of the engine's (<see cref="OS.AddLogger"/>) catches the shader errors while the shader is compiled. The
/// rendering server compiles a shader's text when a material first takes it (measured in Godot 4.7.2: setting the text alone compiles
/// nothing), so a material made for the purpose takes it inside the logger's time; the graphics driver's own compilation runs later,
/// when the shader is first drawn. Godot names a line of the shader's own text by the text as given, includes not counted.
/// </summary>
internal static partial class ShaderCheck
{
    /// <summary>
    /// The shader of a text and its errors (none: it compiled).
    /// </summary>
    public static (Shader Shader, List<ShaderError> Errors) Compile(string code)
    {
        var capture = new Capture();
        OS.AddLogger(capture);
        Shader shader;
        try
        {
            shader = new Shader { Code = code };
            // the material's taking the shader compiles it, in this call
            using var material = new ShaderMaterial { Shader = shader };
            RenderingServer.ForceSync();
        }
        finally { OS.RemoveLogger(capture); }
        return (shader, capture.Take());
    }

    sealed partial class Capture : Logger
    {
        readonly List<ShaderError> errors = new();

        public List<ShaderError> Take()
        {
            lock (errors) return errors.ToList();
        }

        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if (errorType != (int)ErrorType.Shader) return;
            lock (errors) errors.Add(new ShaderError(file ?? "", line, rationale is { Length: > 0 } ? rationale : code));
        }
    }
}
