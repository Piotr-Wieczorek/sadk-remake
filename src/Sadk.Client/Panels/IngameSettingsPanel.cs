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
/// <c>contSettings</c> (<c>MilitaryPanel</c>): the garrison sliders near, medium, far, the defence slider and the diplomacy
/// view, a row per player slot 0..5 filled every frame (<see cref="DiplomacyRules"/>). Tab 1 (<c>!GOODS</c>) holds the
/// transport priority list (19 slots in rank order over a local copy: a click picks a good up, a click on another slot moves it
/// there with <see cref="PriorityCopy.MoveRank"/>, any other click or a right click drops it) and <c>contGoodSpreading</c>, the
/// goods distribution (<c>GoodArrangementPanel</c>: a button per group, a building and slider per entry, a slider move sends
/// <c>0x2001F</c> at once). <c>btConfirm</c> sends the sliders and the priority copy (<see cref="SettingsRules.Confirm"/>)
/// and closes the panel; closing otherwise drops the copy.
/// <para>
/// The original makes a new panel at every opening and deletes it once it has faded out (<c>OpenIngameSettingsPanel</c>
/// S 005eaf00; the constructor S 00620df0 fades it in over 0.2 s, the dialog's close S 0060e390 fades it out over 0.2 s, both
/// linear): every opening starts on <c>defaultTab</c> with no distribution group chosen, the sliders at the player's values and
/// a fresh priority copy (<c>OnXmlLoaded</c> S 00621480). The remake keeps one panel and starts it afresh the same way.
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
    /// The panel's fades, both linear: in over 0.2 s (<c>IngameSettingsPanel::ctor</c> S 00620df0, <c>FadeIn(0.2, false)</c>),
    /// out over 0.2 s (the dialog's close S 0060e390, <c>FadeOut(0.2, false)</c>).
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
    // each pair as the layout makes it (shown, picture, tip, slider value): a new panel's pairs, restored at every opening
    readonly (bool Visible, Texture2D? Picture, string Tip, MouseFilterEnum Filter, float Weight)[] pairLayout =
        new (bool, Texture2D?, string, MouseFilterEnum, float)[SettingsRules.EntryPairs];
    readonly DiplomacyRow[] rows = Enumerable.Range(0, DiplomacyRules.Rows).Select(_ => new DiplomacyRow()).ToArray();
    readonly Color[] uiColours = UiPlayerColours.ImageDefaults.ToArray();
    UiSlider? near, medium, far, defense;
    UiTabs? tabs;
    UiButton? drag;
    Texture2D? notUsed;
    PriorityCopy? copy;
    IReadOnlyList<IArrangementGroupView> groups = Array.Empty<IArrangementGroupView>();
    int picked = -1, selectedGroup = -1;
    Tween? fade;
    bool closing;

    /// <summary>
    /// The panel's open or close fade runs (the original's owned animations, <c>Object +0x13c</c>).
    /// </summary>
    public bool Fading => fade is { } f && f.IsValid() && f.IsRunning();

    /// <summary>
    /// The members of a diplomacy row <c>player&lt;i&gt;</c> that <c>MilitaryPanel::LoadFromXml</c> S 00641d00 binds, each found
    /// by name in the row (<c>lbName</c> and <c>lbState</c> only when they are labels).
    /// </summary>
    sealed class DiplomacyRow
    {
        public Control? ShapeAlly, ShapeEnemy, Avatar;
        public UiNode? Name, State, Empty;
    }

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
    /// <param name="iconConfig">the document <c>iconconfig.xml</c>, for the UI's player colours (<see cref="UiPlayerColours"/>)</param>
    public IngameSettingsPanel(UiBuilder ui, XDocument? layout, ISimHost host, int local, Func<IGameCommand, bool> submit, GoodIcons goods,
                               BuildingIcons buildings, CurrentMatch match, IntentEmitter intents, XDocument? iconConfig)
    {
        this.ui = ui;
        this.host = host;
        this.local = local;
        this.submit = submit;
        this.goods = goods;
        this.buildings = buildings;
        this.match = match;
        this.intents = intents;
        uiColours = UiPlayerColours.Read(iconConfig);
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

    /// <summary>
    /// The panel is shown and not fading out.
    /// </summary>
    public bool IsOpen => Visible && !closing;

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
        // OnXmlLoaded S 00621480: the MilitaryPanel is attached to tab0 and loads contSettings, the GoodArrangementPanel loads
        // contGoodSpreading on tab1 ([known] disassembly 0062169e-0062172d: the "tab1" FindObjectByName result kept at
        // [ESP+0x5c] is the GoodArrangementPanel's parent)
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
            if (pairs[i] is { } pair)
                pairLayout[i] = (pair.Visible, pair.GetNodeOrNull<TextureRect>("Shape")?.Texture, pair.TooltipText, pair.MouseFilter,
                    weights[i]?.Value ?? 0f);
        }
        // MilitaryPanel::LoadFromXml S 00641d00: per row player0..5 its lbEmpty, lbName, lbState (labels), shapeEnemy,
        // shapeAlly and avatar
        for (int i = 0; i < rows.Length; i++)
        {
            if (Find<Control>($"player{i}") is not { } row) continue;
            Control? Member(string name) => row.FindChild(name, true, false) as Control;
            rows[i].Empty = Member("lbEmpty") as UiNode;
            rows[i].Name = Member("lbName") as UiNode;
            rows[i].State = Member("lbState") as UiNode;
            rows[i].ShapeEnemy = Member("shapeEnemy");
            rows[i].ShapeAlly = Member("shapeAlly");
            rows[i].Avatar = Member("avatar");
        }
    }

    T? Find<T>(string name) where T : class => FindChild(name, true, false) as T;

    IEnumerable<T> FindAll<T>(string name) where T : class => FindChildren(name, "", true, false).OfType<T>();

    // the local player's view, null while the player table has none for it
    IPlayerView? Me => PlayerTable.IsSlot(local) ? host.World.View<IPlayersView>()?.PlayerOf(local) : null;

    // the local player's transport priorities and goods distribution
    IPlayerSettingsView? Settings => host.World.View<IPlayerSettingsView>();

    /// <summary>
    /// Opens the panel as a new one (fade in): the sliders take the local player's values, a fresh priority copy is taken, the
    /// distribution groups are read with none chosen, the diplomacy rows are filled, and the layout's <c>defaultTab</c> is
    /// shown, or <paramref name="tab"/> when it is 0 or more (the remake's intent). An open panel only changes to that tab.
    /// </summary>
    public void Open(int tab = -1)
    {
        if (Me is not { } me) return;
        if (IsOpen)
        {
            if (tabs is not null && tab >= 0 && tab < tabs.Pages.Count) tabs.Select(tab, notify: false);
            return;
        }
        // OnXmlLoaded S 00621480: SetValue of the four sliders (notifying; nothing observes them), RefreshGoodSlots, the drag
        // slot hidden
        near?.SetValue(me.Military.NearFactor, notify: true);
        medium?.SetValue(me.Military.MediumFactor, notify: true);
        far?.SetValue(me.Military.FarFactor, notify: true);
        defense?.SetValue(me.Military.DefenseFactor, notify: true);
        CancelDrag(silent: true);
        LoadCopy();
        selectedGroup = -1;
        LoadGroups();
        // a new panel's tab control shows its page at once (TabControl::LoadFromXml S 004bad00 with the fade time 0)
        tabs?.Select(tab >= 0 && tab < tabs.Pages.Count ? tab : tabs.DefaultTab, notify: false, fade: false);
        UpdateDiplomacy();
        fade?.Kill();
        closing = false;
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        fade = CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        fade.TweenProperty(this, "modulate:a", 1f, FadeSeconds);
    }

    /// <summary>
    /// Closes the panel (S 0060e390: a linear fade out over 0.2 s, then hidden); the priority copy is dropped.
    /// </summary>
    public void Close()
    {
        CancelDrag(silent: true);
        if (!Visible) return;
        closing = true;
        fade?.Kill();
        fade = CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        fade.TweenProperty(this, "modulate:a", 0f, FadeSeconds);
        fade.Finished += () =>
        {
            Visible = false;
            closing = false;
        };
    }

    /// <summary>
    /// <c>btSettings</c> and the key L (<c>OpenIngameSettingsPanel</c> S 005eaf00): closes a panel that is there (also one
    /// fading out), else opens a new one.
    /// </summary>
    public void Toggle(int tab = -1)
    {
        if (Visible && tab < 0) Close();
        else Open(tab);
    }

    void LoadCopy()
    {
        copy = PriorityCopy.Of(Settings?.PrioritiesOf(local) ?? Array.Empty<(int, int)>());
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

    GoodDef? GoodOf(int id) => host.World.Registry is { } r && r.TryGetById(BaseKinds.Good, id, out var e) ? e.Definition as GoodDef : null;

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
    /// <c>CancelSlotDrag</c> S 00620c90 (its only caller the right click, <c>OnMouseButton1Down</c> S 00620d60): [known] the sound
    /// <c>uiCancel</c> whenever a slot was picked (<c>+0x28 != −1</c>), the drag widget hidden, <c>+0x28</c> and <c>+0x2c</c> reset to
    /// −1; it has no silent variant. <paramref name="silent"/> stands for the panel's other reset paths, which do not go
    /// through S 00620c90 and play nothing.
    /// </summary>
    void CancelDrag(bool silent)
    {
        if (!silent && picked >= 0) Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Cancel);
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

    /// <summary>
    /// <c>GoodArrangementPanel::RefreshWaregroupButtons</c> S 006410e0: a button per group with more than one unlocked entry,
    /// the rest hidden (their good id 0); then, as <c>GoodArrangementPanel::LoadFromXml</c> S 006415f0 ends (00641a1e-00641a3c),
    /// <c>HandleWaregroupClick</c> S 00641570 with the first button: the first group is chosen and shown at once. The remake keeps
    /// one panel, so the pairs first go back to the layout's state of a new panel (<c>OpenIngameSettingsPanel</c> S 005eaf00 makes
    /// a new one at every opening).
    /// </summary>
    void LoadGroups()
    {
        if (host.World.Registry is not { } registry || Settings is not { } settings) return;
        groups = SettingsRules.Groups(settings.ArrangementOf(local), registry);
        for (int i = 0; i < groupButtons.Length; i++)
        {
            if (groupButtons[i] is not { } b) continue;
            b.Visible = i < groups.Count;
            b.Marked = i == selectedGroup;
            if (i >= groups.Count) continue;
            var good = registry.TryGetById(BaseKinds.Good, groups[i].GroupId, out var g) ? g : null;
            var name = (good?.Definition as GoodDef)?.Name;
            b.Set(new GoodSlot(good), false, name is null ? null : ui.Picture(goods.Of(name)), name);
        }
        for (int i = 0; i < pairs.Length; i++)
        {
            if (pairs[i] is not { } pair) continue;
            var l = pairLayout[i];
            pair.Visible = l.Visible;
            if (pair.GetNodeOrNull<TextureRect>("Shape") is { } shape) shape.Texture = l.Picture;
            pair.TooltipText = l.Tip;
            pair.MouseFilter = l.Filter;
            weights[i]?.SetValue(l.Weight, notify: false);
        }
        SelectGroup(0);
    }

    /// <summary>
    /// <c>HandleWaregroupClick</c> S 00641570: the button marked, the others not, and the distribution of its good shown
    /// (<c>ShowGoodDistribution</c> S 006413c0 with the button's good id <c>+0x28</c>, 0 for a hidden button).
    /// </summary>
    public void SelectGroup(int index)
    {
        if (index < 0 || index >= groupButtons.Length) return;
        selectedGroup = index;
        for (int i = 0; i < groupButtons.Length; i++)
            if (groupButtons[i] is { } b) b.Marked = i == index;
        FillPairs(SelectedGood);
    }

    // the marked button's good id (GetSelectedGoodId): −1 when none is marked, 0 for a hidden button
    int SelectedGood => selectedGroup < 0 ? -1 : selectedGroup < groups.Count ? groups[selectedGroup].GroupId : 0;

    // the local player's first group of a good (the searches of S 006413c0 and S 006412f0 over all its groups)
    IArrangementGroupView? GroupOf(int good) => good < 0 || Settings is not { } settings ? null : settings.ArrangementOf(local).FirstOrDefault(g => g.GroupId == good);

    /// <summary>
    /// <c>ShowGoodDistribution</c> S 006413c0: the player's first group of the good (none: the pairs stay as they are), up to six
    /// unlocked entries of it, each the building's icon of the local tribe and its name as the tip, the slider set to the
    /// entry's weight without notifying and given the entry's index; the pairs after them hidden.
    /// </summary>
    void FillPairs(int good)
    {
        if (GroupOf(good) is not { } group || host.World.Registry is not { } registry) return;
        var entries = SettingsRules.Unlocked(group, registry).ToList();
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
            weights[i]?.SetValue(entry.Weight, notify: false);
        }
    }

    // GoodArrangementPanel::OnSliderValueChanged S 006412f0: nothing without a marked button or a group of its good
    void WeightChanged(int pair, float value)
    {
        if (GroupOf(SelectedGood) is not { } group) return;
        submit(SettingsRules.Weight(group, pairEntry[pair], value));
    }

    /// <summary>
    /// <c>MilitaryPanel::UpdatePlayerRow</c> S 00641ab0 for the six rows (<c>MilitaryPanel::Update</c> S 00641a60, every frame):
    /// a row whose player <see cref="DiplomacyRules.Shows"/> shows the ally or the enemy shape, the name in the player's UI
    /// colour, the relation text in its colour and the avatar, with <c>lbEmpty</c> hidden; any other row shows only
    /// <c>lbEmpty</c>.
    /// </summary>
    void UpdateDiplomacy()
    {
        var w = host.World;
        if (!PlayerTable.IsSlot(local) || w.View<IPlayersView>() is not { } table) return;
        var me = table.PlayerOf(local);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var p = table.PlayerOf(i);
            if (!DiplomacyRules.Shows(p, me, w.Setup.MapType))
            {
                Show(row.Empty, true);
                Show(row.ShapeAlly, false);
                Show(row.ShapeEnemy, false);
                Show(row.Name, false);
                Show(row.State, false);
                Show(row.Avatar, false);
                continue;
            }
            bool enemy = DiplomacyRules.IsEnemy(p, me);
            Show(row.ShapeEnemy, enemy);
            Show(row.ShapeAlly, !enemy);
            if (row.Name?.Label is { } name)
            {
                var (text, isKey) = DiplomacyRules.DisplayName(p, local, w.Setup.MapType, w.Setup.Network);
                // the name is set untranslated (Text::SetText(…, false)); a key is translated first (Player_GetDisplayName)
                name.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
                name.Text = isKey ? TranslationServer.Translate(text).ToString() : text;
                var c = p.ColorIndex is >= 0 and < 8 ? uiColours[p.ColorIndex] : Colors.White;
                name.SelfModulate = new Color(c.R, c.G, c.B, name.SelfModulate.A);
            }
            if (row.State?.Label is { } state)
            {
                state.Text = enemy ? DiplomacyRules.EnemyText : DiplomacyRules.FriendlyText;
                var c = enemy ? DiplomacyRules.EnemyColour : DiplomacyRules.FriendlyColour;
                state.SelfModulate = new Color(c.R, c.G, c.B, state.SelfModulate.A);
            }
            // [TODO] S 0060eac0: Avatar::SetupForPlayer chooses the row's 3D in-game avatar (a computer's or an offline
            // game's: its tribe's name and level + 1, SetNameFromTribe S 0060e9a0; a campaign's: the player's name; a network
            // player's: slot_<n>) and the widget renders it (t_avatar: dist 18, offset 0 50, elevation 5, clipping); the remake
            // has no in-game avatar renderer, so the widget is shown empty
            Show(row.Avatar, true);
            Show(row.Empty, false);
            Show(row.Name, true);
            Show(row.State, true);
        }
    }

    static void Show(Control? c, bool visible)
    {
        if (c is not null && c.Visible != visible) c.Visible = visible;
    }

    void FollowCursor()
    {
        if (drag?.GetParent() is Control parent) drag.Position = parent.GetLocalMousePosition() - drag.Size / 2;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (picked >= 0) FollowCursor();
        UpdateDiplomacy();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } mb) return;
        if (mb.ButtonIndex == MouseButton.Right)
        {
            // [known] OnMouseButton1Down S 00620d60: a right click drops a picked-up good back (CancelSlotDrag S 00620c90, handled);
            // with nothing picked up nMenu::Dialog::OnMouseButton1Down S 0060e440: while the panel has an animation (the open or
            // close fade; the owned-animation count +0x13c) it does not close and returns 0, so the click goes on unhandled;
            // else Close (vtbl+0x8c = S 0060e390) and handled
            // [TODO] S 0060e440: the leftover debug dump of the widget tree to C:\test.txt (vtbl+0x3c) is not reproduced
            if (picked >= 0)
            {
                AcceptEvent();
                CancelDrag(silent: false);
            }
            else if (!Fading)
            {
                AcceptEvent();
                Close();
            }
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
            // closeButton's hotkey 27 clicks it (HandleHotkey S 0049ffc0): uiClick0 first
            Sadk.Presentation.Audio.UiSounds.HotkeyClick(Find<UiButton>("closeButton"));
            Close();
            return;
        }
        if (e.IsActionPressed(SettingsAction))
        {
            GetViewport().SetInputAsHandled();
            if (!match.TakesKey(SettingsAction)) return;
            // btSettings' hotkey l clicks it while it is shown and enabled
            match.Hud?.HotkeyClick("btSettings");
            intents.Emit(SettingsAction);
        }
    }

    /// <summary>
    /// <c>btSettings</c> of <c>menuingame.xml</c> (template <c>roundingamebutton</c>, its gear icon) at the right edge of the
    /// selection picture; it emits <c>core.game.settings</c>. [known] <c>Game::SetupHud</c> S 005ed700 (005ee27d-005ee322)
    /// creates <c>selectionPicture</c> under the HUD, <c>selectionBorder</c> under <c>selectionPicture</c>, and <c>btBack</c>,
    /// <c>btForward</c>, <c>btSettings</c> and <c>btStatistics</c> under <c>selectionBorder</c>; here the button's parent is a holder
    /// of <c>selectionBorder</c>'s rectangle (its deployment <c>anchor="center"</c>, the whole parent) in one of
    /// <c>selectionPicture</c>'s (244 × 244 at the bottom left). The holders only place; the pictures themselves are not drawn
    /// by this.
    /// </summary>
    public static Control? HudButton(UiBuilder ui, XDocument? game, Control parent, IntentEmitter intents)
    {
        if (game?.Root is not { } root || root.Element("btSettings") is not { } bt || root.Element("selectionPicture") is not { } pictureGroup
            || root.Element("selectionBorder") is not { } borderElement) return null;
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
        var borderRect = ui.Templates.Element(borderElement).Rect(size, ui.Screen);
        var border = new Control
        {
            Name = "SelectionBorderGroup", MouseFilter = MouseFilterEnum.Ignore, Position = borderRect.Position, Size = borderRect.Size,
        };
        holder.AddChild(border);
        var button = (UiButton)ui.Build(ui.Templates.Element(bt), border, borderRect.Size, "roundingamebutton");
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
        GD.Print($"core.game.settings: {(s.IsOpen ? $"open, tab {s.Tab}" : "closed")}");
    }

    [Handler("core.game.settings.move")]
    void Move(MoveParams p)
    {
        if (match.Settings is not { } s || !s.IsOpen) return;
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
