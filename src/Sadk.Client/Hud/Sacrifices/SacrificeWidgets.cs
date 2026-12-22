using Sadk.Session;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud.Sacrifices;

/// <summary>
/// <c>sacrificePanel</c> under the HUD root after the goods bar (<c>Game::SetupHud</c> S 005ed700): the sacrifice bar top
/// right (<see cref="SacrificeBar"/>, ingame-ui.md §3.8.9); a click on a bar button selects its building.
/// </summary>
public sealed class SacrificeBarWidget : IHudWidget, ISacrificeBarHud
{
    public const string ElementName = "sacrificePanel";

    /// <summary>
    /// The sacrifice bar.
    /// </summary>
    public SacrificeBar? Bar { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var c = hud.Match;
        IMatchHost host = c.Host;
        var build = hud.Build;
        var bar = Bar = new SacrificeBar(hud.Ui, hud.Top("picture"), hud.Element, c.Icons.Goods, host, c.Local);
        bar.BuildingClicked += (id, cursor) => SacrificeBar.SelectBuilding(build, id, cursor);
        hud.Offer<ISacrificeBarHud>(this);
    }
}

/// <summary>
/// <c>sacrificestartedeffect</c> under the HUD root, hidden until a sacrifice starts (<see cref="SacrificeStartedEffect"/>; it
/// comes to the front when it plays), from the records' events; not from the build's record (a load's restarted
/// sacrifices): [known] <c>Game::OnSacrificeStarted</c> S 005eae20 returns while <c>Game+0xfff4</c> localPlayerEntry is null;
/// the ctor S 005ee5d0 and <c>OnLeave</c> S 005eb030 null it, and <c>OnEnter</c> S 005eed00 sets it only after
/// <c>BuildWorld</c> S 00784d40, inside which a load's PostLoad (<c>GameFile_FinishLoad</c> S 005aa1b0 → S 0065f540) raises the
/// sacrifices' start. The minimap still hears it (S 005eb2e0 forwards to it first).
/// </summary>
public sealed class SacrificeEffectWidget : IHudWidget, ISacrificeEffectHud
{
    public const string ElementName = "sacrificestartedeffect";

    /// <summary>
    /// The effect.
    /// </summary>
    public SacrificeStartedEffect? Effect { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        Effect = new SacrificeStartedEffect(hud.Top("picture"), hud.Match.Local);
        hud.Offer<ISacrificeEffectHud>(this);
    }

    public void Note(SimEvent e, int tick)
    {
        if (tick >= 0) Effect?.Note(e);
    }
}
