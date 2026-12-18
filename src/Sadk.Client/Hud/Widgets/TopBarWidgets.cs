using Sadk.Engine.Intents;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// <c>goodInfoPanel</c> under the HUD root, top right (<c>Game::SetupHud</c> S 005ed700 and <c>Game::LoadFromXml</c>
/// S 005ecaf0; ingame-ui.md §3.4): the goods bar (<see cref="GoodsBar"/>) at its layout place.
/// </summary>
public sealed class GoodsBarWidget : IHudWidget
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
/// filters, user values 1..7, all marked; a toggle sets the message list's filter byte of that type
/// (<c>OnFilterButtonToggled</c> S 005f8e80).
/// </summary>
public sealed class MessageFilterWidget : IHudWidget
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
        DropDown.Chosen += (i, on) => frame.Messages?.Model.SetFilter(i + 1, on);
    }
}

/// <summary>
/// <c>cbMenu</c> under the HUD root (<see cref="HudDropDown"/>, <c>Game::LoadFromXml</c> S 005ecaf0), which takes the back
/// button's place, and its panels over the frame: the load and the save panel (<c>menuLoadSave.xml</c>,
/// <see cref="LoadSavePanel"/>) and the requester of <c>!Main Menu</c> and <c>!Quit</c> (<c>menurequester.xml</c>,
/// <see cref="Hud.Requester"/>). An entry's user value is chosen by <see cref="Choose"/> (0 save, 1 load, 2 options, 3 main
/// menu, 4 quit; ingame-ui.md §3.8.8).
/// </summary>
public sealed class GameMenuWidget : IHudWidget
{
    public const string ElementName = "cbMenu";

    IntentEmitter? intents;
    // the entries' user values in the drop-down's order (0 save, 1 load, 2 options, 3 main menu, 4 quit), the load entry's text key,
    // and whether the drop-down holds it
    readonly List<int> actions = [0, 1, 2, 3, 4];
    string loadEntry = "!Load";
    bool offersLoad = true;

    /// <summary>
    /// Whether the menu offers <c>!Load</c>: always offline; in a network match on the machine that hosts it (it follows a host
    /// change).
    /// </summary>
    public bool OffersLoad => offersLoad;

    /// <summary>
    /// <c>!Load</c> put into the drop-down (after <c>!Save</c>) or taken out of it.
    /// </summary>
    public void OfferLoad(bool offer)
    {
        if (DropDown is null || offer == offersLoad) return;
        Godot.GD.Print($"core.game.match: the match menu {(offer ? "offers" : "no longer offers")} !Load");
        SetLoad(offer);
    }

    // the entry put in or taken out, without a word (the menu's build)
    void SetLoad(bool offer)
    {
        if (DropDown is not { } d || offer == offersLoad) return;
        offersLoad = offer;
        if (offer)
        {
            d.Insert(1, loadEntry);
            actions.Insert(1, 1);
        }
        else
        {
            if (LoadPanel is { Visible: true }) LoadPanel.HideNow();
            d.RemoveAt(1);
            actions.RemoveAt(1);
        }
    }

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

    public void Build(HudWidgetContext hud)
    {
        var c = hud.Match;
        var ui = hud.Ui;
        var rc = c.Render;
        var intents = this.intents = hud.Intents;
        var match = c.Match;
        DropDown = GoodsBarWidget.DropDown(hud, checks: false);
        // outside the offline role Game::LoadFromXml S 005ecaf0 removes !Save and !Load (the entries keep their action numbers); the
        // remake keeps !Save, each player's game writes its own copy (docs/remake/multiplayer.md §9), and keeps !Load for the host of a
        // network match, who loads the save into the running match (MatchView.LoadIntoMatch); the other players' menus have none, and
        // the entry follows a host change (MatchView.HostingChanged)
        loadEntry = DropDown.Entries.Count > 1 ? DropDown.Entries[1] : "!Load";
        offersLoad = true;
        if (!c.Host.Local) SetLoad(c.View.HostsNetworkMatch);
        if (!c.Host.Local) c.View.HostingChanged += OfferLoad;
        DropDown.Chosen += (i, _) => { if (i >= 0 && i < actions.Count) Choose(actions[i]); };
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
    /// (<see cref="Hud.Requester"/>).</item>
    /// </list>
    /// </summary>
    public void Choose(int entry)
    {
        if (intents is null) return;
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
                Requester?.Open(entry == 3 ? Hud.Requester.ExitToTitle : Hud.Requester.ExitToDesktop);
                break;
        }
    }
}
