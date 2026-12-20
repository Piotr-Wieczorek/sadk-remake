using Sadk.Engine.Intents;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// <c>goodInfoPanel</c> under the HUD root, top right (<c>Game::SetupHud</c> S 005ed700 and <c>Game::LoadFromXml</c>
/// S 005ecaf0; ingame-ui.md §3.4): the goods bar (<see cref="GoodsBar"/>) at its layout place.
/// </summary>
public sealed class GoodsBarWidget : IHudWidget, IGoodsBarHud
{
    public const string ElementName = "goodInfoPanel";

    /// <summary>
    /// The goods bar.
    /// </summary>
    public GoodsBar? Bar { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var c = hud.Match;
        var panel = hud.Top("picture");
        Bar = new GoodsBar(hud.Ui, panel, hud.Element, GoodSets.Read(c.Render.Document(GoodSets.File)), c.Icons.SmallGoods, c.Host, c.Local, c.Players);
        hud.Offer<IGoodsBarHud>(this);
    }

    // a drop-down of the top bar at its layout place
    internal static HudDropDown DropDown(HudWidgetContext hud, bool checks)
    {
        var e = hud.Element;
        var d = new HudDropDown(hud.Ui, e, checks);
        hud.Frame.AddChild(d);
        hud.Frame.AnchorAt(d, e);
        d.Size = e.Rect(HudFrame.Reference, hud.Ui.Screen).Size;
        d.Build();
        hud.Frame.Keep(e.Name, d);
        return d;
    }
}

/// <summary>
/// <c>cbMessages</c> under the HUD root (<see cref="HudDropDown"/>, <c>Game::LoadFromXml</c> S 005ecaf0): the seven message
/// filters, user values 1..7, all marked; a toggle sets the message list's filter byte of the type whose kind names the entry
/// (<see cref="Messages.MessageKind.FilterEntry"/>; <c>OnFilterButtonToggled</c> S 005f8e80).
/// </summary>
public sealed class MessageFilterWidget : IHudWidget, IMessageFilterHud
{
    public const string ElementName = "cbMessages";

    /// <summary>
    /// The drop-down.
    /// </summary>
    public HudDropDown? DropDown { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var frame = hud.Frame;
        DropDown = GoodsBarWidget.DropDown(hud, checks: true);
        DropDown.Chosen += (i, on) =>
        {
            if (Messages.MessageKinds.TypeOfFilterEntry(i) is int type) frame.Need<IMessagesHud>(ElementName)?.View?.Model.SetFilter(type, on);
        };
        hud.Offer<IMessageFilterHud>(this);
    }
}

/// <summary>
/// <c>cbMenu</c> under the HUD root (<see cref="HudDropDown"/>, <c>Game::LoadFromXml</c> S 005ecaf0), which takes the back
/// button's place, and its panels over the frame: the load and the save panel (<c>menuLoadSave.xml</c>,
/// <see cref="LoadSavePanel"/>) and the requester of <c>!Main Menu</c> and <c>!Quit</c> (<c>menurequester.xml</c>,
/// <see cref="Hud.Requester"/>). Its entries are the in-game menu's registry (<see cref="GameMenu"/>): those offered now, in
/// order, with their texts (an entry's own, else the layout's <c>string&lt;n&gt;</c>); a click emits the entry's intent. It
/// asks again when this machine's part in a network match changes (<see cref="MatchView.HostingChanged"/>: <c>!Load</c> for the
/// host). Offered as the frame's <see cref="IGameMenuHud"/>.
/// </summary>
public sealed class GameMenuWidget : IHudWidget, IGameMenuHud
{
    public const string ElementName = "cbMenu";

    IntentEmitter? intents;
    MatchContext? context;
    Sadk.Engine.Mods.Registry<GameMenuEntry>? registry;
    // the layout's strings string0.. of cbMenu, and the entries offered now
    IReadOnlyList<string> layout = [];
    IReadOnlyList<GameMenuItem> items = [];

    /// <summary>
    /// The drop-down.
    /// </summary>
    public HudDropDown? DropDown { get; private set; }

    /// <summary>
    /// The load panel of <c>!Load</c>.
    /// </summary>
    public LoadSavePanel? LoadPanel { get; private set; }

    /// <summary>
    /// The save panel of <c>!Save</c>.
    /// </summary>
    public LoadSavePanel? SavePanel { get; private set; }

    /// <summary>
    /// The requester of <c>!Main Menu</c> and <c>!Quit</c>.
    /// </summary>
    public Requester? Requester { get; private set; }

    public IReadOnlyList<string> Offered => items.Select(i => i.Name).ToList();

    /// <summary>
    /// The entries as offered now: name, text key, whether they can be chosen, intent.
    /// </summary>
    public IReadOnlyList<GameMenuItem> Items => items;

    /// <summary>
    /// What the entries' conditions read: offline or not, and whether this machine hosts the network match.
    /// </summary>
    public GameMenuState State => context is { } c ? new GameMenuState(c.Host.Local, c.View.HostsNetworkMatch, c) : new GameMenuState(true, false);

    public void Build(HudWidgetContext hud)
    {
        var c = context = hud.Match;
        var ui = hud.Ui;
        var rc = c.Render;
        var intents = this.intents = hud.Intents;
        var match = c.Match;
        DropDown = GoodsBarWidget.DropDown(hud, checks: false);
        layout = DropDown.Entries.ToList();
        registry = c.Registries.Get(GameMenu.Registry);
        Fill(log: false);
        if (!c.Host.Local) c.View.HostingChanged += _ => Refresh();
        DropDown.Chosen += (i, _) => { if (i >= 0 && i < items.Count && items[i].Enabled) intents.Emit(Intent.Parse(items[i].Intent)); };
        // the panels: the load panel (menuLoadSave.xml), the save panel, the requester of Main Menu and Quit (menurequester.xml)
        var loadSaveLayout = rc.Document(LoadSavePanel.LayoutFile);
        var load = LoadPanel = new LoadSavePanel(ui, loadSaveLayout, () => CurrentMatch.SaveFolder);
        var save = SavePanel = new LoadSavePanel(ui, loadSaveLayout, () => CurrentMatch.SaveFolder, LoadSavePanel.SaveMode,
            () => CurrentMatch.DefaultSaveText(match.MapName, DateTime.Now));
        var requester = Requester = new Requester(ui, rc.Document(Hud.Requester.LayoutFile));
        hud.Frame.AddChild(load);
        hud.Frame.AddChild(save);
        hud.Frame.AddChild(requester);
        // the save panel's save: GameFile_Save(0x6e, name) S 005aa260 through the save intent
        save.SaveRequested += name => intents.Emit(Intent.Of(CurrentMatch.SaveAction, ("name", name)));
        var back = c.Params.Back;
        load.LoadRequested += path => intents.Emit(c.Host.Local ? LoadSavePanel.LoadIntent(path, back)
            : Intent.Of(CurrentMatch.LoadIntoMatchAction, ("path", path)));
        requester.Confirmed += type =>
        {
            // ExecuteConfirmed S 006008b0: type 1 quits the program, type 2 returns to the main screen
            if (type == Hud.Requester.ExitToDesktop) intents.Emit("engine.quit", ("code", 0));
            else intents.Emit(c.Back);
        };
        hud.Offer<IGameMenuHud>(this);
    }

    public void Refresh() => Fill(log: true);

    // the entries offered now into the drop-down; with log, each entry that came or went is said (a host change); an entry that
    // goes while its panel shows hides it (!Load's)
    void Fill(bool log)
    {
        if (DropDown is not { } d || registry is null) return;
        var before = items;
        items = GameMenu.Offered(registry, layout, State);
        if (log)
        {
            foreach (var gone in before.Where(b => items.All(i => i.Name != b.Name)))
                Godot.GD.Print($"core.game.match: the match menu no longer offers {gone.Text}");
            foreach (var came in items.Where(i => before.All(b => b.Name != i.Name)))
                Godot.GD.Print($"core.game.match: the match menu offers {came.Text}");
        }
        if (items.All(i => i.Name != GameMenu.Load) && LoadPanel is { Visible: true }) LoadPanel.HideNow();
        d.SetEntries(items.Select(i => i.Text).ToList());
        for (int i = 0; i < items.Count; i++)
            if (!items[i].Enabled) d.Disable(i);
    }
}
