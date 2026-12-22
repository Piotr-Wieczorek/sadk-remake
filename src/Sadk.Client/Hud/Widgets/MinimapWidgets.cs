using Godot;
using Core.Game.Rendering.Minimap;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// <c>miniMap</c> under the HUD root (<c>Game::SetupHud</c> S 005ed700): the minimap (<see cref="MinimapView"/>, bottom right),
/// which takes the records' changes (not the build's record) and draws them after a frame's ticks.
/// </summary>
public sealed class MinimapWidget : IHudWidget, IMinimapHud
{
    public const string ElementName = "miniMap";

    /// <summary>
    /// The minimap.
    /// </summary>
    public MinimapView? View { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var c = hud.Match;
        var rc = c.Render;
        var minimap = View = new MinimapView(hud.Ui, hud.Element, rc, c.Map, c.World, c.Local, c.Colours, c.View.FocusVertex, c.Renderer,
            MinimapSymbols.Read(rc.Document(MinimapSymbols.File)), c.Host);
        hud.Frame.AddChild(minimap);
        hud.Frame.AnchorAt(minimap, hud.Element);
        hud.Frame.Keep(ElementName, minimap);
        hud.Offer<IMinimapHud>(this);
    }

    public void Note(SimEvent e, int tick)
    {
        if (tick >= 0) View?.Note(e);
    }

    public void Flush() => View?.Flush();
}

/// <summary>
/// <c>miniMapBorder</c> under the minimap (<c>Game::SetupHud</c> S 005ed700), the parent of <c>btInfoMap1..3</c>,
/// <c>btSpeed</c> and <c>btOptions</c>; <c>btQuests</c> is its own child in the layout.
/// </summary>
public sealed class MinimapBorderWidget : IHudWidget
{
    public const string ElementName = "miniMapBorder";

    public void Build(HudWidgetContext hud)
    {
        var border = hud.Under(MinimapWidget.ElementName, "picture");
        border.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (border.FindChild(QuestsButtonWidget.ElementName, true, false) is Control quests) hud.Frame.Keep(QuestsButtonWidget.ElementName, quests);
    }
}

/// <summary>
/// <c>btSpeed</c> under <c>miniMapBorder</c> (<c>Game::SetupHud</c> S 005ed700): its click emits <c>core.game.cyclespeed</c>
/// (V); its pictures <c>x2</c> / <c>x3</c> show speed 2 / 3 (<c>Game::Update</c> S 005efea0).
/// </summary>
public sealed class SpeedButtonWidget : IHudWidget
{
    public const string ElementName = "btSpeed";

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1859", Justification = "the HUD reaches the host through IMatchHost, the session's face to the presentation, as every HUD part does")]
    Sadk.Session.IMatchHost? host;
    Control? x2, x3;

    public void Build(HudWidgetContext hud)
    {
        host = hud.Match.Host;
        var speed = hud.Under(MinimapBorderWidget.ElementName, "roundingamebutton");
        var intents = hud.Intents;
        hud.Press(() => intents.Emit(CurrentMatch.SpeedAction));
        hud.KeyAction(CurrentMatch.SpeedAction);
        x2 = speed.FindChild("x2", true, false) as Control;
        x3 = speed.FindChild("x3", true, false) as Control;
        foreach (var c in new[] { x2, x3 }) if (c is not null) c.MouseFilter = Control.MouseFilterEnum.Ignore;
    }

    public void Process(double delta)
    {
        if (host is null) return;
        // btSpeed's pictures: x2 at speed 2, x3 at speed 3
        int speed = (int)MathF.Floor(host.Clock.TimeScale);
        if (x2 is not null) x2.Visible = speed == 2;
        if (x3 is not null) x3.Visible = speed == 3;
    }
}

/// <summary>
/// <c>btOptions</c> under <c>miniMapBorder</c> (<c>Game::SetupHud</c> S 005ed700): its click (read by <c>Game::Update</c>
/// S 005efea0) and its hotkey (<see cref="HudFrame.OptionsAction"/>, while it is enabled) show the options panel while the
/// game is not paused (<c>SetOptionsPanelVisible(true)</c> S 005eac90: <c>engine.options</c>).
/// </summary>
public sealed class OptionsButtonWidget : IHudWidget
{
    public const string ElementName = "btOptions";

    HudFrame? frame;
    Action? open;

    public void Build(HudWidgetContext hud)
    {
        var f = frame = hud.Frame;
        hud.Under(MinimapBorderWidget.ElementName, "roundingamebutton");
        var intents = hud.Intents;
        open = () =>
        {
            if (!f.Paused()) intents.Emit("engine.options");
        };
        hud.Press(open);
        hud.KeyAction(HudFrame.OptionsAction);
    }

    public bool Key(InputEvent e)
    {
        if (frame is null || !e.IsActionPressed(HudFrame.OptionsAction) || frame.Built<BaseButton>(ElementName) is not { Disabled: false }) return false;
        frame.HotkeyClick(ElementName);
        open?.Invoke();
        return true;
    }
}
