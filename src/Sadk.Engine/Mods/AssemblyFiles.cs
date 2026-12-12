using System.Reflection;

namespace Sadk.Engine.Mods;

/// <summary>
/// Where a loaded assembly's file is. Godot loads a project's assemblies from their bytes when the game runs from the Godot
/// project (its <c>PluginLoadContext</c>, so a build can replace the files meanwhile): such an assembly names no
/// <see cref="Assembly.Location"/>, its file lies in the program's folder (<c>.godot/mono/temp/bin/&lt;configuration&gt;/</c>). In
/// an exported game and the headless programs the assembly names its file itself.
/// </summary>
static class AssemblyFiles
{
    /// <summary>
    /// The assembly's file, or null: an assembly made from bytes that has none in the program's folder (a mod's).
    /// </summary>
    public static string? Of(Assembly assembly)
    {
        if (assembly.Location is { Length: > 0 } location) return location;
        var file = Path.Combine(AppContext.BaseDirectory, $"{assembly.GetName().Name}.dll");
        return File.Exists(file) ? file : null;
    }
}
