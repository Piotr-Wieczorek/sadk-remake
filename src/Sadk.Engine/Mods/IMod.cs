namespace Sadk.Engine.Mods;

/// A mod's simulation-side entry point (docs/remake/mods.md §7.2): one class per simulation assembly. `OnLoad` runs
/// in load order before the settings stage, so Harmony patches are in place before the engine code they change
/// runs. Everything a mod registers goes through its `ModContext`, so that unloading the mod set (in-process, the
/// maintainer's decision 2026-10-15) can take it all back.
public interface IMod
{
    void OnLoad(ModContext ctx);

    /// Called before the mod's patches and registrations are removed; release what the mod keeps itself (static
    /// fields, events of other mods' objects). The engine removes everything registered through the context.
    void OnUnload(ModContext ctx) { }
}

/// A client assembly's entry point (mods.md §7.2): presentation registrations, called after every simulation entry
/// point. Client code may reference Godot; it never changes simulation state (mods.md §7.6).
public interface IClientMod
{
    void OnLoad(ModContext ctx);
    void OnUnload(ModContext ctx) { }
}
