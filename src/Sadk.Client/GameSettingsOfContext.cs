using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// The original's presentation settings of a render context.
/// </summary>
public static class GameSettingsOfContext
{
    /// <summary>
    /// The original's presentation settings (<c>game/settings/*.xml</c> through the presentation documents, so a mod's patch
    /// of <c>terrain_static_data.xml</c> or <c>graphics.xml</c> counts), read once per context, with the sections the mods'
    /// readers read (<see cref="GameSettingsSections"/>).
    /// </summary>
    public static GameSettings GameSettings(this RenderContext rc) =>
        rc.Shared(() => Sadk.Formats.Settings.GameSettings.Load(name => rc.Document($"game/settings/{name}"), "",
            GameSettingsSections.Registry.Current.Entries.Select(e => e.Value)));
}

/// <summary>
/// The readers of a mod's own sections of the settings files (docs/remake/mods.md §14.5): every render context's
/// <see cref="GameSettingsOfContext.GameSettings"/> runs them after the original's, each over its file's merged and patched
/// document, and keeps what they read by name (<see cref="Sadk.Formats.Settings.GameSettings.Section{T}"/>). They go with the
/// mod.
/// <code><![CDATA[
/// ctx.Register(GameSettingsSections.Registry, "mymod.mist",
///     new GameSettingsSection("mymod.mist", "graphics.xml", doc => doc.Root?.Element("MyModMist") is { } e ? new Mist(e) : null));
/// // in a layer: rc.GameSettings().Section<Mist>("mymod.mist")
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class GameSettingsSections
{
    /// <summary>
    /// The readers by section name, in the order registered.
    /// </summary>
    public static readonly RegistryKey<GameSettingsSection> Registry = new("core.game.gameSettingsSections", RegistryTie.Registration);
}
