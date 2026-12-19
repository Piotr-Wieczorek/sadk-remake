using Sadk.Engine.Mods;

namespace Sadk.Tests;

/// <summary>
/// Where a test registers what a mod would (mods.md §14.5): the current scope of registries (the process-wide one, as the
/// tests load no client mod set around it), as the owner <c>test</c>. A registration's result takes it away again.
/// </summary>
static class TestRegistrar
{
    public static Registrar To => RegistrySet.Current.For("test");
}
