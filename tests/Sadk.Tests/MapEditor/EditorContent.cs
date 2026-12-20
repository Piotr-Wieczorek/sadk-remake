using System.Runtime.CompilerServices;
using Core.MapEditor;
using Sadk.Engine.Mods;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// core.mapeditor's knowledge of a map's content (<see cref="MapEditorMod.RegisterMapContent"/>: the object list's sections, the map
/// content kinds, the picture kinds) in the process's registries for every test, as the editor's mod set has them: Copy, Mirror,
/// Rotate, Resize, the format survey and the import go over what is registered.
/// </summary>
static class EditorContent
{
    [ModuleInitializer]
    internal static void Register() => MapEditorMod.RegisterMapContent(RegistrySet.Default.For("core.mapeditor"));
}
