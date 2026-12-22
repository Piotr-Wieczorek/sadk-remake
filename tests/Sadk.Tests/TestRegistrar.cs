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

/// <summary>
/// A scope of registries of a test's own (mods.md §14.5) inside the process-wide one, the current one (<see cref="RegistrySet.Current"/>) on the test's
/// thread until it is disposed: what the test registers, and what the mod sets it loads register, is seen by it alone, so tests
/// that register run beside each other and beside the rest. Scopes are disposed in the reverse of their order and on the thread
/// that opened them (a test that awaits may come back on another one); anything else throws, as it would leave the scope
/// current for the tests that thread runs next.
/// </summary>
sealed class TestScope : IDisposable
{
    readonly RegistrySet scope = RegistrySet.Default.OpenScope("test");
    readonly IDisposable used;

    public TestScope() => used = RegistrySet.Use(scope);

    /// <summary>
    /// A scope with an edit kind registered in it (the spawn points' kind, which core.mapeditor registers when it loads).
    /// </summary>
    public static TestScope With(Core.Game.Editing.IEditObjectKind kind)
    {
        var made = new TestScope();
        Core.Game.Editing.EditObjectKinds.Register(made.scope.For("test"), kind);
        return made;
    }

    public void Dispose()
    {
        if (!ReferenceEquals(RegistrySet.Current, scope))
            throw new InvalidOperationException("a test scope is disposed out of its order or on another thread than the one that opened it");
        used.Dispose();
        scope.Dispose();
    }
}
