using Core.Game.Transport;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace MatchPieceMod;

/// <summary>
/// matchpiece, "Route toll" (mod-surface.md P17): a named piece and a system that each match switches on or off by a match
/// setting, the piece with a match setting as its parameter. Without Harmony and on the marked surface only.
/// </summary>
public sealed class MatchPieceMod : IMod
{
    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new TollSettings());
}

/// <summary>
/// The mod's match settings (<see cref="SettingScope.Match"/>): a match starts with the options' values and keeps them; its
/// saves and command log record them, and a joiner takes the host's.
/// </summary>
public sealed class TollSettings : ISettingsStage
{
    /// <summary>
    /// The switch of <see cref="TollRouter"/> and <see cref="Treasury"/>: off by default.
    /// </summary>
    public const string Toll = "toll";

    /// <summary>
    /// The coins a route pays.
    /// </summary>
    public const string Coins = "tollCoins";

    public void Declare(ModSettings settings)
    {
        settings.Section("matchpiece", tab: "game");
        settings.Bool(Toll, false, SettingScope.Match, "Every route a carrier is given pays a toll");
        settings.Int(Coins, 2, 1, 9, SettingScope.Match, "The coins a route pays");
    }
}

/// <summary>
/// The next hop below (core.game's router, or a mod's), with a toll: every route it hands out (a probe is not charged) pays
/// <see cref="Coins"/> into the <see cref="Treasury"/>. In a match whose <c>toll</c> is off the class is not in the stack.
/// It keeps nothing of the match: the coins are the system's state, saved and checksummed.
/// </summary>
[SlotImplementation(TransportNames.NextHop, Setting = TollSettings.Toll)]
public sealed class TollRouter(INextHop below) : NetNextHop(below)
{
    /// <summary>
    /// The match's <c>tollCoins</c>, set when the match's world is made.
    /// </summary>
    [MatchSetting(TollSettings.Coins)] public int Coins { get; set; } = 1;

    public override MapPos NextHop(in NextHopContext hop)
    {
        if (hop.Purpose == NextHopPurpose.Route) hop.Transport.World.System<Treasury>().Collected += Coins;
        return base.NextHop(hop);
    }
}

/// <summary>
/// The tolls collected: a system that only a match with <c>toll</c> on has.
/// </summary>
[SimSystem("matchpiece.treasury", After = "core.game.transport", Setting = TollSettings.Toll)]
public sealed class Treasury : SimSystem
{
    /// <summary>
    /// The coins collected since the match began.
    /// </summary>
    [Saved] public int Collected { get; set; }
}
