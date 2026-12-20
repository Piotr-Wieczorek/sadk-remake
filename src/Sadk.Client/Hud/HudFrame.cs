using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Hud.Sacrifices;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Minimap;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The game screen's frame (<c>nMenu::Game</c>, <c>menuingame.xml</c>; ingame-ui.md §3.4, hud-panels.md): the widgets
/// <c>Game::SetupHud</c> S 005ed700 attaches, each built and wired by the HUD widget of its layout element's name
/// (<see cref="IHudWidget"/>, registered in <see cref="HudWidgets"/>; the base game's are <see cref="BaseHudWidgets"/>, in the
/// order and under the parents S 005ed700 gives them). <see cref="Build"/> makes one widget of every registered name the
/// layout has, in the registrations' order; the elements under a widget's element are built with it, as the layout gives
/// them; an element of the root without a widget is not the frame's (the selection's info boxes, the pause bar, the
/// tutorial). The frame hands its widgets the unhandled keys, the frame's update and the match's records. What a widget
/// offers the others it puts into the frame's services by interface (<see cref="Services"/>: <see cref="IMinimapHud"/>,
/// <see cref="IMessagesHud"/>, …), and the frame's accessors below read them there, so a widget replaced by name keeps the
/// others working when the replacement offers the same interface.
/// <para>
/// Placement: the original's pixels are real pixels and the HUD is groups anchored to the screen's corners (ingame-ui.md
/// §3.1.5); each top-level widget is resolved against the layouts' reference screen and anchored by its deployment's
/// alignment, so it keeps its corner when the window changes size.
/// </para>
/// <para>
/// The original has no build button (the build menu opens on a click on a buildable cell, ingame-ui.md §3.8.10) and no
/// pause button (the key P, §3.3.3); the remake adds none.
/// </para>
/// </summary>
public sealed partial class HudFrame : Control
{
    /// <summary>
    /// The input action and intent of <c>btStatistics</c> (the original's hotkey <c>s</c>; no default key here, since S moves
    /// the camera back in the engine's keys).
    /// </summary>
    public const string StatisticsAction = "core.game.statistics";

    /// <summary>
    /// The input action of <c>btQuests</c> (the original's hotkey <c>q</c>, a character code that clicks the button while it is
    /// shown and enabled, <c>Object::HandleHotkey</c> S 0049ffc0; no default key here, since Q turns the engine's camera).
    /// </summary>
    public const string QuestsAction = "core.game.quests";

    /// <summary>
    /// The input action of <c>btOptions</c> (the original's hotkey <c>o</c>, default key O): the options. <c>Game::Update</c>
    /// reads <c>btOptions</c>' click while the game is not paused and the cursor is shown (ingame-ui.md §4 step 8) and opens
    /// the options panel (<c>SetOptionsPanelVisible</c> S 005eac90, <c>menuoptions.xml</c>): <c>engine.options</c>, routed to the
    /// ported panel (<see cref="Options.OptionsOverlay"/>).
    /// </summary>
    public const string OptionsAction = "core.game.options";

    /// <summary>
    /// The game is paused (set by the match; <c>Game::Update</c> skips the HUD buttons' clicks while it is).
    /// </summary>
    public Func<bool> Paused { get; set; } = () => false;

    /// <summary>
    /// The masked pictures' shader.
    /// </summary>
    public const string MaskShader = "shaders/ui/masked.gdshader";

    /// <summary>
    /// The layouts' reference screen, against which a top-level widget is resolved before it is anchored.
    /// </summary>
    public static Vector2 Reference => new(1024, 768);

    public static IReadOnlyList<(string Action, InputEvent[] Events)> Actions => new (string, InputEvent[])[]
    {
        (StatisticsAction, Array.Empty<InputEvent>()),
        (QuestsAction, Array.Empty<InputEvent>()),
        (OptionsAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.O } }),
    };

    readonly Dictionary<string, Control> nodes = new(StringComparer.Ordinal);
    readonly List<IHudWidget> parts = new();

    public HudFrame() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the game screen's layout (<c>menuingame.xml</c>)</param>
    /// <param name="rc">textures and shaders</param>
    public HudFrame(UiBuilder ui, XDocument? layout, RenderContext rc)
    {
        Name = "HudFrame";
        Ui = ui;
        Render = rc;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        if (layout?.Root is not { } root)
        {
            GD.PrintErr("core.game.hud: menuingame.xml missing; no game screen frame");
            return;
        }
        Root = ui.Templates.Element(root);
    }

    /// <summary>
    /// The layout's root element with its templates (null without a layout).
    /// </summary>
    public UiElement? Root { get; }

    /// <summary>
    /// Builds the layout's widgets.
    /// </summary>
    public UiBuilder Ui { get; } = null!;

    /// <summary>
    /// Textures and shaders.
    /// </summary>
    public RenderContext Render { get; } = null!;

    /// <summary>
    /// Builds the HUD: a widget of every element registered in <see cref="HudWidgets"/>, in their order, for the elements the
    /// layout has (an element of the root, or one built with an element before it); nothing without a layout.
    /// </summary>
    /// <param name="match">the match</param>
    /// <param name="build">the build mode (the selection the widgets show and select)</param>
    /// <param name="quests">the quest slots the quest log lists</param>
    public void Build(MatchContext match, BuildMode.BuildController build, QuestBook quests)
    {
        if (Root is null) return;
        foreach (var (name, widget) in HudWidgets.CreateAll())
        {
            if (!Root.Child(name).Exists && !nodes.ContainsKey(name))
            {
                GD.PrintErr($"core.game.hud: menuingame.xml has no {name}; its widget is not built");
                continue;
            }
            widget.Build(new HudWidgetContext(this, name, match, build, quests));
            parts.Add(widget);
        }
        ScopeService<HudFrame>.ApplyAll(match.Registries.Get(HudServices.Registry), this, Services);
    }

    /// <summary>
    /// The frame's services by interface (mods.md §14.5): what its widgets offer one another (a widget's <c>Build</c> offers
    /// through <c>c.Frame.Services.Provide</c>) and a mod wraps or replaces (<see cref="HudServices"/>). A part that needs
    /// another's asks for the interface here, so a widget replaced by name still serves it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ServiceContainer Services { get; } = new();

    // what was asked for and not offered, each reported once
    readonly HashSet<(string, Type)> missing = new();

    /// <summary>
    /// The frame's service <typeparamref name="T"/> that <paramref name="who"/> needs (a widget's element, a panel), or null; a
    /// service nobody offers is reported once per asker (a widget replaced by name with one that does not offer what the base
    /// game's offered: what the asker shows through it is left out).
    /// </summary>
    [ModApi(Since = "0.4")]
    public T? Need<T>(string who) where T : class
    {
        if (Services.Get<T>() is { } service) return service;
        if (missing.Add((who, typeof(T))))
            GD.PrintErr($"core.game.hud: {who} needs {typeof(T).Name}, which no widget offers: what it shows through it is left out");
        return null;
    }

    /// <summary>
    /// A built node of the frame by its element's name.
    /// </summary>
    public T? Built<T>(string name) where T : Control => nodes.GetValueOrDefault(name) as T;

    /// <summary>
    /// The minimap (<see cref="IMinimapHud"/>), once built.
    /// </summary>
    public MinimapView? Minimap => Services.Get<IMinimapHud>()?.View;

    /// <summary>
    /// The message list (<see cref="IMessagesHud"/>), once built.
    /// </summary>
    public MessageListView? Messages => Services.Get<IMessagesHud>()?.View;

    /// <summary>
    /// The statistics panel (<see cref="IStatisticsHud"/>), once built.
    /// </summary>
    public StatisticsPanel? Statistics => Services.Get<IStatisticsHud>()?.Panel;

    /// <summary>
    /// The selection picture's render (<see cref="ISelectionPictureHud"/>), once built.
    /// </summary>
    public SelectionPreview? Preview => Services.Get<ISelectionPictureHud>()?.Render;

    /// <summary>
    /// The goods bar (<see cref="IGoodsBarHud"/>), once built.
    /// </summary>
    public GoodsBar? Goods => Services.Get<IGoodsBarHud>()?.Bar;

    /// <summary>
    /// The drop-down <c>cbMessages</c> (<see cref="IMessageFilterHud"/>), once built.
    /// </summary>
    public HudDropDown? MessageFilter => Services.Get<IMessageFilterHud>()?.DropDown;

    /// <summary>
    /// The in-game menu <c>cbMenu</c> with its panels (<see cref="IGameMenuHud"/>), once built.
    /// </summary>
    public IGameMenuHud? GameMenu => Services.Get<IGameMenuHud>();

    /// <summary>
    /// The drop-down <c>cbMenu</c>, once built.
    /// </summary>
    public HudDropDown? Menu => GameMenu?.DropDown;

    /// <summary>
    /// The load panel of <c>cbMenu</c>'s <c>!Load</c>, once built.
    /// </summary>
    public LoadSavePanel? LoadPanel => GameMenu?.LoadPanel;

    /// <summary>
    /// The save panel of <c>cbMenu</c>'s <c>!Save</c>, once built.
    /// </summary>
    public LoadSavePanel? SavePanel => GameMenu?.SavePanel;

    /// <summary>
    /// The requester of <c>cbMenu</c>'s <c>!Main Menu</c> and <c>!Quit</c>, once built.
    /// </summary>
    public Requester? LeaveRequester => GameMenu?.Requester;

    /// <summary>
    /// The quest log (<see cref="IQuestLogHud"/>), once built.
    /// </summary>
    public QuestLogPanel? QuestLog => Services.Get<IQuestLogHud>()?.Panel;

    /// <summary>
    /// The quest lines at the right edge (<see cref="IQuestLinesHud"/>), once built.
    /// </summary>
    public QuestInfoPanel? QuestLines => Services.Get<IQuestLinesHud>()?.Panel;

    /// <summary>
    /// The sacrifice target chooser (<see cref="ISacrificeTargetsHud"/>), once built.
    /// </summary>
    public SacrificeTargetPanel? SacrificeTargets => Services.Get<ISacrificeTargetsHud>()?.Panel;

    /// <summary>
    /// The sacrifice bar top right (<see cref="ISacrificeBarHud"/>), once built.
    /// </summary>
    public SacrificeBar? Sacrifices => Services.Get<ISacrificeBarHud>()?.Bar;

    /// <summary>
    /// The picture played when a sacrifice starts (<see cref="ISacrificeEffectHud"/>), once built.
    /// </summary>
    public SacrificeStartedEffect? SacrificeEffect => Services.Get<ISacrificeEffectHud>()?.Effect;

    /// <summary>
    /// The chat (<see cref="IChatHud"/>), once built.
    /// </summary>
    public ChatPanel? Chat => Services.Get<IChatHud>()?.Panel;

    /// <summary>
    /// <c>btQuests</c>' click: the quest log shown, or hidden when it is.
    /// </summary>
    public void ToggleQuestLog() => Need<IQuestLogHud>(QuestsButtonWidget.ElementName)?.Toggle();

    /// <summary>
    /// Opens the sacrifice target chooser for a site at the cursor, as action 22 does.
    /// </summary>
    public void OpenSacrificeTargets(EntityId site) => Need<ISacrificeTargetsHud>("action 22")?.Open(site);

    /// <summary>
    /// Builds a layout element under the HUD root, anchored to its corner (its deployment's alignment), and keeps it and the
    /// layout widgets under it by their names.
    /// </summary>
    public Control Top(UiElement e, string kind)
    {
        var c = Ui.Build(e, this, Reference, kind);
        AnchorAt(c, e);
        Register(c, e);
        return c;
    }

    /// <summary>
    /// Builds a layout element under the built element <paramref name="parent"/> (under the HUD root when there is none), and
    /// keeps it and the layout widgets under it by their names.
    /// </summary>
    public Control Under(UiElement e, string parent, string kind)
    {
        if (Built<Control>(parent) is not { } p)
        {
            GD.PrintErr($"core.game.hud: {e.Name}'s parent {parent} is not built; {e.Name} put under the HUD root");
            return Top(e, kind);
        }
        return Under(e, p, kind);
    }

    /// <summary>
    /// Builds a layout element under <paramref name="parent"/> and keeps it and the layout widgets under it by their names.
    /// </summary>
    public Control Under(UiElement e, Control parent, string kind)
    {
        var c = Ui.Build(e, parent, parent.Size, kind);
        Register(c, e);
        return c;
    }

    /// <summary>
    /// Keeps a node a widget made under a name (the widgets after it find it by <see cref="Built"/>).
    /// </summary>
    public void Keep(string name, Control c) => nodes[name] = c;

    // the widget and the layout widgets under it, by their names
    void Register(Control c, UiElement e)
    {
        nodes[e.Name] = c;
        foreach (var n in c.FindChildren("*", "", true, false).OfType<Control>())
            if (n.HasMeta(UiBuilder.LayoutMeta)) nodes.TryAdd(n.Name, n);
    }

    /// <summary>
    /// A top-level widget keeps its corner: anchored by its deployment's alignment (right/bottom → 1, centre → 0.5).
    /// </summary>
    public void AnchorAt(Control c, UiElement e)
    {
        var r = e.Rect(Reference, Ui.Screen);
        float Edge(string? align, string far) => align == far ? 1f : align == "center" ? 0.5f : 0f;
        float ax = Edge(e.DeploymentAttr("alignx"), "right"), ay = Edge(e.DeploymentAttr("aligny"), "bottom");
        c.AnchorLeft = c.AnchorRight = ax;
        c.AnchorTop = c.AnchorBottom = ay;
        c.OffsetLeft = r.Position.X - ax * Reference.X;
        c.OffsetRight = c.OffsetLeft + r.Size.X;
        c.OffsetTop = r.Position.Y - ay * Reference.Y;
        c.OffsetBottom = c.OffsetTop + r.Size.Y;
    }

    /// <summary>
    /// The built button of that name runs <paramref name="pressed"/> on a click.
    /// </summary>
    public void Press(string name, Action pressed)
    {
        if (nodes.GetValueOrDefault(name) is BaseButton b) b.Pressed += pressed;
        else GD.PrintErr($"core.game.hud: menuingame.xml has no {name}");
    }

    /// <summary>
    /// The built button of that name drawn disabled.
    /// </summary>
    public void Disable(string name)
    {
        if (nodes.GetValueOrDefault(name) is BaseButton b)
        {
            b.Disabled = true;
            b.SelfModulate = new Color(0.6f, 0.6f, 0.6f);
        }
    }

    internal static void Mask(RenderContext rc, Control c, UiElement shape)
    {
        if (c.GetNodeOrNull<TextureRect>("Shape") is { } t && shape.Attr("mask") is not null) t.Material = MaskedMaterial(rc, shape, c.Size);
    }

    /// <summary>
    /// The material of a <c>&lt;shape mask maskUV0 maskUV1&gt;</c> (ingame-ui.md §3.1.6) for a picture of <paramref name="size"/>
    /// pixels; null without a mask or when the shader does not load (the picture is then drawn unmasked).
    /// </summary>
    public static ShaderMaterial? MaskedMaterial(RenderContext rc, UiElement shape, Vector2 size) =>
        shape.Attr("mask") is null ? null : MaskShaderMaterial(rc, shape, size);

    /// <summary>
    /// A material of the mask shader (<see cref="MaskShader"/>) for a picture of <paramref name="size"/> pixels, also for a shape
    /// without a mask (or whose mask texture is missing: the picture is then whole), so its <c>src_rect</c> can show a part of
    /// the picture (the minimap's zoom); null when the shader does not load.
    /// </summary>
    public static ShaderMaterial? MaskShaderMaterial(RenderContext rc, UiElement shape, Vector2 size)
    {
        try
        {
            var m = new ShaderMaterial { Shader = rc.Assets.Load<Shader>(MaskShader, AssetKinds.Shader) };
            m.SetShaderParameter("rect_size", size);
            if (shape.Attr("mask") is { } mask && rc.Texture("game/gfx/" + mask) is { } maskTexture)
            {
                m.SetShaderParameter("mask_tex", maskTexture);
                var uv0 = shape.Pair("maskUV0") ?? Vector2.Zero;
                var uv1 = shape.Pair("maskUV1") ?? Vector2.One;
                m.SetShaderParameter("mask_uv", new Vector4(uv0.X, uv0.Y, uv1.X, uv1.Y));
            }
            return m;
        }
        catch (AssetLoadException e)
        {
            GD.PrintErr($"core.game.hud: {MaskShader}: {e.Message}; pictures drawn without their masks");
            return null;
        }
    }

    /// <summary>
    /// Whether the HUD is shown (<see cref="MatchView.HudShown"/>); its hotkeys work only then.
    /// </summary>
    public Func<bool> Shown { get; set; } = () => true;

    public override void _UnhandledKeyInput(InputEvent e)
    {
        // the hotkeys click their buttons while they are shown and enabled (HandleHotkey S 0049ffc0): the widgets in order;
        // none while the HUD is hidden (MatchView.HideHud)
        if (!Shown()) return;
        foreach (var part in parts)
            if (part.Key(e))
            {
                GetViewport().SetInputAsHandled();
                return;
            }
    }

    /// <summary>
    /// A HUD button's hotkey (<c>nUi::Object::HandleHotkey</c> S 0049ffc0): the button of that layout name clicks (uiClick0) while
    /// it is shown and enabled; true when it did. The keys that only some of the original's buttons answer to call it before
    /// their action.
    /// </summary>
    public bool HotkeyClick(string name) => Sadk.Presentation.Audio.UiSounds.HotkeyClick(nodes.GetValueOrDefault(name) as BaseButton);

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        foreach (var part in parts) part.Process(delta);
    }

    /// <summary>
    /// An event of a record the match applies, to every widget (with the record's tick; negative for the build's record).
    /// </summary>
    public void Note(SimEvent e, int tick)
    {
        foreach (var part in parts) part.Note(e, tick);
    }

    /// <summary>
    /// After a drawn frame's ticks: every widget's <see cref="IHudWidget.Flush"/>.
    /// </summary>
    public void Flush()
    {
        foreach (var part in parts) part.Flush();
    }
}
