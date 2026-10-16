using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Selection;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// The in-game settings panel (<c>menuIngameSettings.xml</c>, <c>nMenu::IngameSettingsPanel</c>; ingame-ui.md §3.8.2,
/// hud-panels.md §3.3), built from its layout: the frame, the close button (Esc) and two tabs. Tab 0 (<c>!MILITARY</c>) holds
/// <c>contSettings</c>: the garrison sliders near, medium, far, the defence slider (set from the local player's values when
/// the panel opens) and the diplomacy view's frame. Tab 1 (<c>!GOODS</c>) holds the transport priority list (19 slots in rank
/// order over a local copy: a click picks a good up, a click on another slot moves it there with
/// <see cref="PriorityCopy.MoveRank"/>, any other click or a right click drops it) and <c>contGoodSpreading</c>, the goods
/// distribution (<c>GoodArrangementPanel</c>: a button per group, a building and slider per entry, a slider move sends
/// <c>0x2001F</c> at once). <c>btConfirm</c> sends the sliders and the priority copy (<see cref="SettingsRules.Confirm"/>)
/// and closes the panel; closing otherwise drops the copy.
/// <para>
/// The remake's own: a reset button under each list (<c>0x20022</c> for the priorities, <c>0x20020</c> for the shown
/// distribution group), commands the original's interface never sends; the copy follows the player's list when it changes.
/// The diplomacy rows (<c>player0..5</c>) are drawn from the layout but not filled.
/// </para>
/// </summary>
public sealed partial class IngameSettingsPanel : Control
{
    /// <summary>
    /// The panel's layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menuIngameSettings.xml";

    /// <summary>
    /// The input action of <c>btSettings</c>'s hotkey (<c>hotkey="l"</c> in <c>menuingame.xml</c>); it emits
    /// <c>core.game.settings</c>.
    /// </summary>
    public const string SettingsAction = "core.game.settings";

    /// <summary>
    /// The panel's fade (S 00620970 fades it out over 0.2 s; opening fades as long).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    public static IReadOnlyList<(string Action, InputEvent[] Events)> Actions => new (string, InputEvent[])[]
    {
        (SettingsAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.L } }),
    };

    readonly UiBuilder ui = null!;
    readonly ISimHost host = null!;
    readonly int local;
    readonly Func<IGameCommand, bool> submit = null!;
    readonly GoodIcons goods = null!;
    readonly BuildingIcons buildings = null!;
    readonly CurrentMatch match = null!;
    readonly IntentEmitter intents = null!;
    readonly UiButton?[] slots = new UiButton?[SettingsRules.PrioritySlots];
    readonly UiGoodButton?[] groupButtons = new UiGoodButton?[SettingsRules.GroupButtons];
    readonly Control?[] pairs = new Control?[SettingsRules.EntryPairs];
    readonly UiSlider?[] weights = new UiSlider?[SettingsRules.EntryPairs];
    readonly int[] pairEntry = new int[SettingsRules.EntryPairs];
    UiSlider? near, medium, far, defense;
    UiTabs? tabs;
    UiButton? drag;
    Texture2D? notUsed;
    PriorityCopy? copy;
    List<GoodRank>? loadedFrom;
    IReadOnlyList<ArrangementGroup> groups = Array.Empty<ArrangementGroup>();
    int picked = -1, selectedGroup = -1;

    public IngameSettingsPanel() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the panel's layout (<see cref="LayoutFile"/>)</param>
    /// <param name="host">the tick driver whose world is read</param>
    /// <param name="local">the local player</param>
    /// <param name="submit">sends a command of the local player</param>
    /// <param name="goods">the good icons</param>
    /// <param name="buildings">the building icons</param>
    /// <param name="match">the match (its keys while the session hangs)</param>
    /// <param name="intents">where the hotkey goes</param>
    public IngameSettingsPanel(UiBuilder ui, XDocument? layout, ISimHost host, int local, Func<IGameCommand, bool> submit, GoodIcons goods,
                               BuildingIcons buildings, CurrentMatch match, IntentEmitter intents)
    {
        this.ui = ui;
        this.host = host;
        this.local = local;
        this.submit = submit;
        this.goods = goods;
        this.buildings = buildings;
        this.match = match;
        this.intents = intents;
        Name = "IngameSettings";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        if (layout?.Root is not { } root)
        {
            GD.PrintErr($"core.game.settings: {LayoutFile} missing; no settings panel");
            return;
        }
        Build(ui.Templates.Element(root));
    }

    /// <summary>
    /// The panel's local priority copy (null before it opened).
    /// </summary>
    public PriorityCopy? Copy => copy;

    /// <summary>
    /// The tab shown.
    /// </summary>
    public int Tab => tabs?.Active ?? -1;

    /// <summary>
    /// The rank picked up (−1 none).
    /// </summary>
    public int Picked => picked;

    void Build(UiElement root)
    {
        var rect = root.Rect(ui.Screen, ui.Screen);
        Size = rect.Size;
        CustomMinimumSize = rect.Size;
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -rect.Size.X / 2;
        OffsetRight = rect.Size.X / 2;
        OffsetTop = -rect.Size.Y / 2;
        OffsetBottom = rect.Size.Y / 2;
        ui.Shape(this, root.Child("shape"), root);
        foreach (var child in root.Created()) ui.Build(child, this, rect.Size);
        tabs = Find<UiTabs>("tab");
        // the panel's members on the tab pages [inferred: the class attaches them; contSettings centres on page 0, the
        // distribution sits right of the priority list on page 1]
        if (tabs is { Pages.Count: >= 2 })
        {
            ui.Build(root.Child("contSettings"), tabs.Pages[0], tabs.Pages[0].Size, "picture");
            ui.Build(root.Child("contGoodSpreading"), tabs.Pages[1], tabs.Pages[1].Size, "picture");
        }
        else GD.PrintErr($"core.game.settings: {LayoutFile} has no tab control with two pages");
        notUsed = ui.Picture(Path.GetFileNameWithoutExtension(root.Attr("texturePrioNotUsed") ?? ""), root.Attr("mappingPrioNotUsed"));
        near = Find<UiSlider>("sliderNear");
        medium = Find<UiSlider>("sliderMedium");
        far = Find<UiSlider>("sliderFar");
        defense = Find<UiSlider>("sliderDefense");
        for (int r = 0; r < slots.Length; r++)
        {
            int rank = r;
            slots[r] = Find<UiButton>($"goodprioslot{r}");
            if (slots[r] is { } s) s.Pressed += () => SlotClicked(rank);
        }
        drag = Find<UiButton>("dragslot");
        if (drag is not null)
        {
            drag.Visible = false;
            drag.MouseFilter = MouseFilterEnum.Ignore;
        }
        foreach (var confirm in FindAll<UiButton>("btConfirm")) confirm.Pressed += Confirm;
        if (Find<UiButton>("closeButton") is { } close) close.Pressed += Close;
        for (int i = 0; i < groupButtons.Length; i++)
        {
            int index = i;
            groupButtons[i] = Find<UiGoodButton>($"waregroup{i}");
            if (groupButtons[i] is { } b) b.Pressed += () => SelectGroup(index);
        }
        for (int i = 0; i < pairs.Length; i++)
        {
            int index = i;
            pairs[i] = Find<Control>($"building{i}");
            weights[i] = Find<UiSlider>($"slider{i}");
            if (weights[i] is { } w) w.ValueChanged += v => WeightChanged(index, v);
        }
        // the remake's own reset buttons, in the look of the layouts' button template
        AddReset(Find<Control>("contGoodPriority"), "btResetPriorities", "!core.game.settings.resetpriorities", ResetPriorities);
        AddReset(Find<Control>("contGoodSpreading"), "btResetDistribution", "!core.game.settings.resetdistribution", ResetDistribution);
    }

    void AddReset(Control? parent, string name, string key, Action pressed)
    {
        if (parent is null) return;
        var e = new XElement(name, new XAttribute("template", "button"),
            new XElement("deployment", new XAttribute("alignx", "center"), new XAttribute("aligny", "bottom"), new XAttribute("offset", "0 -8")),
            new XElement("text", new XAttribute("content", key)));
        var b = (UiButton)ui.Build(ui.Templates.Element(e), parent, parent.Size, "button");
        b.Pressed += pressed;
    }

    T? Find<T>(string name) where T : class => FindChild(name, true, false) as T;

    IEnumerable<T> FindAll<T>(string name) where T : class => FindChildren(name, "", true, false).OfType<T>();

    Player? Me => (host.World as World) is { } w && w.TryGetSystem<PlayerTable>(out var t) && PlayerTable.IsSlot(local) ? t[local] : null;

    /// <summary>
    /// Opens the panel (fade in): the sliders take the local player's values, the priority copy is taken, the distribution
    /// groups are read; <paramref name="tab"/> chooses a tab (−1 keeps the layout's default).
    /// </summary>
    public void Open(int tab = -1)
    {
        if (Me is not { } me) return;
        if (near is not null) near.Value = me.Military.NearFactor;
        if (medium is not null) medium.Value = me.Military.MediumFactor;
        if (far is not null) far.Value = me.Military.FarFactor;
        if (defense is not null) defense.Value = me.Military.DefenseFactor;
        LoadCopy(me);
        LoadGroups(me);
        if (tab >= 0) tabs?.Select(tab, notify: false);
        if (Visible) return;
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process).TweenProperty(this, "modulate:a", 1f, FadeSeconds);
    }

    /// <summary>
    /// Closes the panel; the priority copy is dropped.
    /// </summary>
    public void Close()
    {
        CancelDrag(silent: true);
        Visible = false;
    }

    /// <summary>
    /// <c>btSettings</c>: opens or closes the panel.
    /// </summary>
    public void Toggle(int tab = -1)
    {
        if (Visible && tab < 0) Close();
        else Open(tab);
    }

    void LoadCopy(Player me)
    {
        copy = PriorityCopy.Of(me.Priorities);
        loadedFrom = copy.Entries.ToList();
        picked = -1;
        RedrawSlots();
    }

    // the slots (S 00620460): slot r shows the good at rank r of the copy, a rank without one is disabled and shows the
    // "not used" picture
    void RedrawSlots()
    {
        if (copy is null) return;
        for (int r = 0; r < slots.Length; r++)
        {
            if (slots[r] is not { } s) continue;
            int good = copy.GoodAtRank(r);
            var def = good == -1 ? null : GoodOf(good);
            s.Disabled = good == -1;
            if (s.Icon is not null) s.Icon.Texture = def is null ? notUsed : ui.Picture(goods.Of(def.Name));
            s.TooltipText = def?.Name ?? "";
        }
    }

    GoodDef? GoodOf(int id) => host.World is World w && w.Registry is { } r && r.TryGetByOriginalId(BaseKinds.Good, id, out var e) ? e.Definition as GoodDef : null;

    void SlotClicked(int rank)
    {
        if (copy is null) return;
        if (picked < 0)
        {
            // pick the good up: the drag widget shows it and follows the cursor
            picked = rank;
            if (drag is not null)
            {
                drag.Visible = true;
                if (drag.Icon is not null) drag.Icon.Texture = slots[rank]?.Icon?.Texture;
                FollowCursor();
            }
            return;
        }
        if (rank != picked) copy.MoveRank(picked, rank);
        CancelDrag(silent: true);
        RedrawSlots();
    }

    /// <summary>
    /// <c>CancelSlotDrag</c> S 00620c90: the drag widget hidden and reset (the sound <c>uiCancel</c> unless silent; there is no
    /// audio yet).
    /// </summary>
    void CancelDrag(bool silent)
    {
        if (!silent && picked >= 0) GD.Print("core.game.settings: sound uiCancel");
        picked = -1;
        if (drag is not null) drag.Visible = false;
    }

    /// <summary>
    /// Moves a priority in the copy as a drag from slot <paramref name="from"/> to slot <paramref name="to"/> does (unattended
    /// runs).
    /// </summary>
    public void Move(int from, int to)
    {
        SlotClicked(from);
        SlotClicked(to);
    }

    /// <summary>
    /// <c>btConfirm</c>: the sliders and the copy sent (<see cref="SettingsRules.Confirm"/>), then the panel closes.
    /// </summary>
    public void Confirm()
    {
        if (copy is null) return;
        foreach (var c in SettingsRules.Confirm(near?.Value ?? 0, medium?.Value ?? 0, far?.Value ?? 0, copy, defense?.Value ?? 0)) submit(c);
        Close();
    }

    void ResetPriorities() => submit(new ResetTransportPriorities());

    void ResetDistribution()
    {
        if (selectedGroup >= 0 && selectedGroup < groups.Count) submit(new ResetDistribution(groups[selectedGroup].GroupId));
    }

    void LoadGroups(Player me)
    {
        if (host.World is not World { Registry: { } registry }) return;
        groups = SettingsRules.Groups(me.Arrangement, registry);
        for (int i = 0; i < groupButtons.Length; i++)
        {
            if (groupButtons[i] is not { } b) continue;
            b.Visible = i < groups.Count;
            if (i >= groups.Count) continue;
            var good = registry.TryGetByOriginalId(BaseKinds.Good, groups[i].GroupId, out var g) ? g : null;
            var name = (good?.Definition as GoodDef)?.Name;
            b.Set(new GoodSlot(good), false, name is null ? null : ui.Picture(goods.Of(name)), name);
            b.Marked = i == selectedGroup;
        }
        if (selectedGroup >= groups.Count) selectedGroup = -1;
        FillPairs();
    }

    /// <summary>
    /// <c>HandleWaregroupClick</c> S 00641570: the group's button marked, the others not, its unlocked entries in the pairs.
    /// </summary>
    public void SelectGroup(int index)
    {
        if (index < 0 || index >= groups.Count) return;
        selectedGroup = index;
        for (int i = 0; i < groupButtons.Length; i++)
            if (groupButtons[i] is { } b) b.Marked = i == index;
        FillPairs();
    }

    void FillPairs()
    {
        var entries = selectedGroup >= 0 && host.World is World { Registry: { } registry }
            ? SettingsRules.Unlocked(groups[selectedGroup], registry).ToList() : new();
        for (int i = 0; i < pairs.Length; i++)
        {
            if (pairs[i] is not { } pair) continue;
            pair.Visible = i < entries.Count;
            if (i >= entries.Count) continue;
            var (index, entry, building) = entries[i];
            pairEntry[i] = index;
            if (pair.GetNodeOrNull<TextureRect>("Shape") is { } shape && building is not null) shape.Texture = ui.Picture(buildings.Of(building));
            pair.TooltipText = building?.Name ?? "";
            pair.MouseFilter = MouseFilterEnum.Pass;
            if (weights[i] is { Dragging: false } w) w.Value = entry.Weight;
        }
    }

    void WeightChanged(int pair, float value)
    {
        if (selectedGroup < 0 || selectedGroup >= groups.Count) return;
        submit(SettingsRules.Weight(groups[selectedGroup], pairEntry[pair], value));
    }

    void FollowCursor()
    {
        if (drag?.GetParent() is Control parent) drag.Position = parent.GetLocalMousePosition() - drag.Size / 2;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (picked >= 0) FollowCursor();
        if (Me is not { } me) return;
        // the copy follows the player's list when that changes (a confirm or a reset executed) and nothing is picked up
        if (picked < 0 && loadedFrom is not null && !me.Priorities.Entries.Select(e => new GoodRank(e.Good, e.Rank)).SequenceEqual(loadedFrom))
            LoadCopy(me);
        // the distribution's sliders show the weights (they change after a reset)
        if (selectedGroup >= 0) FillPairs();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } mb) return;
        if (mb.ButtonIndex == MouseButton.Right)
        {
            // S 00620d60: a right click drops a picked-up good back; with nothing picked up the panel closes [inferred]
            AcceptEvent();
            if (picked >= 0) CancelDrag(silent: false);
            else Close();
        }
        else if (mb.ButtonIndex == MouseButton.Left && picked >= 0)
        {
            // a click in the panel off the slots drops the good (S 00620580)
            AcceptEvent();
            CancelDrag(silent: true);
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (Visible && e.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();
            Close();
            return;
        }
        if (e.IsActionPressed(SettingsAction))
        {
            GetViewport().SetInputAsHandled();
            if (match.TakesKey(SettingsAction)) intents.Emit(SettingsAction);
        }
    }

    /// <summary>
    /// <c>btSettings</c> of <c>menuingame.xml</c> (template <c>roundingamebutton</c>, its gear icon) at the right edge of the
    /// selection picture [inferred: the game screen attaches it to the <c>selectionPicture</c> group, 244 × 244 at the bottom
    /// left; the group itself is not built yet]; it emits <c>core.game.settings</c>.
    /// </summary>
    public static Control? HudButton(UiBuilder ui, XDocument? game, Control parent, IntentEmitter intents)
    {
        if (game?.Root is not { } root || root.Element("btSettings") is not { } bt || root.Element("selectionPicture") is not { } pictureGroup) return null;
        var group = ui.Templates.Element(pictureGroup);
        var size = group.DeploymentPair("size") ?? Vector2.Zero;
        var holder = new Control { Name = "SelectionPictureGroup", MouseFilter = MouseFilterEnum.Ignore, Size = size };
        holder.SetAnchorsPreset(LayoutPreset.BottomLeft);
        var offset = group.DeploymentPair("offset") ?? Vector2.Zero;
        holder.OffsetLeft = offset.X;
        holder.OffsetRight = offset.X + size.X;
        holder.OffsetTop = -size.Y + offset.Y;
        holder.OffsetBottom = offset.Y;
        parent.AddChild(holder);
        var button = (UiButton)ui.Build(ui.Templates.Element(bt), holder, size, "roundingamebutton");
        button.Pressed += () => intents.Emit(SettingsAction);
        return button;
    }
}

/// <summary>
/// The settings panel's intents: <c>core.game.settings {tab}</c> opens or closes it (the key L, <c>btSettings</c>; a tab
/// 0..1 opens it on that tab), <c>core.game.settings.move {from, to}</c> moves a priority in its copy,
/// <c>core.game.settings.confirm</c> presses <c>btConfirm</c>, <c>core.game.settings.group {index}</c> chooses a distribution
/// group.
/// </summary>
public sealed class SettingsHandlers
{
    readonly CurrentMatch match;

    public SettingsHandlers(CurrentMatch match) => this.match = match;

    [Handler("core.game.settings")]
    void Toggle(TabParams p)
    {
        if (match.Settings is not { } s) return;
        s.Toggle(p.Tab);
        GD.Print($"core.game.settings: {(s.Visible ? $"open, tab {s.Tab}" : "closed")}");
    }

    [Handler("core.game.settings.move")]
    void Move(MoveParams p)
    {
        if (match.Settings is not { } s || !s.Visible) return;
        s.Move(p.From, p.To);
        GD.Print($"core.game.settings: rank {p.From} to {p.To}: [{string.Join(", ", s.Copy?.Entries.OrderBy(e => e.Rank).Select(e => $"{e.Good:x}@{e.Rank}") ?? Array.Empty<string>())}]");
    }

    [Handler("core.game.settings.confirm")]
    void Confirm() => match.Settings?.Confirm();

    [Handler("core.game.settings.group")]
    void Group(GroupParams p) => match.Settings?.SelectGroup(p.Index);
}

/// <summary>
/// A settings tab (−1: toggle without choosing one).
/// </summary>
public sealed record TabParams(int Tab = -1);

/// <summary>
/// A move in the priority list: from one rank to another.
/// </summary>
public sealed record MoveParams(int From, int To);

/// <summary>
/// A distribution group's index.
/// </summary>
public sealed record GroupParams(int Index);
