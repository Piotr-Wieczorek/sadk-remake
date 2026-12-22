using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Core.Game.Rendering.Selection;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Hud.Sacrifices;

/// <summary>
/// The sacrifice bar top right (<c>nMenu::SacrificePanel</c>, <c>menuingame.xml &lt;sacrificePanel&gt;</c>; ingame-ui.md §3.8.9): the
/// running, prepared, ready and researched sacrifices of the local player in one row, the sacrifices aimed at the local player in
/// a second, refreshed every frame from the views by <see cref="SacrificeBarModel"/> into two frames in turn, of which only what
/// changed reaches the buttons. Built from the layout:
/// <list type="bullet">
/// <item><description>the panel: its nine-slice <c>shape</c> (<c>ui_ingame 480 872 40 40</c>, border 16, stretched) at its deployment
/// (aligned right and top, offset −30 52, 50 × 61 until the bar sizes it), under the HUD root after the goods bar
/// (<c>Game::SetupHud</c> S 005ed700);</description></item>
/// <item><description>15 buttons from the member <c>buff</c> and 15 from <c>antibuff</c> (<c>SacrificePanel::InitAndAttachToParent</c>
/// S 006269b0: <c>SacrificePanelButton</c>s, 0x11c8 bytes, the second row with the <c>SacrificePanelButtonAntiBuff</c> vtables and the
/// sacrifice tooltip); each a <c>nUi::Button</c> (<c>SacrificePanelButton::ctor</c> S 00645b70) with the members <c>progress</c>
/// (template <c>progressbarSmall</c>, above it), <c>alphafanRegen</c> and <c>alphafanResearch</c> attached in this order
/// (<c>SacrificePanelButton::Create</c> S 00645c20), loaded by <c>SacrificePanelButton::LoadFromXml</c> S 00645a20, and its text
/// (<c>Mini_Silk</c>, offset 0 27: the time under the icon). A fan without a <c>timedtexture</c> draws
/// <c>timedGoodButton.png</c> (<c>AlphaFanPicture</c>'s attach, vtable slot 2, S 004cdbe0); the research fan is drawn at the button's
/// <c>questionmarkalpha</c> (<c>SetResearchProgress</c> S 00645b00), which the shipped layout puts on <c>alphafanResearch</c> where
/// the button does not read it, so the constructor's 0.5 holds.</description></item>
/// </list>
/// The icon of a definition (<c>IconConfig::ApplyGoodIconToButton</c> S 0060f120) goes on all four of the button's states, so a
/// bar button has no hover or pressed look. A click on a button of the sacrifice row selects its building
/// (<see cref="SelectBuilding"/>); a click on an incoming-row button does nothing at all, without the click sound [known]: the
/// antibuff buttons' (<c>SacrificePanelButtonAntiBuff</c>) primary vtable 007f3414 differs from the normal
/// <c>SacrificePanelButton</c>'s 007f77ec only in slot 34 (+0x88), <c>nUi::Button::OnClicked</c> S 004b12d0 there and the empty
/// S 005657b0 here, so no <c>uiClick0</c>, no parent <c>OnChildClicked</c> (<c>SacrificePanel::OnItemClicked</c> S 00624bd0 is
/// never reached), no click observers and no Lua <c>&lt;name&gt;_isClicked</c> event.
/// </summary>
public sealed partial class SacrificeBar : Control
{
    readonly IMatchHost host = null!;
    readonly int local;
    readonly UiBuilder ui = null!;
    readonly GoodIcons icons = null!;
    readonly Control panel = null!;
    readonly Item[] sacrifices = Array.Empty<Item>();
    readonly Item[] incoming = Array.Empty<Item>();
    readonly Dictionary<RegistryEntry, Texture2D?> pictures = new();

    // the bar's question of the world and what the bar draws now: its own copy of the answer it applied last (an answer is
    // the read model's to fill again once the frame has passed)
    readonly WatchedAnswer<SacrificeBarQuestion, SacrificeBarFrame> watched = new();
    readonly SacrificeBarFrame drawn = new();

    /// <summary>
    /// The places of the layout.
    /// </summary>
    public SacrificeBarLayout Layout { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>
    /// The frame shown last (null before the first).
    /// </summary>
    public SacrificeBarFrame? Shown { get; private set; }

    /// <summary>
    /// A click on a sacrifice-row button: the building and the cursor.
    /// </summary>
    public event Action<EntityId, Vector2>? BuildingClicked;

    public SacrificeBar() { }

    /// <param name="ui">builds the members</param>
    /// <param name="panel">the built <c>sacrificePanel</c> (its picture and place come from the frame)</param>
    /// <param name="e">its element</param>
    /// <param name="icons">the sacrifices' icons (<c>iconconfig.xml &lt;Sacrifices&gt;</c>)</param>
    /// <param name="host">the world the bar reads</param>
    /// <param name="local">the local player</param>
    public SacrificeBar(UiBuilder ui, Control panel, UiElement e, GoodIcons icons, IMatchHost host, int local)
    {
        Name = "sacrificeBar";
        this.ui = ui;
        this.icons = icons;
        this.host = host;
        this.local = local;
        this.panel = panel;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        panel.AddChild(this);
        Layout = SacrificeBarLayout.From(e);
        sacrifices = Buttons(e.Child("buff"), "buff");
        incoming = Buttons(e.Child("antibuff"), "antibuff");
        // the antibuff buttons' slot 34 is empty (S 005657b0): their clicks sound nothing
        foreach (var item in incoming) item.Root.ClickSound = false;
        foreach (var item in sacrifices)
            item.Root.Pressed += () =>
            {
                if (item.Building.IsValid) BuildingClicked?.Invoke(item.Building, GetViewport().GetMousePosition());
            };
        // SacrificePanel::Update S 006264d0 hides the panel while it shows nothing
        panel.Visible = false;
    }

    Item[] Buttons(UiElement member, string name)
    {
        var list = new Item[SacrificeBarModel.Capacity];
        float alpha = member.Float("questionmarkalpha", SacrificeButtonDefaults.QuestionMarkAlpha);
        for (int i = 0; i < list.Length; i++)
        {
            var root = (UiButton)ui.Build(member, this, panel.Size, "button");
            root.Name = $"{name}{i}";
            root.Visible = false;
            if (root.Label is { } label) label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            var item = new Item { Root = root };
            // the bar and both fans start visible, as built (Object::ctor S 004a3cc0 sets visible; ProgressBar::ctor S 004bd280,
            // AlphaFanPicture::ctor S 004ce490 / Create S 004cdbe0 and SacrificePanelButton::ctor S 00645b70 / Create S 00645c20 /
            // LoadFromXml S 00645a20 never hide them, and the layout's buff / antibuff give them no visible attribute). The bar is
            // not written: its value is 0 from ProgressBar::ctor S 004bd280, but its fill (UpdateFill S 004bd580) is applied only
            // by SacrificePanelButton::SetProgress S 00645b50 from UpdateSacrificeButtons (S 0062556c), so a fresh bar shows its
            // layout; the fans at progress 0 (AlphaFanPicture::ctor S 004ce490)
            if (member.Child("progress") is { Exists: true } progress && ui.Build(progress, root, root.Size, "progressbar") is UiProgress bar)
            {
                bar.Visible = true;
                item.Progress = bar;
            }
            item.Regen = UiAlphaFan.Build(ui, member.Child("alphafanRegen"), root, UiSacrificeButton.DefaultFanTexture);
            item.Research = UiAlphaFan.Build(ui, member.Child("alphafanResearch"), root, UiSacrificeButton.DefaultFanTexture);
            foreach (var f in new[] { item.Regen, item.Research })
                if (f is not null)
                {
                    f.Visible = true;
                    f.Progress = 0;
                }
            if (item.Research is not null) item.Research.Modulate = new Color(1, 1, 1, alpha);
            list[i] = item;
        }
        return list;
    }

    // a button with its members. [known] A fresh button's bar and both fans are visible: Object::ctor S 004a3cc0 sets visible,
    // the layout has no "visible" attribute, and the load's UpdateSacrificeButtons hides only the button (Object::Hide S 004a1130;
    // OnParentHidden S 004a11c0 leaves the children's flags). A button keeps its bar's and fans' visibility, progress and tooltip
    // where the frame leaves them: the codes 1, 2, 4, 8 of an ordered site (state 3) only show and place the button, its text ""
    // (UpdateSacrificeButtons S 00625300 → 00625bd8); 4 cannot occur in state 3 (CheckCanStart S 00560f20 returns 4 only for
    // state 0). Whether a button first shows a site with code 1, 2 or 8 is runtime-only; then the original draws the bar as laid
    // out and the fans at progress 0, as here.
    sealed class Item
    {
        public required UiButton Root;
        public UiProgress? Progress;
        public UiAlphaFan? Regen, Research;
        public EntityId Building = EntityId.None;
    }

    /// <summary>
    /// A left click on the sacrifice row's button <paramref name="index"/> (0..14, the slot) as its pressed signal gives it, the
    /// cursor on the button's centre; false when that button is hidden.
    /// </summary>
    public bool Click(int index)
    {
        if (index < 0 || index >= sacrifices.Length || !sacrifices[index].Root.Visible) return false;
        var item = sacrifices[index];
        if (item.Building.IsValid) BuildingClicked?.Invoke(item.Building, item.Root.GetGlobalRect().GetCenter());
        return true;
    }

    /// <summary>
    /// A left click on the sacrifice row's button <paramref name="index"/> through the viewport's input as the mouse gives it (the
    /// cursor moved onto the button's centre, a press and a release there): the whole input path, the world's click handling
    /// included; false when that button is hidden.
    /// </summary>
    public bool MouseClick(int index)
    {
        if (index < 0 || index >= sacrifices.Length || !sacrifices[index].Root.Visible) return false;
        var at = sacrifices[index].Root.GetGlobalRect().GetCenter();
        GetViewport().WarpMouse(at);
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at,
                ButtonMask = down ? MouseButtonMask.Left : 0,
            });
        return true;
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (host is null) return;
        // a standing question of the bar's frame, made anew only when the panel's size changed; the bar keeps what it shows
        // until the answer is there
        var q = watched.Question;
        if (q is null || q.Width != panel.Size.X || q.Height != panel.Size.Y) q = new SacrificeBarQuestion(local, Layout, panel.Size.X, panel.Size.Y);
        if (watched.TryAnswer(host, host.World, q, out var next)) Apply(next);
    }

    public override void _ExitTree() => watched.Dispose();

    /// <summary>
    /// Shows a frame: each button whose slot differs from the one drawn is set, the panel sized and shown or hidden. The frame
    /// is copied into the bar's own (<see cref="Shown"/>), so it may be filled again afterwards.
    /// </summary>
    public void Apply(SacrificeBarFrame frame)
    {
        bool first = Shown is null;
        for (int i = 0; i < sacrifices.Length; i++)
        {
            var slot = i < frame.Sacrifices.Count ? frame.Sacrifices[i] : null;
            if (first || slot != drawn.SacrificeSlots[i]) Show(sacrifices[i], slot);
            drawn.SacrificeSlots[i] = slot;
        }
        for (int i = 0; i < incoming.Length; i++)
        {
            var slot = i < frame.Incoming.Count ? frame.Incoming[i] : null;
            if (first || slot != drawn.IncomingSlots[i]) Show(incoming[i], slot);
            drawn.IncomingSlots[i] = slot;
        }
        drawn.Width = frame.Width;
        drawn.Height = frame.Height;
        drawn.Visible = frame.Visible;
        Shown = drawn;
        if (panel.Size.X != frame.Width || panel.Size.Y != frame.Height)
        {
            panel.OffsetLeft = panel.OffsetRight - frame.Width;
            panel.OffsetBottom = panel.OffsetTop + frame.Height;
        }
        panel.Visible = frame.Visible;
    }

    void Show(Item b, SacrificeSlot? shown)
    {
        if (shown is not { } slot)
        {
            b.Root.Visible = false;
            b.Building = EntityId.None;
            return;
        }
        var button = b.Root;
        button.Visible = true;
        button.Position = new Vector2(slot.X, slot.Y);
        b.Building = slot.Building;
        if (slot.Icon is { } def) button.TextureNormal = button.TextureHover = button.TexturePressed = Picture(def);
        if (slot.Text is { } text && button.Label is { } label) label.Text = text;
        // [TODO] S 006269b0 / S 00647740: the incoming row's buttons carry the sacrifice tooltip (kind 1, TooltipSacrifice::ShowFor
        // with the definition of button +0x450: name, description, costs, durations); it is not built, so the definition's name,
        // the description S 00625d90 sets alongside it, is the tooltip
        if (slot.Tip is { } tip) button.TooltipText = tip;
        if (slot.Bar is { } bar && b.Progress is { } progress)
        {
            progress.Visible = bar.Visible;
            if (bar.Visible) progress.Value = bar.Value;
        }
        Gauge(b.Regen, slot.RegenFan);
        Gauge(b.Research, slot.ResearchFan);
    }

    static void Gauge(UiAlphaFan? fan, SacrificeGauge? gauge)
    {
        if (fan is null || gauge is not { } g) return;
        fan.Visible = g.Visible;
        if (g.Visible) fan.Progress = g.Value;
    }

    Texture2D? Picture(RegistryEntry def)
    {
        if (pictures.TryGetValue(def, out var t)) return t;
        t = def.Definition is SacrificeDef d ? ui.Picture(SacrificeIcons.Of(d, icons)) : null;
        pictures[def] = t;
        return t;
    }

    /// <summary>
    /// The click on a sacrifice-row button (<c>SacrificePanel::OnItemClicked</c> S 00624bd0): nothing when no building has the
    /// button's id (<c>FindBuildingByUnique</c>, any owner); else the building becomes the selection
    /// (<see cref="BuildController.SelectBuilding"/>: <c>Selection::ResetHandles</c>, <c>SelectBuilding</c>,
    /// <c>MenuSelection::ResetAndRefresh(1)</c> S 00617db0, then the menu selection's cell set to the building's). The camera does not
    /// move (<c>RefreshFromGameSelection</c> S 00617800 is called with <c>focusCell</c> 0). The building and its cell are those
    /// of the records the match was sent (<see cref="MapObjectPickList.TryBuilding"/>).
    /// </summary>
    public static void SelectBuilding(BuildController build, EntityId building, Vector2 cursor)
    {
        if (!build.Pointer.Picks.TryBuilding(building, out var cell, out _)) return;
        build.SelectBuilding(building, cell, cursor);
        GD.Print($"core.game.sacrificebar: building {building} at ({cell.X}, {cell.Y}): mode {build.Selection.Mode}, kind {build.Selection.Kind}");
    }
}

/// <summary>
/// The constructor's values of a bar button (<c>SacrificePanelButton::ctor</c> S 00645b70) and of a box's sacrifice button
/// (<c>SacrificeButton::ctor</c> S 0062f9c0).
/// </summary>
public static class SacrificeButtonDefaults
{
    /// <summary>
    /// <c>questionmarkalpha</c> (bar button +0x11c0, box button +0xd90) before the layout sets it: 0.5.
    /// </summary>
    public const float QuestionMarkAlpha = 0.5f;
}

/// <summary>
/// The bar's intent: <c>core.game.sacrificebar {button, mouse}</c> clicks the sacrifice row's button 0..14 (its slot) as the left
/// button does (the unattended runs); with <c>mouse=true</c> the click goes through the viewport's input as a real mouse click.
/// </summary>
public sealed class SacrificeBarHandlers
{
    /// <summary>
    /// The match's game screen frame, bound by the HUD's installer while the match runs.
    /// </summary>
    internal MatchBinding<HudFrame> Frame { get; } = new();

    [Sadk.Engine.Intents.Handler("core.game.sacrificebar")]
    void Click(SacrificeBarParams p)
    {
        if (Frame.Target?.Sacrifices is not { } bar) return;
        bool shown = p.Mouse ? bar.MouseClick(p.Button) : bar.Click(p.Button);
        GD.Print($"core.game.sacrificebar: button {p.Button}: {(shown ? "clicked" : "hidden")}");
    }
}

/// <summary>
/// A button of the bar's sacrifice row (its slot, 0..14); <c>Mouse</c>: through the viewport's input.
/// </summary>
public sealed record SacrificeBarParams(int Button = 0, bool Mouse = false);
