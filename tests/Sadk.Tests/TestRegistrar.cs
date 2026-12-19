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

/// <summary>
/// What a test registers under an owner of its own (a mod's client entry called by reflection, which registers many
/// things through one <see cref="Registrar"/>): disposing takes every entry of that owner away again.
/// </summary>
sealed class OwnerRegistration(string owner) : IDisposable
{
    readonly RegistrySet scope = RegistrySet.Current;

    public Registrar To => scope.For(owner);

    public void Dispose() => scope.RemoveOwner(owner);
}
