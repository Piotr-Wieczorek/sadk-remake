using Godot;
using Core.Game.Rendering.Selection;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Hud;

// The components' panels of the HUD (docs/remake/mod-api.md §5.6; the maintainer's choices of 2026-12-21): the local player's
// components in a panel the top bar's button opens, the world's beside the quest log while it is open. Both are the remake's
// own (the original has no components): their elements come from core.game's patches/component-panels.xml, each a widget of
// its own in the HUD's registry, replaced by name like the original's.

/// <summary>
/// The sections of one holder drawn into a panel of the HUD from its element's slot <c>&lt;ComponentSections/&gt;</c>
/// (<see cref="ComponentSectionsView"/>): the panel grows by the sections below the element's own height and is built again
/// when their shape changes. Shared by <see cref="PlayerComponentsWidget"/> and <see cref="WorldComponentsWidget"/>.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ComponentPanelBody
{
    readonly UiBuilder ui;
    readonly Control panel;
    readonly UiElement slot;
    readonly Vector2 own;
    readonly MatchContext match;
    readonly Func<ComponentHolder> holder;
    readonly Dictionary<string, Texture2D?> pictures = new(StringComparer.Ordinal);
    Control? body;
    ComponentSectionsView? view;
    int shape;

    /// <summary>
    /// The body of <paramref name="panel"/> (built from <paramref name="element"/>), the sections of the holder
    /// <paramref name="holder"/> gives.
    /// </summary>
    public ComponentPanelBody(UiBuilder ui, Control panel, UiElement element, MatchContext match, Func<ComponentHolder> holder)
    {
        this.ui = ui;
        this.panel = panel;
        this.match = match;
        this.holder = holder;
        slot = element.Child(ComponentSectionsView.Slot);
        own = panel.Size;
    }

    /// <summary>
    /// The sections drawn now.
    /// </summary>
    public int Rows => view?.Rows ?? 0;

    /// <summary>
    /// Draws the frame's sections: builds them again when their shape changed, else writes their rows.
    /// </summary>
    public void Show(IReadOnlyList<ComponentSection> sections)
    {
        int now = ComponentSectionsView.Shape(sections);
        if (now == shape && (view is not null || now == 0))
        {
            view?.Refresh(sections);
            return;
        }
        shape = now;
        body?.QueueFree();
        body = null;
        view = null;
        var size = own;
        if (slot.Exists && sections.Count > 0) size.Y += ComponentSectionsView.Height(slot, sections);
        panel.Size = size;
        if (!slot.Exists || sections.Count == 0) return;
        body = new Control { Name = "sections", MouseFilter = Control.MouseFilterEnum.Ignore };
        body.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        panel.AddChild(body);
        view = ComponentSectionsView.Build(ui, slot, body, sections, own.Y, size, holder, Picture, c => match.Submit(c));
    }

    Texture2D? Picture(RegistryEntry good)
    {
        if (good.Definition is not GoodDef g) return null;
        if (!pictures.TryGetValue(g.Name, out var made)) pictures[g.Name] = made = ui.Picture(match.Icons.Goods.Of(g.Name));
        return made;
    }
}

/// <summary>
/// <c>playerComponents</c> under the HUD root (core.game's patch, a remake addition): the panel of the local player's
/// components (docs/remake/mod-api.md §5.6), hidden until its button opens it (<see cref="ComponentsButtonWidget"/>, its
/// close button closes it). While it is open its sections are a standing question answered every frame; while it is closed
/// it asks only whether there is anything to show, once after the world's build and after each change of the player's
/// components (<see cref="ComponentPanelModel"/>). A button of a section sends the component's action for the player.
/// Offered as the frame's <see cref="IComponentPanelHud"/>.
/// </summary>
public sealed class PlayerComponentsWidget : IHudWidget, IComponentPanelHud
{
    public const string ElementName = "playerComponents";

    MatchContext? match;
    Control? panel;
    ComponentPanelBody? body;

    public ComponentPanelModel? Model { get; private set; }

    public bool IsOpen => Model?.IsOpen == true;

    public void Build(HudWidgetContext hud)
    {
        var c = match = hud.Match;
        panel = hud.Top("picture");
        panel.Visible = false;
        var model = Model = new ComponentPanelModel(ComponentHolder.Player(c.Local));
        body = new ComponentPanelBody(hud.Ui, panel, hud.Element, c, () => model.Holder);
        if (panel.FindChild("closeButton", true, false) is BaseButton close) close.Pressed += Close;
        hud.Offer<IComponentPanelHud>(this);
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public void Show(int player) => Model?.Show(ComponentHolder.Player(player));

    void Open()
    {
        if (Model is null || panel is null) return;
        Model.Open();
    }

    void Close()
    {
        Model?.Close();
        if (panel is not null) panel.Visible = false;
    }

    public void Note(SimEvent e, int tick) => Model?.Note(e);

    public void Process(double delta)
    {
        if (Model is not { } model || match is null || panel is null || body is null) return;
        model.Update(match.Host, match.World);
        if (!model.IsOpen) return;
        // an open panel whose holder lost its last section closes
        if (model.Answered && !model.HasSections)
        {
            Close();
            return;
        }
        body.Show(model.Sections);
        panel.Visible = model.Sections.Count > 0;
    }
}

/// <summary>
/// <c>btComponents</c> in the top bar (core.game's patch, a remake addition: left of <c>cbMessages</c> in the look of the
/// bar's combo box buttons): shown while the local player has a component that shows a section
/// (<see cref="ComponentPanelModel.HasSections"/>), it opens and closes the player's panel (<see cref="IComponentPanelHud"/>).
/// </summary>
public sealed class ComponentsButtonWidget : IHudWidget
{
    public const string ElementName = "btComponents";

    IComponentPanelHud? panel;
    BaseButton? button;

    public void Build(HudWidgetContext hud)
    {
        panel = hud.Frame.Need<IComponentPanelHud>(ElementName);
        button = hud.Top("button") as BaseButton;
        if (button is null || panel is null) return;
        button.Visible = false;
        var p = panel;
        button.Pressed += p.Toggle;
    }

    public void Process(double delta)
    {
        if (button is null || panel?.Model is not { } model) return;
        bool show = model.HasSections;
        if (button.Visible != show) button.Visible = show;
    }
}

/// <summary>
/// <c>worldComponents</c> in the quest log (core.game's patch, a remake addition: a panel at the log's right edge, built with
/// the log): the world's components (docs/remake/mod-api.md §5.6), asked while the log is open, shown while there are any.
/// </summary>
public sealed class WorldComponentsWidget : IHudWidget
{
    public const string ElementName = "worldComponents";

    MatchContext? match;
    IQuestLogHud? log;
    Control? panel;
    ComponentPanelBody? body;

    /// <summary>
    /// What the panel shows and asks.
    /// </summary>
    public ComponentPanelModel Model { get; } = new(ComponentHolder.World);

    public void Build(HudWidgetContext hud)
    {
        match = hud.Match;
        log = hud.Frame.Need<IQuestLogHud>(ElementName);
        // the element stands in the quest log's, which built it
        var element = hud.Frame.Root!.Child(QuestLogWidget.ElementName).Child(ElementName);
        panel = hud.Built;
        if (panel is null || !element.Exists) return;
        panel.Visible = false;
        body = new ComponentPanelBody(hud.Ui, panel, element, match, () => Model.Holder);
    }

    public void Note(SimEvent e, int tick) => Model.Note(e);

    public void Process(double delta)
    {
        if (match is null || panel is null || body is null) return;
        bool logOpen = log?.Panel?.IsOpen == true;
        if (logOpen != Model.IsOpen)
        {
            if (logOpen) Model.Open();
            else Model.Close();
        }
        Model.Update(match.Host, match.World);
        if (!Model.IsOpen)
        {
            panel.Visible = false;
            return;
        }
        body.Show(Model.Sections);
        panel.Visible = Model.Sections.Count > 0;
    }
}
