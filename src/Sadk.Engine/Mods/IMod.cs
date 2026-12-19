namespace Sadk.Engine.Mods;

/// <summary>
/// A mod's simulation-side entry point (docs/remake/mods.md §7.2): one class per simulation assembly. <c>OnLoad</c> runs in
/// load order before the settings stage, so Harmony patches are in place before the engine code they change runs;
/// <c>OnReady</c> runs once the whole set is loaded, its settings read, its registry frozen and its catalogs built, so a mod
/// reads there what it could not yet read in <c>OnLoad</c>. Everything a mod registers goes through its <c>ModContext</c>, so
/// that unloading the mod set (in-process, the maintainer's decision 2026-10-15) can take it all back.
/// </summary>
[ModApi]
public interface IMod
{
    /// <summary>
    /// The mod's code is loaded: Harmony patches and registrations (stages, Lua libraries, asset loaders, open registries,
    /// services). The settings have no values yet and the registry is empty.
    /// </summary>
    void OnLoad(ModContext ctx);

    /// <summary>
    /// The mod set is loaded: every mod's settings have their values (<see cref="ModContext.Settings"/>), the registry is frozen
    /// (<see cref="ModContext.Registry"/>), the simulation's catalog, the presentation documents and the intents are built, and
    /// every mod's <c>OnLoad</c> has run, so the services the mods offer are there (<see cref="ModContext.Services"/>). Called
    /// in load order, after every mod's <c>OnLoad</c>; an exception is a load error of the mod.
    /// </summary>
    void OnReady(ModContext ctx) { }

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
    /// <summary>
    /// The mod's client code is loaded, after every simulation entry point's <c>OnLoad</c>.
    /// </summary>
    void OnLoad(ModContext ctx);

    /// <summary>
    /// The mod set is loaded, as for <see cref="IMod.OnReady"/>; after every simulation entry point's <c>OnReady</c>.
    /// </summary>
    void OnReady(ModContext ctx) { }

    void OnUnload(ModContext ctx) { }
}
