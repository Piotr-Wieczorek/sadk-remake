using Sadk.Engine.Mods;

namespace BuilderProfession;

/// <summary>
/// builderprofession, "Builder uses building profession" (docs/remake/mods.md §14.4, a settler's profession changed in place):
/// a builder sent to a new building with a worker slot leaves the depot as its worker, the worker's tool paid there and drawn
/// in the worker's look on his way and on the site (<see cref="BuilderSentAsWorker"/>), and when the construction is done he
/// becomes the building's first worker where he stands instead of walking back to a depot (<see cref="BuilderBecomesWorker"/>,
/// a layer over core.game's <c>construction.builderFinished</c>). Switched by a match setting of its own
/// (<see cref="BuilderProfessionSettings"/>, on the Game tab of the options), on by default; switched off, nothing is
/// promised and every call passes to the original's rule, so the match runs the original's code and checksums.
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
    /// <see cref="BuilderSentAsWorker"/> and <see cref="BuilderBecomesWorker"/> on or off.
    /// </summary>
    public const string Switch = "builderUsesBuildingProfession";

    /// <summary>
    /// Whether the switch is on in <paramref name="world"/>'s match (<c>builderprofession.builderUsesBuildingProfession</c>); false
    /// in a world whose mod set does not declare it.
    /// </summary>
    public static bool IsOn(Sadk.Engine.Simulation.World world) =>
        world.MatchSettings.Has(FullName) && world.MatchSettings.Get<bool>(FullName);

    const string FullName = "builderprofession." + Switch;

    public void Declare(ModSettings settings)
    {
        settings.Section("builderprofession", tab: "game");
        settings.Bool(Switch, true, SettingScope.Match, "Builder uses building profession: the builder walks out as the new building's worker");
    }
}
