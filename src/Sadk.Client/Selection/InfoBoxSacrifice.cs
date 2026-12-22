using Core.Game.Sacrifices;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Intents;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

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
[ModApi(Since = "0.3")]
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
    /// Why the sacrifice cannot be ordered, when a mod's layer refuses it with a code of its own and names its text
    /// (<see cref="ISacrificesView.RefusalText"/>, <see cref="SacrificeCheck.Order"/>): the text key the order command is refused
    /// with, shown in the button's tooltip after the description [the remake's own: the original's button shows the name
    /// only]; null otherwise.
    /// </summary>
    [ModApi(Since = "0.4")]
    public string? Refusal { get; init; }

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
[ModApi(Since = "0.3")]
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
    /// The content of the select box (<paramref name="select"/>) or the running box for the selected sacrifice building; null
    /// without the sacrifices' view or the building's state.
    /// </summary>
    [ReadsWorld]
    public static SacrificeBoxContent? Content(IWorldView world, IBuildingView b, bool select)
    {
        if (world.View<ISacrificesView>() is not { } view || view.BuildingState(b.Id) is not { } state) return null;
        if (select)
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
            return new SacrificeBoxContent { Row0 = row0, Row1 = row1 };
        }
        if (state.Definition is not { Definition: SacrificeDef sd } entry) return null;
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
        return box;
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
    [ReadsWorld]
    public static SacrificeButtonLook Look(ISacrificesView view, IBuildingView b, RegistryEntry def, int siteState)
    {
        var d = (SacrificeDef)def.Definition;
        int owner = b.Owner;
        var research = view.ResearchOf(owner);
        bool researchHere = research is { } r && r.Building == b.Id;
        bool canStartResearch = view.ResearchState(b.Id, def) == 0;
        int orderCode = view.CheckCanOrder(b.Id, def);
        bool canOrder = orderCode == 0;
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
            Refusal = view.RefusalText(SacrificeCheck.Order, orderCode),
        };
        var (fan, reverse) = look.FanFor(enabled);
        return look with { Fan = fan, FanReverse = reverse };
    }
}

/// <summary>
/// The sacrifice boxes' content (<see cref="SacrificeBoxPart"/>): the site's values (<see cref="SacrificeBoxContent"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SacrificeShown : BoxContent
{
    /// <summary>
    /// The select box (<c>InfoBoxSacrificeSelect</c>), else the running box.
    /// </summary>
    public bool Select { get; init; }

    /// <summary>
    /// The content shown; null when the selection is no sacrifice site.
    /// </summary>
    public SacrificeBoxContent? Content { get; set; }

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        Content = target.Kind == GameSelection.Building && world.TryGet<IBuildingView>(target.Id, out var b) ? InfoBoxSacrifice.Content(world, b, Select) : null;
    }
}

/// <summary>
/// The sacrifice boxes (<c>InfoBoxSacrificeSelect</c>, kind 8, <c>Update</c> S 00637340; <c>InfoBoxSacrificeRunning</c>, kind 9,
/// <c>Update</c> S 00636d80): <see cref="Content"/>.
/// </summary>
public sealed class SacrificeBoxPart : InfoBoxPart<SacrificeShown>
{
    readonly bool select;

    /// <param name="select">the select box, else the running box</param>
    public SacrificeBoxPart(bool select) => this.select = select;

    /// <summary>
    /// The members of the select box: all created by the layout (<c>controltype</c>; its constructor S 00637258 makes none, the
    /// buttons are bound by name, S 006375f0).
    /// </summary>
    public static readonly BoxMember[] SelectMembers =
    {
        new("cont0", "picture", null), new("cont1", "picture", null), new("separator0", "picture", null), new("contBuffs", "picture", null),
    };

    /// <summary>
    /// The members of the running box: its constructor S 006369e0 makes <c>contSacrifice</c>, <c>sacrifice</c>, <c>arrow</c>
    /// (under <c>contSacrifice</c>), <c>contGoods</c>, <c>goods</c>, <c>contDesc</c>, <c>descLong</c> (under <c>contDesc</c>),
    /// <c>time</c> and <c>progress</c> (under <c>time</c>) [known, disassembly of S 006369e0]: <c>sacrifice</c> through its vtbl+8
    /// (<c>SacrificeButton::Create</c> S 0062f8e0) under <c>contSacrifice</c> (00636c36); <c>goods</c> through vtbl+0x84
    /// (<c>GoodList::InitWithItemCount</c> S 0064ab20, 3 items) under <c>contGoods</c> (00636cad); <c>time</c> on the box
    /// (00636d2a); <c>progress</c> through the ProgressBar's vtbl+8 (<c>ProgressBar::InitAndAttachToParent</c> S 004bd220) with the
    /// parent <c>time</c> (00636d2f..00636d38), so its deployment is relative to the time label.
    /// </summary>
    public static readonly BoxMember[] RunningMembers =
    {
        new("contSacrifice", "picture", null), new("sacrifice", UiSacrificeButton.Kind, "contSacrifice"), new("arrow", "picture", "contSacrifice"),
        new("contGoods", "picture", null), new("goods", InfoBoxView.GoodListKind, "contGoods", Items: InfoBoxSacrifice.RunningCostButtons),
        new("contDesc", "picture", null), new("descLong", "label", "contDesc"), new("time", "label", null), new("progress", "progressbar", "time"),
    };

    /// <summary>
    /// The box's content (<see cref="InfoBoxSacrifice.Content"/>), null without a selected sacrifice building.
    /// </summary>
    public SacrificeBoxContent? Content => Shown.Content;

    public override BoxContent NewContent() => new SacrificeShown { Select = select };

    // the running box's headline written last (null: the layout's text still stands)
    sealed class RunningHeadline
    {
        public string? Text;
    }

    const string ProgressStartedMeta = "sacrifice_progress";

    // the running box's refresh writes its sacrifice button only for a sacrifice
    internal override bool ShowsAgain => Content is { } s && (select || s.Sacrifice is not null);

    // the running box's bar starts at 0 again, as a new bar does
    internal override void Reopened()
    {
        if (!select && View?.Member("progress") is UiProgress bar && bar.HasMeta(ProgressStartedMeta)) bar.RemoveMeta(ProgressStartedMeta);
    }

    public override void Refresh()
    {
        // the running box writes its own headline (InfoBoxSacrificeRunning::Update S 00636d80) and keeps it otherwise
        if (select) base.Refresh();
        if (View is not { } view || Content is not { } s) return;
        if (select)
        {
            for (int row = 0; row < 2; row++)
            {
                var looks = row == 0 ? s.Row0 : s.Row1;
                var cont = view.Member($"cont{row}");
                for (int col = 0; col < InfoBoxSacrifice.PerRow; col++)
                {
                    if (cont?.GetNodeOrNull<UiSacrificeButton>($"sacrifice_{row}_{col}") is not { } button) continue;
                    // S 00637340: a button shows only with a sacrifice
                    button.Visible = col < looks.Count;
                    if (col < looks.Count) SetSacrificeButton(view, button, looks[col]);
                }
            }
            return;
        }
        if (s.Sacrifice is { } look && view.Member("sacrifice") is UiSacrificeButton b) SetSacrificeButton(view, b, look);
        if (view.Member("goods") is UiGoodList list)
        {
            // the running box's constructor leaves the list's counts on (the layout gives no collapse)
            list.ShowCounts = true;
            // its 3 buttons all shown, the costs on them and the rest drawn empty (GoodList::SetFromGoodPairs into SetEntries
            // S 00649100)
            view.SetEntries("goods", s.Costs);
            if (s.BlankCounts)
                foreach (var item in list.Items)
                    if (item.Label is { } l) l.Text = "";
        }
        // the running box is one object for the whole game (MenuSelection's box per kind, SetSelectionKind S 00616f40) whose
        // headline only Update S 00636d80 writes, in three cases; otherwise (a spent site, state 0) it keeps the text written last,
        // in any earlier showing, at first the layout's (Show S 00631a50, UpdateDescription S 00636950 and UpdateHelpText
        // S 006316e0 leave it); the remake may build the box anew for a showing, so the view keeps the text written last
        var kept = view.Keep<RunningHeadline>(Box.Name);
        if (s.Title is { } title) kept.Text = title;
        if (kept.Text is { } text) view.SetHeadline(text);
        if (view.Member("time") is UiNode time)
        {
            time.Visible = s.Time is not null;
            if (s.Time is { } t && time.Label is { } tl) tl.Text = t;
        }
        if (view.Member("progress") is UiProgress bar)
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
    /// enabled; false when it does not (or this is the running box).
    /// </summary>
    public bool ClickSacrifice(int row, int column)
    {
        if (!select || View is not { } view
            || view.Member($"cont{row}")?.GetNodeOrNull<UiSacrificeButton>($"sacrifice_{row}_{column}") is not { Visible: true, Disabled: false, Look: { } look })
            return false;
        view.Selection?.SacrificeButtonClicked(look.Definition);
        return true;
    }

    static void SetSacrificeButton(InfoBoxView view, UiSacrificeButton button, SacrificeButtonLook look)
    {
        // the definition's own icon, the original's by name, else its first cost good's (SacrificeIcons)
        button.Set(look, view.Picture(look.Definition.Definition is SacrificeDef def ? SacrificeIcons.Of(def, view.Goods) : view.Goods.OfSacrifice(look.Name)));
        if (view.Builder is { } builder)
            button.TipMaker ??= def => new SacrificeTip(builder, def, good => view.Picture(view.Goods.Of(good.Name)), button.Look?.Refusal);
        if (button.Wired) return;
        button.Wired = true;
        button.Pressed += () =>
        {
            if (button.Look is { } l) view.Selection?.SacrificeButtonClicked(l.Definition);
        };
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
    /// <summary>
    /// The match's build mode, bound by its installer while the match runs.
    /// </summary>
    internal MatchBinding<BuildMode.BuildController> Build { get; } = new();

    [Handler("core.game.sacrifice")]
    void Click(SacrificeButtonParams p)
    {
        bool clicked = Build.Target?.Box.Part is SacrificeBoxPart box && box.ClickSacrifice(p.Row, p.Column);
        GD.Print($"core.game.sacrifice: row {p.Row}, column {p.Column}: {(clicked ? "clicked" : "no such button")}");
    }
}

/// <summary>
/// A sacrifice button of the select box: its row (0, 1) and column (0..7).
/// </summary>
public sealed record SacrificeButtonParams(int Row = 0, int Column = 0);
