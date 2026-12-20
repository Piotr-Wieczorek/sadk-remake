namespace Sadk.Engine.Mods;

/// <summary>
/// What takes a loaded mod set's content (mods.md §14.5): <see cref="Use"/> once the set is loaded, in the registry's order;
/// <see cref="Release"/> before the set unloads, in the reverse order; <see cref="Released"/> after it unloaded, in the order of
/// use, for the consumers still standing then (the host's: a mod's go with it).
/// </summary>
/// <param name="Use">takes the set's content</param>
/// <param name="Release">lets it go while the set is still loaded; null for nothing to do</param>
/// <param name="Released">builds again from what is left once the set's layers are gone; null for nothing to do</param>
[ModApi(Since = "0.4")]
public sealed record ModSetConsumer(Action<ModSet> Use, Action<ModSet>? Release = null, Action? Released = null);

/// <summary>
/// The mod set's consumers as an ordered registry (<c>engine.modSetConsumers</c>), which a host walks when it has loaded a set
/// and before and after it unloads one (<see cref="UseAll"/>, <see cref="ReleaseAll"/>, <see cref="ReleasedAll"/>). The game's
/// host registers its own in the set's scope before the set loads, at the orders of <see cref="Host"/>: the documents of Godot's
/// resource loader, the text tables, the UI theme, the sounds, the mouse cursors, the intents, the kept settings. A mod adds
/// one of its own (after the host's without an order: the registry's default order is 1000) or wraps one of the host's.
/// <code><![CDATA[
/// ctx.Register(ModSetConsumers.Registry, "mymod.index", new ModSetConsumer(set => Index(set.Documents), _ => index.Clear()),
///     after: ModSetConsumers.Host.Theme);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class ModSetConsumers
{
    /// <summary>
    /// The consumers by name, in order.
    /// </summary>
    public static readonly RegistryKey<ModSetConsumer> Registry = new("engine.modSetConsumers") { DefaultOrder = 1000 };

    /// <summary>
    /// The names and orders of the game host's consumers (<c>Sadk.Game.GameMods</c>).
    /// </summary>
    public static class Host
    {
        /// <summary>
        /// The set's merged and patched documents in Godot's resource loader (<c>doc://</c>).
        /// </summary>
        public const string Documents = "engine.documents";

        /// <summary>
        /// The text tables of the set's layers.
        /// </summary>
        public const string Text = "engine.text";

        /// <summary>
        /// The UI theme of the set's layers.
        /// </summary>
        public const string Theme = "engine.theme";

        /// <summary>
        /// The sounds: the registry's records, the layers' files, the music tables, the audio rules.
        /// </summary>
        public const string Audio = "engine.audio";

        /// <summary>
        /// The mouse cursors (<c>cursors.xml</c> of the set's layers).
        /// </summary>
        public const string Cursors = "engine.cursors";

        /// <summary>
        /// The set's intent table under the run's intent bus.
        /// </summary>
        public const string Intents = "engine.intents";

        /// <summary>
        /// The mods' settings the player changes, kept in the mod profile.
        /// </summary>
        public const string Settings = "engine.settings";

        /// <summary>
        /// The orders of the host's consumers, in their order.
        /// </summary>
        public static IReadOnlyList<(string Name, int Order)> Orders { get; } =
        [
            (Documents, 100), (Text, 200), (Theme, 300), (Audio, 400), (Cursors, 500), (Intents, 600), (Settings, 700),
        ];
    }

    /// <summary>
    /// Every consumer's <see cref="ModSetConsumer.Use"/>, in order.
    /// </summary>
    public static void UseAll(Registry<ModSetConsumer> consumers, ModSet set)
    {
        foreach (var e in consumers.Entries) e.Value.Use(set);
    }

    /// <summary>
    /// Every consumer's <see cref="ModSetConsumer.Release"/>, in the reverse order, while the set is still loaded.
    /// </summary>
    public static void ReleaseAll(Registry<ModSetConsumer> consumers, ModSet set)
    {
        var entries = consumers.Entries;
        for (int i = entries.Count - 1; i >= 0; i--) entries[i].Value.Release?.Invoke(set);
    }

    /// <summary>
    /// The <see cref="ModSetConsumer.Released"/> of the consumers still standing after the set unloaded, in order.
    /// </summary>
    public static void ReleasedAll(Registry<ModSetConsumer> consumers)
    {
        foreach (var e in consumers.Entries) e.Value.Released?.Invoke();
    }
}
