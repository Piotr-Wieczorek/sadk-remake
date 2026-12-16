namespace Core.Game.Rendering.Hud;

/// <summary>
/// A HUD button: built under the element <paramref name="parent"/> (null: built with the element it lies under) as a
/// <c>roundingamebutton</c>, a click emitting <paramref name="intent"/> (null: drawn disabled, a button whose panel the
/// remake does not have yet). The base game's <c>btBack</c>, <c>btForward</c> (cycling the selection, S 005eb850),
/// <c>btSettings</c> (<c>core.game.settings</c>, the key L; the intent is also the input action whose keys the tooltip names) and <c>btInfoMap1..3</c>
/// (<c>core.game.infomap</c>, space; the overlay layers <c>core.game.infomap.productivity</c>, <c>.military</c>, M).
/// </summary>
public sealed class HudButtonWidget(string? parent, string? intent) : IHudWidget
{
    public void Build(HudWidgetContext hud)
    {
        if (parent is not null) hud.Under(parent, "roundingamebutton");
        if (intent is not null)
        {
            hud.Press(() => hud.Intents.Emit(intent));
            hud.KeyAction(intent);
        }
        else hud.Disable();
    }
}
