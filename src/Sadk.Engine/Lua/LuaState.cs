namespace Sadk.Engine.Lua;

/// [stub, filled by the Lua host work] One Lua state of a context and profile (lua.md §2.2, §2.3), on the MoonSharp
/// fork (`Sadk.Lua`).
public sealed partial class LuaState : IDisposable
{
    /// Installs a binding class as the global table it names.
    public void Install(LuaLibrary library) => throw new NotImplementedException("Lua host: Sadk.Lua work");

    public void Dispose() { }
}
