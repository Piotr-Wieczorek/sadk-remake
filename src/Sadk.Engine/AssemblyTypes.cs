using System.Reflection;

namespace Sadk.Engine;

/// <summary>
/// The types of a mod's or the engine's assembly, for the loaders that look through them (entry points, game commands and
/// systems, intents, the classes XML definitions name).
/// </summary>
public static class AssemblyTypes
{
    /// <summary>
    /// The assembly's types that load. When some do not (a type whose base or field type comes from an assembly that cannot
    /// be found), the others are returned and <paramref name="problem"/> hears <c>&lt;assembly&gt;: &lt;the loader's first
    /// message&gt;</c>.
    /// </summary>
    public static Type[] LoadableTypes(Assembly assembly, Action<string>? problem = null)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e)
        {
            problem?.Invoke($"{assembly.GetName().Name}: {e.LoaderExceptions.FirstOrDefault()?.Message}");
            return e.Types.OfType<Type>().ToArray();
        }
    }
}
