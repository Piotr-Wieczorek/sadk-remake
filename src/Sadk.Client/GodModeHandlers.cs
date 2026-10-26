using Core.Game.Debug;
using Godot;
using Sadk.Engine.Intents;

namespace Core.Game.Rendering;

/// <summary>
/// <c>core.game.godmode {on, player}</c>: the remake's debug god mode switched during a match (<see cref="DebugGodMode"/>, for
/// the local player unless <c>player</c> names a slot); an unattended run reaches it through <c>core.game.uiscript</c>
/// (<c>40 core.game.godmode?on=true</c>). The original has no such switch; a network match refuses the command.
/// </summary>
public sealed class GodModeHandlers
{
    readonly CurrentMatch match;

    public GodModeHandlers(CurrentMatch match) => this.match = match;

    [Handler("core.game.godmode")]
    void Switch(GodModeParams p)
    {
        if (match.Host is not { } host) return;
        GD.Print($"core.game.godmode: {(p.On ? "on" : "off")} for {(p.Player < 0 ? "the local player" : $"slot {p.Player}")}: {host.Submit(new DebugGodMode(p.Player, p.On))}");
    }
}

/// <summary>
/// The god mode's switch: on or off, and the slot (−1 the local player).
/// </summary>
public sealed record GodModeParams(bool On = true, int Player = -1);
