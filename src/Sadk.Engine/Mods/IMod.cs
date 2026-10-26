namespace Sadk.Engine.Mods;

/// <summary>
/// A mod's simulation-side entry point (docs/remake/mods.md §7.2): one class per simulation assembly. <c>OnLoad</c> runs
/// in load order before the settings stage, so Harmony patches are in place before the engine code they change
/// runs. Everything a mod registers goes through its <c>ModContext</c>, so that unloading the mod set (in-process, the
/// maintainer's decision 2026-10-15) can take it all back.
/// </summary>
[ModApi]
public interface IMod
{
    void OnLoad(ModContext ctx);

    /// <summary>
    /// Called before the mod's patches and registrations are removed; release what the mod keeps itself (static
    /// fields, events of other mods' objects). The engine removes everything registered through the context.
    /// </summary>
    void OnUnload(ModContext ctx) { }
}

/// <summary>
/// A client assembly's entry point (mods.md §7.2): presentation registrations, called after every simulation entry
/// point. Client code may reference Godot; it never changes simulation state (mods.md §7.6).
/// </summary>
[ModApi]
public interface IClientMod
{
    void OnLoad(ModContext ctx);
    void OnUnload(ModContext ctx) { }
}
