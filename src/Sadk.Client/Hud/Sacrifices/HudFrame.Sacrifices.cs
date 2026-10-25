using Core.Game.Rendering.Hud.Sacrifices;
using Core.Game.Rendering.Panels;
using Core.Game.Rendering.Selection;

namespace Core.Game.Rendering.Hud;

// the sacrifice bar and the sacrifice effect of the game screen's frame
public sealed partial class HudFrame
{
    /// <summary>
    /// The sacrifice bar top right (<see cref="SacrificeBar"/>), once attached.
    /// </summary>
    public SacrificeBar? Sacrifices { get; private set; }

    /// <summary>
    /// The picture played when a sacrifice starts (<see cref="SacrificeStartedEffect"/>), once attached.
    /// </summary>
    public SacrificeStartedEffect? SacrificeEffect { get; private set; }

    /// <summary>
    /// Attaches the sacrifice bar (<c>sacrificePanel</c>, under the HUD root after the goods bar, <c>Game::SetupHud</c> S 005ed700)
    /// and the sacrifice effect (<c>sacrificestartedeffect</c>, hidden until a sacrifice starts; it comes to the front when it plays).
    /// </summary>
    public void AttachSacrifices(UiBuilder ui, GoodIcons icons, int local)
    {
        if (Root is null) return;
        var e = Root.Child("sacrificePanel");
        if (e.Exists) Sacrifices = new SacrificeBar(ui, Top(ui, e, "picture"), e, icons, host, local);
        var effect = Root.Child("sacrificestartedeffect");
        if (effect.Exists) SacrificeEffect = new SacrificeStartedEffect(Top(ui, effect, "picture"), local);
    }
}
