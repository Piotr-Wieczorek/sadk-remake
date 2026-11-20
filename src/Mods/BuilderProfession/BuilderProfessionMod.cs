using Sadk.Engine.Mods;

namespace BuilderProfession;

/// <summary>
/// builderprofession, "Builder uses building profession" (docs/remake/mods.md §14.4, a settler's profession changed in place):
/// when a construction is done, its builder becomes the building's first worker where it stands instead of walking back to a
/// depot (<see cref="BuilderBecomesWorker"/>, a layer over core.game's <c>construction.builderFinished</c>). Switched by a match
/// setting of its own (<see cref="BuilderProfessionSettings"/>, on core.game's GAME tab of the options), on by default; switched
/// off, every call passes to the original's rule, so the match runs the original's code and checksums.
/// </summary>
public sealed class BuilderProfessionMod : IMod
{
    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new BuilderProfessionSettings());
}

/// <summary>
/// The mod's switch (mods.md §6.2): a match setting, so it is part of the match (saved, logged and checksummed;
/// <c>World.MatchSettings</c>): a match starts with the options' value and keeps it; a change applies to new matches. Labelled
/// on the Options screen by
/// <c>!builderprofession.builderUsesBuildingProfession</c>.
/// </summary>
public sealed class BuilderProfessionSettings : ISettingsStage
{
    /// <summary>
    /// <see cref="BuilderBecomesWorker"/> on or off.
    /// </summary>
    public const string Switch = "builderUsesBuildingProfession";

    public void Declare(ModSettings settings)
    {
        settings.Section("builderprofession", tab: "game");
        settings.Bool(Switch, true, SettingScope.Match, "Builder uses building profession: a finished building's builder becomes its first worker");
    }
}
