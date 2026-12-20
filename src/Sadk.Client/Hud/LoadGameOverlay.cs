using Core.Game.Rendering.Panels;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// <c>core.game.loadgame {back?}</c>: the main menu's load panel, the original's <c>BtLoad</c> (<c>menumain.xml</c>, hotkey
/// l), which opens the same <c>nMenu::LoadSavePanel</c> as the match's <c>cbMenu</c> <c>!Load</c> (frontend-screens.md §2.4,
/// §3.6): a <see cref="LoadSavePanel"/> in the load mode over the current mode, faded in when it opens. A chosen save
/// starts its match (<see cref="LoadSavePanel.LoadIntent"/>) with <c>back</c> as the way back; the panel's close button,
/// Esc or a right click fade it out and close the overlay. core.game's <c>intents.xml</c> adds the entry to the main menu
/// (<c>core.mainmenu.addmenuitem</c>).
/// </summary>
[Overlay("core.game.loadgame", Modal = true)]
public sealed class LoadGameOverlay : Overlay<LoadGameParams>
{
    readonly ModContext ctx;

    public LoadGameOverlay(ModContext ctx) => this.ctx = ctx;

    /// <summary>
    /// The panel while the overlay is open.
    /// </summary>
    public LoadSavePanel? Panel { get; private set; }

    protected override object? Open(LoadGameParams p)
    {
        var rc = new RenderContext(ctx);
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture) { Intents = Intents };
        var panel = new LoadSavePanel(ui, rc.Document(LoadSavePanel.LayoutFile), () => CurrentMatch.SaveFolder);
        panel.LoadRequested += path => Intents.Emit(LoadSavePanel.LoadIntent(path, p.Back));
        // made hidden; it fades in once it is in the tree, and the overlay closes when it has faded out
        panel.Ready += panel.Toggle;
        panel.VisibilityChanged += () => { if (!panel.Visible) Close(); };
        Panel = panel;
        return panel;
    }

    public override void Closed() => Panel = null;
}

/// <summary>
/// <c>core.game.loadgame</c>'s parameters: the loaded match's way back.
/// </summary>
public sealed record LoadGameParams(string Back = "core.mainmenu.main");
