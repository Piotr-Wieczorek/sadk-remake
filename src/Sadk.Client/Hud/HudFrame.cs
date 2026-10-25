using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Minimap;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;
using Sadk.Session;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The game screen's frame (<c>nMenu::Game</c>, <c>menuingame.xml</c>; ingame-ui.md §3.4, hud-panels.md): the widgets
/// <c>Game::SetupHud</c> S 005ed700 attaches, built from the original's layout with <see cref="UiBuilder"/>, in its order and
/// under the parents it gives them (read in the disassembly of S 005ed700):
/// <list type="bullet">
/// <item><c>selectionPicBG</c> under the HUD root, <c>selectionPicture</c> under the HUD root (the selected object drawn by
/// <see cref="SelectionPreview"/>, or <c>noSelectionTexture</c> of <c>&lt;selection&gt;</c>, both through the shape's mask),
/// <c>selectionBorder</c>
/// under <c>selectionPicture</c>, and <c>btBack</c>, <c>btForward</c>, <c>btSettings</c>, <c>btStatistics</c> under
/// <c>selectionBorder</c>;</item>
/// <item>the minimap (<see cref="MinimapView"/>) under the HUD root, <c>miniMapBorder</c> under the minimap, and
/// <c>btInfoMap1..3</c>, <c>btSpeed</c>, <c>btOptions</c> under <c>miniMapBorder</c> (<c>btQuests</c> is the border's own
/// child in the layout);</item>
/// <item>the message list (<see cref="MessageListView"/>) under the HUD root.</item>
/// </list>
/// The buttons emit the intents the keys emit: <c>btSettings</c> <c>core.game.settings</c> (L), <c>btStatistics</c>
/// <see cref="StatisticsAction"/>, <c>btInfoMap1</c> <c>core.game.infomap</c> (space), <c>btInfoMap2</c> / <c>btInfoMap3</c> the
/// overlay layers (<c>core.game.infomap.productivity</c>, <c>.military</c>, M), <c>btSpeed</c>
/// <c>core.game.cyclespeed</c> (V); <c>btSpeed</c>'s pictures <c>x2</c> / <c>x3</c> show speed 2 / 3. The buttons whose panels the
/// remake does not have yet (<c>btBack</c>, <c>btForward</c>: cycling the selection; <c>btTutorial</c>) are drawn disabled;
/// <c>btQuests</c> opens the quest log (<see cref="AttachQuestLog"/>), <c>btOptions</c> the options (<see cref="OptionsAction"/>).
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

    readonly ISimHost host = null!;
    readonly Dictionary<string, Control> widgets = new(StringComparer.Ordinal);
    TextureRect? noSelection, preview;
    Control? x2, x3;

    public HudFrame() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the game screen's layout (<c>menuingame.xml</c>)</param>
    /// <param name="rc">textures and shaders</param>
    /// <param name="intents">where the buttons go</param>
    /// <param name="host">the tick driver (the speed's pictures)</param>
    public HudFrame(UiBuilder ui, XDocument? layout, RenderContext rc, IntentEmitter intents, ISimHost host)
    {
        Name = "HudFrame";
        this.host = host;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        if (layout?.Root is not { } root)
        {
            GD.PrintErr("core.game.hud: menuingame.xml missing; no game screen frame");
            return;
        }
        Root = ui.Templates.Element(root);
        var selection = Root.Child("selection");

        // bottom left: the selection picture with its frame and four buttons
        var picBg = Top(ui, Root.Child("selectionPicBG"), "picture");
        Mask(rc, picBg, Root.Child("selectionPicBG").Child("shape"));
        var picture = Top(ui, Root.Child("selectionPicture"), "picture");
        if (ui.Picture(selection.Attr("noSelectionTexture"), selection.Attr("noSelectionMapping")) is { } none)
        {
            var nothing = new TextureRect
            {
                Name = "noSelection", Texture = none, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
            };
            nothing.SetAnchorsPreset(LayoutPreset.FullRect);
            picture.AddChild(nothing);
            picture.MoveChild(nothing, 0);
            nothing.Material = MaskedMaterial(rc, Root.Child("selectionPicture").Child("shape"), picture.Size);
            noSelection = nothing;
        }
        // the selected object's picture (Shape::BindTexture S 004a86d0: the whole render texture, through the shape's mask)
        preview = new TextureRect
        {
            Name = "preview", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            Material = MaskedMaterial(rc, Root.Child("selectionPicture").Child("shape"), picture.Size),
        };
        preview.SetAnchorsPreset(LayoutPreset.FullRect);
        picture.AddChild(preview);
        picture.MoveChild(preview, noSelection is null ? 0 : 1);
        var border = Child(ui, Root.Child("selectionBorder"), picture, "picture");
        foreach (var name in new[] { "btBack", "btForward", "btSettings", "btStatistics" }) Child(ui, Root.Child(name), border, "roundingamebutton");
        Press("btSettings", () => intents.Emit(IngameSettingsPanel.SettingsAction));
        Press("btStatistics", () => intents.Emit(StatisticsAction));
        statisticsKey = () => intents.Emit(StatisticsAction);
        Disable("btBack", "btForward", "btTutorial");
    }

    /// <summary>
    /// The layout's root element with its templates (null without a layout).
    /// </summary>
    public UiElement? Root { get; }

    /// <summary>
    /// The minimap, once attached.
    /// </summary>
    public MinimapView? Minimap { get; private set; }

    /// <summary>
    /// The message list, once attached.
    /// </summary>
    public MessageListView? Messages { get; private set; }

    /// <summary>
    /// The statistics panel (<c>btStatistics</c>), once attached.
    /// </summary>
    public StatisticsPanel? Statistics { get; private set; }

    /// <summary>
    /// Attaches the statistics panel (over the frame, centred).
    /// </summary>
    public void AttachStatistics(StatisticsPanel panel)
    {
        Statistics = panel;
        AddChild(panel);
    }

    /// <summary>
    /// A built widget of the frame by its element's name.
    /// </summary>
    public T? Widget<T>(string name) where T : Control => widgets.GetValueOrDefault(name) as T;

    /// <summary>
    /// Attaches the minimap (bottom right) with its border and the border's buttons.
    /// </summary>
    public void AttachMinimap(UiBuilder ui, MinimapView minimap, IntentEmitter intents)
    {
        if (Root is null) return;
        Minimap = minimap;
        AddChild(minimap);
        AnchorTo(minimap, Root.Child("miniMap"), ui);
        var border = Child(ui, Root.Child("miniMapBorder"), minimap, "picture");
        border.MouseFilter = MouseFilterEnum.Ignore;
        foreach (var name in new[] { "btInfoMap1", "btInfoMap2", "btInfoMap3", "btSpeed", "btOptions" }) Child(ui, Root.Child(name), border, "roundingamebutton");
        if (border.FindChild("btQuests", true, false) is Control quests) widgets["btQuests"] = quests;
        Press("btInfoMap1", () => intents.Emit(BuildMode.BuildController.InfoMapAction));
        Press("btInfoMap2", () => intents.Emit(BuildMode.BuildController.ProductivityAction));
        Press("btInfoMap3", () => intents.Emit(BuildMode.BuildController.MilitaryAction));
        Press("btSpeed", () => intents.Emit(CurrentMatch.SpeedAction));
        // btOptions (read by Game::Update S 005efea0) shows the options panel (SetOptionsPanelVisible(true) S 005eac90)
        Press("btOptions", () => OpenOptions(intents));
        optionsKey = () => OpenOptions(intents);
        Disable("btQuests");
        if (widgets.GetValueOrDefault("btSpeed") is { } speed)
        {
            x2 = speed.FindChild("x2", true, false) as Control;
            x3 = speed.FindChild("x3", true, false) as Control;
            foreach (var c in new[] { x2, x3 }) if (c is not null) c.MouseFilter = MouseFilterEnum.Ignore;
        }
    }

    /// <summary>
    /// The selection picture's render, once attached.
    /// </summary>
    public SelectionPreview? Preview { get; private set; }

    /// <summary>
    /// Attaches the selection picture's render: <c>selectionPicture</c> shows its picture while it shows an object, else the
    /// layout's <c>noSelectionTexture</c> (<c>UpdatePreviewImage</c> S 00615990; with no such texture the last picture stays).
    /// </summary>
    public void AttachSelectionPreview(SelectionPreview render)
    {
        Preview = render;
        AddChild(render);
        if (preview is null) return;
        preview.Texture = render.GetTexture();
        render.Changed += showing =>
        {
            if (showing) preview.Visible = true;
            else if (noSelection is not null) preview.Visible = false;
        };
    }

    /// <summary>
    /// Attaches the message list (its layout place, top left).
    /// </summary>
    public void AttachMessages(MessageListView messages)
    {
        Messages = messages;
        AddChild(messages);
    }

    /// <summary>
    /// The goods bar (<see cref="GoodsBar"/>), once attached.
    /// </summary>
    public GoodsBar? Goods { get; private set; }

    /// <summary>
    /// The drop-downs <c>cbMessages</c> and <c>cbMenu</c>, once attached.
    /// </summary>
    public HudDropDown? MessageFilter { get; private set; }

    public HudDropDown? Menu { get; private set; }

    /// <summary>
    /// The quest log, once attached.
    /// </summary>
    public QuestLogPanel? QuestLog { get; private set; }

    /// <summary>
    /// The quest lines at the right edge, once attached.
    /// </summary>
    public QuestInfoPanel? QuestLines { get; private set; }

    /// <summary>
    /// Attaches the quest lines (<c>questInfo</c>, <see cref="QuestInfoPanel"/>) at their layout place.
    /// </summary>
    public void AttachQuestInfo(UiBuilder ui, QuestBook book, Func<bool> paused)
    {
        if (Root is null) return;
        var panel = Top(ui, Root.Child("questInfo"), "picture");
        panel.MouseFilter = MouseFilterEnum.Ignore;
        QuestLines = new QuestInfoPanel(ui, panel, Root.Child("questInfo"), book, paused);
    }

    /// <summary>
    /// Attaches the top right bar (<c>Game::SetupHud</c> S 005ed700 and <c>Game::LoadFromXml</c> S 005ecaf0; ingame-ui.md §3.4):
    /// <c>goodInfoPanel</c> (<see cref="GoodsBar"/>) and the drop-downs <c>cbMessages</c> (the seven message filters, user values
    /// 1..7, all marked; a toggle sets the message list's filter byte of that type, <c>OnFilterButtonToggled</c> S 005f8e80) and
    /// <c>cbMenu</c> (<see cref="HudDropDown"/>), each at its layout place. <paramref name="menu"/> takes a <c>cbMenu</c> entry's
    /// user value (0 save, 1 load, 2 options, 3 main menu, 4 quit; ingame-ui.md §3.8.8).
    /// </summary>
    public void AttachTopBar(UiBuilder ui, IReadOnlyList<GoodSet> sets, SmallGoodIcons icons, int local, Action<int> menu)
    {
        if (Root is null) return;
        var panel = Top(ui, Root.Child("goodInfoPanel"), "picture");
        Goods = new GoodsBar(ui, panel, Root.Child("goodInfoPanel"), sets, icons, host, local);
        MessageFilter = DropDown(ui, Root.Child("cbMessages"), checks: true);
        MessageFilter.Chosen += (i, on) => Messages?.Model.SetFilter(i + 1, on);
        Menu = DropDown(ui, Root.Child("cbMenu"), checks: false);
        Menu.Chosen += (i, _) => menu(i);
    }

    /// <summary>
    /// The load panel of <c>cbMenu</c>'s <c>!Load</c>, once attached.
    /// </summary>
    public LoadSavePanel? LoadPanel { get; private set; }

    /// <summary>
    /// The save panel of <c>cbMenu</c>'s <c>!Save</c>, once attached.
    /// </summary>
    public LoadSavePanel? SavePanel { get; private set; }

    /// <summary>
    /// The requester of <c>cbMenu</c>'s <c>!Main Menu</c> and <c>!Quit</c>, once attached.
    /// </summary>
    public Requester? LeaveRequester { get; private set; }

    /// <summary>
    /// Attaches <c>cbMenu</c>'s panels over the frame.
    /// </summary>
    public void AttachMenuPanels(LoadSavePanel load, LoadSavePanel save, Requester requester)
    {
        LoadPanel = load;
        SavePanel = save;
        LeaveRequester = requester;
        AddChild(load);
        AddChild(save);
        AddChild(requester);
    }

    /// <summary>
    /// A <c>cbMenu</c> entry (<c>Game::OnMenuComboSelected</c> S 005eb310, by the entry's user value; offline, where
    /// <c>!Save</c> and <c>!Load</c> stay in the menu):
    /// <list type="bullet">
    /// <item>0 <c>!Save</c>: the load panel hidden at once (vtbl+0x28) and a shown options panel faded out, the save panel toggled
    /// (<see cref="LoadSavePanel"/> in the save mode);</item>
    /// <item>1 <c>!Load</c>: the save panel hidden at once and a shown options panel faded out, the load panel toggled;</item>
    /// <item>2 <c>!Options</c>: the load and the save panel hidden at once, the options panel faded out when shown, else shown
    /// (<c>Game::SetOptionsPanelVisible</c> S 005eac90, the <c>nMenu::OptionsPanel</c> of <c>menuoptions.xml</c>, faded over 0.2 s;
    /// <c>core.game.options.toggle</c>);</item>
    /// <item>3 <c>!Main Menu</c>, 4 <c>!Quit</c>: the load and save panels hidden at once and a shown options panel faded out,
    /// the requester opened with type 2 or 1
    /// (<see cref="Requester"/>).</item>
    /// </list>
    /// </summary>
    public void MenuChosen(int entry, IntentEmitter intents)
    {
        switch (entry)
        {
            case 0:
                if (LoadPanel is { Visible: true }) LoadPanel.HideNow();
                intents.Emit("core.game.options.hide");
                SavePanel?.Toggle();
                break;
            case 1:
                if (SavePanel is { Visible: true }) SavePanel.HideNow();
                intents.Emit("core.game.options.hide");
                LoadPanel?.Toggle();
                break;
            case 2:
                if (LoadPanel is { Visible: true }) LoadPanel.HideNow();
                if (SavePanel is { Visible: true }) SavePanel.HideNow();
                intents.Emit("core.game.options.toggle");
                break;
            case 3:
            case 4:
                if (LoadPanel is { Visible: true }) LoadPanel.HideNow();
                if (SavePanel is { Visible: true }) SavePanel.HideNow();
                intents.Emit("core.game.options.hide");
                LeaveRequester?.Open(entry == 3 ? Requester.ExitToTitle : Requester.ExitToDesktop);
                break;
        }
    }

    /// <summary>
    /// The sacrifice target chooser, once attached.
    /// </summary>
    public SacrificeTargetPanel? SacrificeTargets { get; private set; }

    /// <summary>
    /// Attaches the sacrifice target chooser (<c>sacrificetargetpanel</c>): it opens when <paramref name="selection"/> asks for a
    /// target (action 22) and sends its choice through it.
    /// </summary>
    public void AttachSacrificeTargets(UiBuilder ui, Selection.MenuSelection selection, Func<IWorldView> world, Func<int, bool> slotUsed,
        bool campaign, int local, PlayerColours colours)
    {
        if (Root is null) return;
        var panel = new SacrificeTargetPanel(ui, Root.Child("sacrificetargetpanel"));
        AddChild(panel);
        SacrificeTargets = panel;
        panel.Chosen += selection.StartSacrificeAgainst;
        openTargets = site =>
        {
            var w = world();
            if (w.View<IPlayersView>() is not { } players) return;
            var targets = SacrificeTargetPanel.Eligible(players, w.View<IVictoryView>(), slotUsed, campaign, local);
            var cursor = GetLocalMousePosition();
            panel.Show(site, targets, i => SacrificeTargetPanel.DisplayName(players.PlayerOf(i)), colours.Of, cursor);
        };
        selection.SacrificeTargetRequested += (site, _) => openTargets(site);
    }

    Action<EntityId>? openTargets;

    /// <summary>
    /// Opens the sacrifice target chooser for a site at the cursor, as action 22 does.
    /// </summary>
    public void OpenSacrificeTargets(EntityId site) => openTargets?.Invoke(site);

    HudDropDown DropDown(UiBuilder ui, UiElement e, bool checks)
    {
        var d = new HudDropDown(ui, e, checks);
        AddChild(d);
        AnchorTo(d, e, ui);
        d.Size = e.Rect(Reference, ui.Screen).Size;
        d.Build();
        widgets[e.Name] = d;
        return d;
    }

    /// <summary>
    /// Attaches the quest log (<c>questlog</c>, hidden) and enables <c>btQuests</c> right of the minimap, which shows or hides it
    /// (<c>Game::OnButtonClick</c> S 005eb850). <c>btQuests</c> is the border's own child and <c>btOptions</c>, attached to the
    /// border later by S 005ed700, lies at the same place (128, 199); the original shows the <c>!</c> of <c>btQuests</c> there
    /// (the maintainer's screenshots): it is drawn above <c>btOptions</c> ([known] <c>Object::RenderRecursive</c> S 004a1370 draws the
    /// children in vector order; <c>InitAndAttachToParent</c> S 004a56d0 + <c>SortChildren</c> S 004a0550 / S 0049fe40 sort them by
    /// the attach-time zOrder; <c>Game::OnEnter</c> S 005eed00 runs <c>SetupHud</c> S 005ed700, which attaches <c>btOptions</c>,
    /// before the XML load creates <c>btQuests</c>).
    /// </summary>
    /// <param name="ui">builds the log</param>
    /// <param name="book">the quest slots</param>
    /// <param name="difficulty">the local player's <c>Player +0xec</c> (the <c>Difficulty&lt;N&gt;</c> picture shown)</param>
    public void AttachQuestLog(UiBuilder ui, QuestBook book, int difficulty)
    {
        if (Root is null) return;
        var panel = Top(ui, Root.Child("questlog"), "picture");
        panel.Visible = false;
        QuestLog = new QuestLogPanel(ui, panel, Root.Child("questlog"), book, difficulty);
        if (widgets.GetValueOrDefault("btQuests") is BaseButton quests)
        {
            quests.Disabled = false;
            quests.SelfModulate = Colors.White;
            quests.GetParent()?.MoveChild(quests, -1);
            quests.Pressed += ToggleQuestLog;
        }
    }

    /// <summary>
    /// <c>btQuests</c>' click: the quest log shown, or hidden when it is.
    /// </summary>
    public void ToggleQuestLog()
    {
        // Game::OnButtonClick S 005eb850: the log's Close when it is visible, else its Show
        if (QuestLog is null) return;
        if (QuestLog.IsOpen) QuestLog.Close();
        else QuestLog.Open();
    }

    Control Top(UiBuilder ui, UiElement e, string kind)
    {
        var c = ui.Build(e, this, Reference, kind);
        AnchorTo(c, e, ui);
        Register(c, e);
        return c;
    }

    Control Child(UiBuilder ui, UiElement e, Control parent, string kind)
    {
        var c = ui.Build(e, parent, parent.Size, kind);
        Register(c, e);
        return c;
    }

    // the widget and the layout widgets under it, by their names
    void Register(Control c, UiElement e)
    {
        widgets[e.Name] = c;
        foreach (var n in c.FindChildren("*", "", true, false).OfType<Control>())
            if (n.HasMeta(UiBuilder.LayoutMeta)) widgets.TryAdd(n.Name, n);
    }

    // a top-level widget keeps its corner: anchored by its deployment's alignment (right/bottom → 1, centre → 0.5)
    static void AnchorTo(Control c, UiElement e, UiBuilder ui)
    {
        var r = e.Rect(Reference, ui.Screen);
        float Edge(string? align, string far) => align == far ? 1f : align == "center" ? 0.5f : 0f;
        float ax = Edge(e.DeploymentAttr("alignx"), "right"), ay = Edge(e.DeploymentAttr("aligny"), "bottom");
        c.AnchorLeft = c.AnchorRight = ax;
        c.AnchorTop = c.AnchorBottom = ay;
        c.OffsetLeft = r.Position.X - ax * Reference.X;
        c.OffsetRight = c.OffsetLeft + r.Size.X;
        c.OffsetTop = r.Position.Y - ay * Reference.Y;
        c.OffsetBottom = c.OffsetTop + r.Size.Y;
    }

    void Press(string name, Action pressed)
    {
        if (widgets.GetValueOrDefault(name) is BaseButton b) b.Pressed += pressed;
        else GD.PrintErr($"core.game.hud: menuingame.xml has no {name}");
    }

    void Disable(params string[] names)
    {
        foreach (var name in names)
            if (widgets.GetValueOrDefault(name) is BaseButton b)
            {
                b.Disabled = true;
                b.SelfModulate = new Color(0.6f, 0.6f, 0.6f);
            }
    }

    static void Mask(RenderContext rc, Control c, UiElement shape)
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

    public override void _UnhandledKeyInput(InputEvent e)
    {
        // the hotkeys click their buttons while they are shown and enabled (HandleHotkey S 0049ffc0): uiClick0 first
        if (e.IsActionPressed(StatisticsAction))
        {
            GetViewport().SetInputAsHandled();
            HotkeyClick("btStatistics");
            statisticsKey?.Invoke();
        }
        else if (e.IsActionPressed(OptionsAction) && widgets.GetValueOrDefault("btOptions") is BaseButton { Disabled: false })
        {
            GetViewport().SetInputAsHandled();
            HotkeyClick("btOptions");
            optionsKey?.Invoke();
        }
        else if (e.IsActionPressed(QuestsAction) && widgets.GetValueOrDefault("btQuests") is BaseButton { Disabled: false } quests
                 && quests.IsVisibleInTree())
        {
            GetViewport().SetInputAsHandled();
            HotkeyClick("btQuests");
            ToggleQuestLog();
        }
    }

    /// <summary>
    /// A HUD button's hotkey (<c>nUi::Object::HandleHotkey</c> S 0049ffc0): the button of that layout name clicks (uiClick0) while
    /// it is shown and enabled; true when it did. The keys that only some of the original's buttons answer to call it before
    /// their action.
    /// </summary>
    public bool HotkeyClick(string name) => Sadk.Presentation.Audio.UiSounds.HotkeyClick(widgets.GetValueOrDefault(name) as BaseButton);

    Action? statisticsKey, optionsKey;

    void OpenOptions(IntentEmitter intents)
    {
        if (!Paused()) intents.Emit("engine.options");
    }

    public override void _Process(double delta)
    {
        // btSpeed's pictures: x2 at speed 2, x3 at speed 3
        int speed = (int)MathF.Floor(host.Clock.TimeScale);
        if (x2 is not null) x2.Visible = speed == 2;
        if (x3 is not null) x3.Visible = speed == 3;
    }
}

/// <summary>
/// The frame's intents: <c>core.game.statistics {series?, tab?}</c> opens or closes the statistics panel (<c>btStatistics</c>; a
/// series 0..7 opens it on that category, a tab 0..3 on that page), <c>core.game.statistics.click {list, row}</c> clicks one of its rows, <c>core.game.messages.goto {row}</c> clicks a message row as the left button does,
/// <c>core.game.messages.delete {row}</c> as the right button does; <c>core.game.minimap {u, v}</c> left-clicks the minimap at a
/// point of its widget (0..1 across and down: the camera moves there), <c>core.game.minimap.wheel {u, v, notches}</c> turns the
/// mouse wheel there (forward positive), <c>core.game.minimap.pan {dx, dy}</c> drags the picture with the middle button by that
/// fraction of the widget.
/// </summary>
public sealed class HudHandlers
{
    readonly CurrentMatch match;

    public HudHandlers(CurrentMatch match) => this.match = match;

    [Handler("core.game.statistics")]
    void Statistics(SeriesParams p)
    {
        if (match.Hud?.Statistics is not { } s) return;
        if (p.Series >= 0 || p.Tab >= 0)
        {
            if (p.Series >= 0) s.Choose(p.Series);
            if (p.Tab >= 0) s.ShowTab(p.Tab);
            if (!s.Visible || s.Fading) s.Open();
        }
        else s.Toggle();
        GD.Print($"core.game.statistics: {(s.Visible ? $"open, tab {s.Tab}, series {s.Category}, shown players {string.Join(",", s.ShownPlayers)}" : "closed")}");
    }

    /// <summary>
    /// <c>core.game.statistics.click {list, row}</c>: a click on a row of the open statistics panel: list 0 the goods rows, 1 the
    /// soldier rows (the good's inventory curve on or off), 2 the player rows (the curve's switch), 3 the building rows (select
    /// the nearest building of the type).
    /// </summary>
    [Handler("core.game.statistics.click")]
    void StatisticsClick(StatisticsClickParams p)
    {
        if (match.Hud?.Statistics is not { } s) return;
        switch (p.List)
        {
            case 0 or 1: s.ClickGoodRow(p.List, p.Row); break;
            case 2: s.ClickPlayerRow(p.Row); break;
            case 3: s.ClickBuildingRow(p.Row); break;
        }
        GD.Print($"core.game.statistics.click: list {p.List} row {p.Row}: inventory curves {string.Join(",", s.InventoryGoods.Select(g => g.Key))}; "
            + $"switches {string.Join("", Enumerable.Range(0, 8).Select(i => s.CurveEnabled(i) ? '1' : '0'))}; {(s.Visible ? "open" : "closing")}");
    }

    [Handler("core.game.messages.goto")]
    void GoTo(RowParams p) => match.Hud?.Messages?.ClickRow(p.Row, left: true);

    [Handler("core.game.messages.delete")]
    void Delete(RowParams p) => match.Hud?.Messages?.ClickRow(p.Row, left: false);

    /// <summary>
    /// <c>core.game.quests</c>: a click on <c>btQuests</c> (the quest log shown or hidden).
    /// </summary>
    [Handler("core.game.quests")]
    void Quests() => match.Hud?.ToggleQuestLog();

    /// <summary>
    /// <c>core.game.topbar {menu, entry}</c>: a click on a drop-down's button (<c>entry</c> −1; <c>menu</c> 0 <c>cbMessages</c>, 1
    /// <c>cbMenu</c>) or on one of its entries.
    /// </summary>
    [Handler("core.game.topbar")]
    void TopBar(TopBarParams p)
    {
        if ((p.Menu == 0 ? match.Hud?.MessageFilter : match.Hud?.Menu) is not { } d) return;
        if (p.Entry < 0) d.Toggle();
        else d.Choose(p.Entry);
    }

    /// <summary>
    /// <c>core.game.requester {yes}</c>: the open requester answered (Yes or No).
    /// </summary>
    [Handler("core.game.requester")]
    void Requester(AnswerParams p)
    {
        if (match.Hud?.LeaveRequester is not { } r) return;
        if (p.Yes) r.Yes();
        else r.Close();
    }

    /// <summary>
    /// <c>core.game.loadpanel {row, load, delete, answer}</c>: a row of the load panel marked (−1: none) and, with <c>load</c>,
    /// loaded; <c>delete</c> clicks <c>btDelete</c>, <c>answer</c> (≥ 0) presses that button of the panel's message box.
    /// </summary>
    [Handler("core.game.loadpanel")]
    void LoadPanel(LoadPanelParams p)
    {
        if (match.Hud?.LoadPanel is not { } panel) return;
        if (p.Row >= 0) panel.Select(p.Row);
        if (p.Delete) panel.AskDelete();
        if (p.Answer >= 0) panel.MessageBox?.Answer(p.Answer);
        if (p.Load) panel.Load();
        GD.Print($"core.game.loadpanel: {(panel.Visible ? "open" : "closed")}, {panel.Files.Count} saves: {string.Join(", ", panel.Files)}");
    }

    /// <summary>
    /// <c>core.game.savepanel {row, name, save, delete, answer}</c>: a row of the save panel marked (−1: none; its name goes into
    /// the edit line), <c>name</c> typed into the emptied edit line character by character (the field's rules apply),
    /// <c>delete</c> clicks <c>btDelete</c>, <c>answer</c> (≥ 0) presses that button of the panel's message box, <c>save</c>
    /// clicks <c>btLoad</c> (the save).
    /// </summary>
    [Handler("core.game.savepanel")]
    void SavePanel(SavePanelParams p)
    {
        if (match.Hud?.SavePanel is not { } panel) return;
        if (p.Row >= 0) panel.Select(p.Row);
        if (p.Name is { } name && panel.Edit is { } edit)
        {
            edit.Text = "";
            foreach (char c in name) edit.Type(c);
        }
        if (p.Delete) panel.AskDelete();
        if (p.Answer >= 0) panel.MessageBox?.Answer(p.Answer);
        if (p.Save) panel.Confirm();
        GD.Print($"core.game.savepanel: {(panel.Visible ? "open" : "closed")}, name \"{panel.Edit?.Text}\", box action {panel.BoxAction}, "
            + $"{panel.Files.Count} saves: {string.Join(", ", panel.Files)}");
    }

    /// <summary>
    /// <c>core.game.sacrificetarget {player}</c>: an entry of the open target chooser clicked (−1: closed).
    /// </summary>
    [Handler("core.game.sacrificetarget")]
    void SacrificeTarget(PlayerParams p)
    {
        if (match.Hud?.SacrificeTargets is not { } panel) return;
        GD.Print($"core.game.sacrificetarget: targets {string.Join(", ", panel.Targets)}");
        if (p.Player < 0) panel.Close();
        else panel.Choose(p.Player);
    }

    /// <summary>
    /// <c>core.game.sacrificetarget.open {building}</c> (debug): the target chooser opened for a building as action 22 opens it.
    /// </summary>
    [Handler("core.game.sacrificetarget.open")]
    void OpenSacrificeTarget(BuildingParams p) => match.Hud?.OpenSacrificeTargets(new EntityId(p.Building));

    [Handler("core.game.minimap")]
    void Minimap(PointParams p) => match.Hud?.Minimap?.FocusAt(new Vector2(p.U, p.V));

    [Handler("core.game.minimap.wheel")]
    void MinimapWheel(MinimapWheelParams p) => match.Hud?.Minimap?.Wheel(p.Notches, new Vector2(p.U, p.V));

    [Handler("core.game.minimap.pan")]
    void MinimapPan(MinimapPanParams p) => match.Hud?.Minimap?.Pan(p.Dx, p.Dy);
}

/// <summary>
/// A drop-down of the top bar (0 <c>cbMessages</c>, 1 <c>cbMenu</c>) and its entry (−1: the button).
/// </summary>
public sealed record TopBarParams(int Menu = 0, int Entry = -1);

/// <summary>
/// A statistics series and a page (−1 both: toggle without choosing).
/// </summary>
public sealed record SeriesParams(int Series = -1, int Tab = -1);

/// <summary>
/// A row of the statistics panel: list 0 goods, 1 soldiers, 2 players, 3 buildings.
/// </summary>
public sealed record StatisticsClickParams(int List = 0, int Row = 0);

/// <summary>
/// A message row 0..6.
/// </summary>
public sealed record RowParams(int Row = 0);

/// <summary>
/// A point of the minimap, 0..1 across and down.
/// </summary>
public sealed record PointParams(float U = 0.5f, float V = 0.5f);

/// <summary>
/// The mouse wheel turned by <c>Notches</c> (forward positive: zoom in) over a point of the minimap, 0..1 across and down.
/// </summary>
public sealed record MinimapWheelParams(float U = 0.5f, float V = 0.5f, int Notches = 1);

/// <summary>
/// A middle-button drag over the minimap by (<c>Dx</c>, <c>Dy</c>), fractions of the widget.
/// </summary>
public sealed record MinimapPanParams(float Dx = 0f, float Dy = 0f);

/// <summary>
/// A requester's answer.
/// </summary>
public sealed record AnswerParams(bool Yes = false);

/// <summary>
/// A load panel row (−1 none), whether to load it, to click <c>btDelete</c>, and the message box's button to press (−1 none).
/// </summary>
public sealed record LoadPanelParams(int Row = -1, bool Load = false, bool Delete = false, int Answer = -1);

/// <summary>
/// A save panel row (−1 none), a name to type (null: none), whether to save, to click <c>btDelete</c>, and the message box's
/// button to press (−1 none).
/// </summary>
public sealed record SavePanelParams(int Row = -1, string? Name = null, bool Save = false, bool Delete = false, int Answer = -1);

/// <summary>
/// A player index (−1 none).
/// </summary>
public sealed record PlayerParams(int Player = -1);

/// <summary>
/// A building's entity id.
/// </summary>
public sealed record BuildingParams(int Building = 0);
