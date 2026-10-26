using Core.Game.Sacrifices;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Intents;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// How a sacrifice button looks (<c>SacrificeButton::SetSacrifice</c> S 0062f4e0, read from the disassembly; the decompile
/// garbles the flags): the definition and its name (the tooltip, a text key, and the icon's key), whether the button is enabled,
/// whether the question mark shows, and the fans.
/// <list type="bullet">
/// <item><description>Enabled (disassembly 0062f756..0062f7b6) when the button cannot take the focus, else when the sacrifice
/// can be ordered (<c>CheckCanOrder</c> = 0), else when its research can start (<c>GetResearchState</c> = 0), else, when the
/// definition's dependency list (<c>SacrificeProperty +0x8c</c>, S 005565a0) is not empty, as
/// <c>SacrificeDependencies::IsSet</c> answers, else when it is cooling down. [TODO] S 0062f4e0: the dependency branch is not
/// built (the remake's <c>SacrificeDef</c> has no dependency list and the views no <c>SacrificeDependencies</c>; the shipped
/// definitions have none, so they take the cool-down branch).</description></item>
/// <item><description>The question mark when it needs research, is not researched and its research does not run here.</description></item>
/// <item><description>The research fan with the research's progress while its research runs at this building; else the fan
/// with the cool-down's progress (<see cref="Cooldown"/>) while it cools down and the button and every ancestor are enabled
/// (<c>this->enabled</c> after <c>SetEnabled</c>, <c>IsFlagE4SetInHierarchy</c> S 0042e330 on the parent); else, while the
/// site's sacrifice runs, the fan with the running sacrifice's progress (<see cref="Running"/>), reversed.
/// <see cref="Fan"/> / <see cref="FanReverse"/> are that choice for a button whose ancestors are enabled; the button decides
/// with its own hierarchy (<see cref="UiSacrificeButton.Set"/>).</description></item>
/// </list>
/// </summary>
public sealed record SacrificeButtonLook(RegistryEntry Definition, string Name, bool Enabled, bool QuestionMark, float? ResearchFan, float? Fan,
    bool FanReverse)
{
    /// <summary>
    /// The cool-down's progress while the sacrifice cools down (<c>SacrificeRegenerations_GetProgress</c>), else null.
    /// </summary>
    public float? Cooldown { get; init; }

    /// <summary>
    /// The progress of the site's running sacrifice while the site's state is 1, else null.
    /// </summary>
    public float? Running { get; init; }

    /// <summary>
    /// The second fan for a button whose own and ancestors' enabled state is <paramref name="enabledInHierarchy"/> (S 0062f4e0):
    /// none while the research fan shows; the cool-down when enabled; else the running sacrifice, reversed.
    /// </summary>
    public (float? Progress, bool Reverse) FanFor(bool enabledInHierarchy)
    {
        if (ResearchFan is not null) return (null, false);
        if (Cooldown is { } c && enabledInHierarchy) return (c, false);
        if (Running is { } r) return (r, true);
        return (null, false);
    }
}

/// <summary>
/// What the sacrifice boxes show (ingame-ui.md §3.6): the select box's two rows of offers (<c>InfoBoxSacrificeSelect::Update</c>
/// S 00637340), the running box's sacrifice, its cost goods, the headline, the time and the progress
/// (<c>InfoBoxSacrificeRunning::Update</c> S 00636d80).
/// </summary>
public sealed record SacrificeBoxContent
{
    /// <summary>
    /// The select box's row 0 (<c>cont0</c>, <c>!AVAILABLE</c>): the offers without research, at most 8.
    /// </summary>
    public IReadOnlyList<SacrificeButtonLook> Row0 { get; init; } = Array.Empty<SacrificeButtonLook>();

    /// <summary>
    /// The select box's row 1 (<c>cont1</c>, <c>!RESEARCHED</c>): the offers with a research duration above 0, at most 8.
    /// </summary>
    public IReadOnlyList<SacrificeButtonLook> Row1 { get; init; } = Array.Empty<SacrificeButtonLook>();

    /// <summary>
    /// The running box's sacrifice button.
    /// </summary>
    public SacrificeButtonLook? Sacrifice { get; init; }

    /// <summary>
    /// The running box's cost goods (<c>GoodList::SetFromGoodPairs</c> S 0064a720): per cost entry its good, the units of that
    /// good in the input and output stocks (S 006497e0) and the cost's amount as the maximum.
    /// </summary>
    public IReadOnlyList<GoodSlot> Costs { get; init; } = Array.Empty<GoodSlot>();

    /// <summary>
    /// The cost buttons' texts are emptied (the sacrifice runs, S 00636e9a).
    /// </summary>
    public bool BlankCounts { get; init; }

    /// <summary>
    /// The headline written this frame (a text key), null when the box leaves it.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// The time label's text, null while it is hidden.
    /// </summary>
    public string? Time { get; init; }

    /// <summary>
    /// The progress bar's value written this frame, null when the box leaves it.
    /// </summary>
    public float? Progress { get; init; }
}

/// <summary>
/// The sacrifice boxes' content from the world's views (<see cref="ISacrificesView"/>, <see cref="IBuildingView"/>).
/// </summary>
public static class InfoBoxSacrifice
{
    /// <summary>
    /// Buttons per row of the select box (<c>sacrifice_&lt;row&gt;_0..7</c>, S 00637340).
    /// </summary>
    public const int PerRow = 8;

    /// <summary>
    /// The running box's cost buttons (<c>InitWithItemCount(3, contGoods)</c>, S 006369e0 at 00636cab), all shown: the costs on
    /// the first ones, the rest drawn empty.
    /// </summary>
    public const int RunningCostButtons = 3;

    /// <summary>
    /// The largest remaining time the running box writes as <c>m:ss</c> (S 0063702a: <c>0x186a0</c> ticks); beyond it <c>-</c>
    /// and a full bar.
    /// </summary>
    public const uint MaxShownTicks = 100000;

    /// <summary>
    /// The box's content for the selected sacrifice building.
    /// </summary>
    public static InfoBoxContent Content(IWorldView world, IBuildingView b, InfoBoxContent content)
    {
        if (world.View<ISacrificesView>() is not { } view || view.BuildingState(b.Id) is not { } state) return content;
        if (content.Kind == SelectionKind.SacrificeSelect)
        {
            // S 00637340: the offers into two rows by research duration, 8 each, the rest dropped
            var row0 = new List<SacrificeButtonLook>();
            var row1 = new List<SacrificeButtonLook>();
            foreach (var def in view.Offers(b.Owner))
            {
                if (def.Definition is not SacrificeDef d) continue;
                var row = d.ResearchDuration > 0 ? row1 : row0;
                if (row.Count < PerRow) row.Add(Look(view, b, def, state.State));
            }
            return content with { Sacrifice = new SacrificeBoxContent { Row0 = row0, Row1 = row1 } };
        }
        if (state.Definition is not { Definition: SacrificeDef sd } entry) return content;
        // S 00636d80: the button, the costs against both stocks, then the headline by the state
        var stock = new Dictionary<RegistryEntry, int>();
        foreach (var (good, n) in b.InputStock.Concat(b.OutputStock)) stock[good] = stock.GetValueOrDefault(good) + n;
        var costs = new List<GoodSlot>();
        foreach (var c in sd.Costs)
            if (c.Good?.Entry is { } good) costs.Add(new GoodSlot(good, Amount: stock.GetValueOrDefault(good), Max: c.Amount));
        var box = new SacrificeBoxContent { Sacrifice = Look(view, b, entry, state.State), Costs = costs, BlankCounts = state.State == 1 };
        if (view.CheckCanStart(b.Id) == 0) box = box with { Title = "!SACRIFICE READY" };
        else if (state.State == 1)
        {
            var running = view.RunningOf(b.Owner).FirstOrDefault(r => r.Building == b.Id);
            var (time, progress) = TimeOf(running is null ? 0u : unchecked((uint)running.RemainingTicks), sd.Duration);
            box = box with { Title = "!SACRIFICE", Time = time, Progress = progress };
        }
        else if (state.State == 3) box = box with { Title = "!PREPARING SACRIFICE" };
        return content with { Sacrifice = box };
    }

    /// <summary>
    /// The running box's time and bar (S 006370bf): up to <see cref="MaxShownTicks"/> remaining ticks, the seconds are
    /// <c>(float)(remaining / 10.0)</c> truncated and written <c>"%u:%02u"</c>, the bar <c>(duration − remaining) / duration</c>;
    /// beyond, <c>-</c> and 1.
    /// </summary>
    public static (string Time, float Progress) TimeOf(uint remaining, int duration)
    {
        if (remaining > MaxShownTicks) return ("-", 1f);
        int seconds = (int)(float)(remaining / 10.0);
        var time = $"{(uint)(seconds / 60)}:{(uint)(seconds % 60):00}";
        int elapsed = unchecked(duration - (int)remaining);
        double e = elapsed < 0 ? elapsed + 4294967296.0 : elapsed;
        return (time, duration == 0 ? 1f : (float)(e / duration));
    }

    /// <summary>
    /// <c>SacrificeButton::SetSacrifice</c> S 0062f4e0 for a definition at the building (<see cref="SacrificeButtonLook"/>).
    /// </summary>
    public static SacrificeButtonLook Look(ISacrificesView view, IBuildingView b, RegistryEntry def, int siteState)
    {
        var d = (SacrificeDef)def.Definition;
        int owner = b.Owner;
        var research = view.ResearchOf(owner);
        bool researchHere = research is { } r && r.Building == b.Id;
        bool canStartResearch = view.ResearchState(b.Id, def) == 0;
        bool canOrder = view.CheckCanOrder(b.Id, def) == 0;
        bool needsResearch = d.ResearchDuration > 0;
        bool researched = view.IsResearched(owner, def);
        bool researchingThis = researchHere && research!.Value.Definition == def;
        float? cooldown = null;
        foreach (var (cd, progress) in view.CooldownsOf(owner))
            if (cd == def) cooldown = progress;
        bool enabled = canOrder || canStartResearch || cooldown is not null;
        float? researchFan = researchingThis ? research!.Value.Progress : null;
        float? runningProgress = siteState == 1 && view.RunningOf(owner).FirstOrDefault(s => s.Building == b.Id) is { } running ? running.Progress : null;
        var look = new SacrificeButtonLook(def, d.Name, enabled, needsResearch && !researched && !researchingThis, researchFan, null, false)
        {
            Cooldown = cooldown,
            Running = runningProgress,
        };
        var (fan, reverse) = look.FanFor(enabled);
        return look with { Fan = fan, FanReverse = reverse };
    }
}

// the sacrifice boxes' members
public sealed partial class InfoBoxView
{
    /// <summary>
    /// The members of the sacrifice boxes: the select box's are all created by the layout (<c>controltype</c>; its constructor
    /// S 00637258 makes none, the buttons are bound by name, S 006375f0); the running box's constructor S 006369e0 makes
    /// <c>contSacrifice</c>, <c>sacrifice</c>, <c>arrow</c> (under <c>contSacrifice</c>), <c>contGoods</c>, <c>goods</c>,
    /// <c>contDesc</c>, <c>descLong</c> (under <c>contDesc</c>), <c>time</c> and <c>progress</c> (under <c>time</c>) [known,
    /// disassembly of S 006369e0]: <c>sacrifice</c> through its vtbl+8 (<c>SacrificeButton::Create</c> S 0062f8e0) under
    /// <c>contSacrifice</c> (00636c36); <c>goods</c> through vtbl+0x84 (<c>GoodList::InitWithItemCount</c> S 0064ab20, 3 items)
    /// under <c>contGoods</c> (00636cad); <c>time</c> on the box (00636d2a); <c>progress</c> through the ProgressBar's vtbl+8
    /// (<c>ProgressBar::InitAndAttachToParent</c> S 004bd220) with the parent <c>time</c> (00636d2f..00636d38), so its deployment
    /// is relative to the time label.
    /// </summary>
    static IReadOnlyList<BoxMember>? SacrificeMembers(int kind) => kind switch
    {
        SelectionKind.SacrificeSelect => new BoxMember[]
        {
            new("cont0", "picture", null), new("cont1", "picture", null), new("separator0", "picture", null), new("contBuffs", "picture", null),
        },
        SelectionKind.SacrificeRunning => new BoxMember[]
        {
            new("contSacrifice", "picture", null), new("sacrifice", UiSacrificeButton.Kind, "contSacrifice"), new("arrow", "picture", "contSacrifice"),
            new("contGoods", "picture", null), new("goods", GoodListKind, "contGoods", Items: InfoBoxSacrifice.RunningCostButtons), new("contDesc", "picture", null),
            new("descLong", "label", "contDesc"), new("time", "label", null), new("progress", "progressbar", "time"),
        },
        _ => null,
    };

    void RefreshSacrifice(InfoBoxContent content)
    {
        if (content.Kind is not (SelectionKind.SacrificeSelect or SelectionKind.SacrificeRunning) || content.Sacrifice is not { } s) return;
        if (content.Kind == SelectionKind.SacrificeSelect)
        {
            for (int row = 0; row < 2; row++)
            {
                var looks = row == 0 ? s.Row0 : s.Row1;
                var cont = members.GetValueOrDefault($"cont{row}");
                for (int col = 0; col < InfoBoxSacrifice.PerRow; col++)
                {
                    if (cont?.GetNodeOrNull<UiSacrificeButton>($"sacrifice_{row}_{col}") is not { } button) continue;
                    // S 00637340: a button shows only with a sacrifice
                    button.Visible = col < looks.Count;
                    if (col < looks.Count) SetSacrificeButton(button, looks[col]);
                }
            }
            return;
        }
        if (s.Sacrifice is { } look && members.GetValueOrDefault("sacrifice") is UiSacrificeButton b) SetSacrificeButton(b, look);
        if (members.GetValueOrDefault("goods") is UiGoodList list)
        {
            // the running box's constructor leaves the list's counts on (the layout gives no collapse)
            list.ShowCounts = true;
            // its 3 buttons all shown, the costs on them and the rest drawn empty (GoodList::SetFromGoodPairs into SetEntries
            // S 00649100)
            SetFixedEntries("goods", s.Costs);
            if (s.BlankCounts)
                foreach (var item in list.Items)
                    if (item.Label is { } l) l.Text = "";
        }
        // the running box is one object for the whole game (MenuSelection's box per kind, SetSelectionKind S 00616f40) whose
        // headline only Update S 00636d80 writes, in three cases; otherwise (a spent site, state 0) it keeps the text written last,
        // in any earlier showing, at first the layout's (Show S 00631a50, UpdateDescription S 00636950 and UpdateHelpText
        // S 006316e0 leave it); the remake builds the box anew on each showing, so the text written last is kept here
        if (s.Title is { } title) runningHeadline = title;
        if (runningHeadline is { } kept && headlineLabel is not null && headlineLabel.Text != kept)
        {
            headlineLabel.Text = kept;
            Headline = kept;
        }
        if (members.GetValueOrDefault("time") is UiNode time)
        {
            time.Visible = s.Time is not null;
            if (s.Time is { } t && time.Label is { } tl) tl.Text = t;
        }
        if (members.GetValueOrDefault("progress") is UiProgress bar)
        {
            // the bar starts at the constructor's value 0 (nUi::ProgressBar::ctor S 004bd280, +0x760) and is written only while
            // the sacrifice runs
            if (!bar.HasMeta(ProgressStartedMeta))
            {
                bar.Value = 0f;
                bar.SetMeta(ProgressStartedMeta, true);
            }
            if (s.Progress is { } p) bar.Value = p;
        }
    }

    /// <summary>
    /// The select box's button <c>sacrifice_&lt;row&gt;_&lt;column&gt;</c> clicked, as a left click on it does when it shows and is
    /// enabled; false when it does not.
    /// </summary>
    public bool ClickSacrifice(int row, int column)
    {
        if (membersKind != SelectionKind.SacrificeSelect
            || members.GetValueOrDefault($"cont{row}")?.GetNodeOrNull<UiSacrificeButton>($"sacrifice_{row}_{column}") is not { Visible: true, Disabled: false, Look: { } look })
            return false;
        Selection?.SacrificeButtonClicked(look.Definition);
        return true;
    }

    const string ProgressStartedMeta = "sacrifice_progress";

    // the running box's headline written last (null: the layout's text still stands)
    string? runningHeadline;

    void SetSacrificeButton(UiSacrificeButton button, SacrificeButtonLook look)
    {
        button.Set(look, Picture(goods.OfSacrifice(look.Name)));
        if (ui is { } builder) button.TipMaker ??= def => new SacrificeTip(builder, def, good => Picture(goods.Of(good.Name)));
        if (button.Wired) return;
        button.Wired = true;
        button.Pressed += () =>
        {
            if (button.Look is { } l) Selection?.SacrificeButtonClicked(l.Definition);
        };
    }
}

// the sacrifice actions (21, 22, 23), the sacrifice buttons and the boxes' refresh
public sealed partial class MenuSelection
{
    /// <summary>
    /// Action 22 on a sacrifice that targets other players (<c>sf_setTarget</c> not <c>Target_Owner</c>): the target chooser
    /// opens (<c>SacrificeTargetPanel::ShowTargetChoice</c>, ingame-ui.md §3.8.9) for the building and the ordered definition.
    /// </summary>
    public event Action<EntityId, RegistryEntry>? SacrificeTargetRequested;

    /// <summary>
    /// <c>ActionButton::RefreshAvailability</c> S 00623da0 for the sacrifice actions (game-commands.md §5.1): 21 while the owner's
    /// research runs (S 005611b0; code 1 otherwise), 22 when <c>CheckCanStart</c> is 0 (its code otherwise), 23 when
    /// <c>GetAbortOrCancelBlockReason</c> is 0 (its code otherwise).
    /// </summary>
    (bool Available, int Code)? SacrificeAvailability(int action)
    {
        if (action is not (GameActions.SacrificeAbortResearch or GameActions.SacrificeStart or GameActions.SacrificeAbortSacrifice)) return null;
        var w = world();
        if (w.View<ISacrificesView>() is not { } view || !w.TryGet<IBuildingView>(Target.Id, out var b)) return (false, -1);
        switch (action)
        {
            case GameActions.SacrificeAbortResearch:
                return view.ResearchOf(b.Owner) is not null ? (true, 0) : (false, 1);
            case GameActions.SacrificeStart:
            {
                int code = view.CheckCanStart(b.Id);
                // the target chooser (Hud.SacrificeTargetPanel, ShowTargetChoice S 00627210) handles SacrificeTargetRequested in a
                // match; without a handler a sacrifice aimed at other players cannot be started from the button
                if (code == 0 && SacrificeTargetRequested is null
                    && view.BuildingState(b.Id) is { Definition.Definition: SacrificeDef { Target: not SacrificeTarget.Owner } })
                    return (false, 0);
                return (code == 0, code);
            }
            default:
            {
                int code = view.AbortOrCancelBlockReason(b.Id);
                return (code == 0, code);
            }
        }
    }

    /// <summary>
    /// <c>ActionButton::ExecuteAction</c> S 00623730 for the sacrifice actions: 21 <c>0x20028</c>, 23 <c>0x20025</c>, 22 the target
    /// chooser for a definition whose target (<c>SacrificeProperty+0x7c</c>) is not 0, else <c>0x20026</c> with the owner's index.
    /// </summary>
    void ExecuteSacrifice(int action)
    {
        long id = Target.Id.Value;
        switch (action)
        {
            case GameActions.SacrificeAbortResearch:
                Send(new AbortSacrificeResearch(id));
                break;
            case GameActions.SacrificeAbortSacrifice:
                Send(new AbortSacrifice(id));
                break;
            case GameActions.SacrificeStart:
            {
                var w = world();
                if (!w.TryGet<IBuildingView>(Target.Id, out var b) || w.View<ISacrificesView>()?.BuildingState(Target.Id) is not { Definition: { } def }) return;
                if (def.Definition is SacrificeDef { Target: not SacrificeTarget.Owner }) SacrificeTargetRequested?.Invoke(Target.Id, def);
                else Send(new StartOrderedSacrifice(id, b.Owner));
                break;
            }
        }
    }

    /// <summary>
    /// The target chooser's choice (<c>SacrificeTargetPanel::OnChildClicked</c> S 00626c20): <c>0x20026</c> for the building and the
    /// chosen player.
    /// </summary>
    public void StartSacrificeAgainst(EntityId building, int player) => Send(new StartOrderedSacrifice(building.Value, player));

    /// <summary>
    /// A sacrifice button of the selected site clicked (<c>SacrificeButton::OnClicked</c> S 0062f390): <c>0x20024</c> when the
    /// sacrifice can be ordered (<c>CheckCanOrder</c> = 0), else <c>0x20027</c> when its research can start
    /// (<c>GetResearchState</c> = 0), else nothing.
    /// </summary>
    public void SacrificeButtonClicked(RegistryEntry def)
    {
        if (Target.Kind != GameSelection.Building || world().View<ISacrificesView>() is not { } view) return;
        if (view.CheckCanOrder(Target.Id, def) == 0) Send(new OrderSacrifice(Target.Id.Value, def.Id));
        else if (view.ResearchState(Target.Id, def) == 0) Send(new StartSacrificeResearch(Target.Id.Value, def.Id));
    }

    /// <summary>
    /// The sacrifice boxes' per-frame test (S 00637340, S 00636d80): when the site's state no longer fits the box (an order made
    /// the select box's site busy, a finished sacrifice made the running box's site ready), <c>ResetAndRefresh</c> S 00617db0
    /// closes the confirmation and the action panel and sets the kind of the game's selection again, without opening the panel.
    /// </summary>
    void RefreshSacrificeKind()
    {
        if (Kind is not (SelectionKind.SacrificeSelect or SelectionKind.SacrificeRunning) || Target.Kind != GameSelection.Building) return;
        int kind = SelectionRules.Compute(world(), Local, Target);
        if (kind == Kind) return;
        PendingConfirmation = 0;
        PanelClosed?.Invoke();
        SetKind(kind, refreshPanel: false);
    }
}

/// <summary>
/// The sacrifice boxes' intent for tests and unattended runs: <c>core.game.sacrifice {row, column}</c> clicks the select box's
/// button <c>sacrifice_&lt;row&gt;_&lt;column&gt;</c> (row 0 the offers without research, row 1 those with).
/// <code><![CDATA[
/// printf '20 core.game.select?x=43&y=56\n25 core.game.sacrifice?row=0&column=0\n' > sacrifice.txt
/// "--emit=core.game.match?map=MP_2P_fata_morgana&place=sacrificeOlympicFlame@43,56;core.game.uiscript?file=sacrifice.txt"
/// ]]></code>
/// </summary>
public sealed class SacrificeHandlers
{
    readonly CurrentMatch match;

    public SacrificeHandlers(CurrentMatch match) => this.match = match;

    [Handler("core.game.sacrifice")]
    void Click(SacrificeButtonParams p)
    {
        bool clicked = match.Build?.Box?.ClickSacrifice(p.Row, p.Column) ?? false;
        GD.Print($"core.game.sacrifice: row {p.Row}, column {p.Column}: {(clicked ? "clicked" : "no such button")}");
    }
}

/// <summary>
/// A sacrifice button of the select box: its row (0, 1) and column (0..7).
/// </summary>
public sealed record SacrificeButtonParams(int Row = 0, int Column = 0);
