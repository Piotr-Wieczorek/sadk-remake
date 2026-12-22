using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// <c>core.game.freegame {map?, back?, start?}</c>: the free-game panel (<see cref="FreeGamePanel"/>) over the current mode, the main
/// menu's "Free game" entry (core.game's <c>intents.xml</c> adds it with <c>core.mainmenu.addmenuitem</c>; the original's
/// <c>BtFreegame</c>, <c>Main::ShowFreeGamePanel</c> S 005de8e0). It opens on <c>map</c>, else on the chooser's first map
/// (<c>BindWidgets</c> S 005e8820). Start emits <c>core.game.match</c> with the setup (<see cref="FreeGameSetup.ToIntent"/>) and
/// <c>back</c> as the match's way back, or <c>start</c> with the same parameters when one is named (the map editor's test play with
/// setup: <c>core.mapeditor.testplay.start</c> puts the edited map aside before it starts the match); Leave closes the panel.
/// <para>
/// Unattended, the handlers <c>core.game.freegame.map {map}</c>, <c>.row {row, type, level, tribe, team, colour, hq}</c>,
/// <c>.options {resources, win, fog, god}</c>, <c>.choosemap {row, ok}</c> and <c>.start</c> work the panel's controls:
/// </para>
/// <code><![CDATA[
/// --emit=core.game.freegame;core.game.freegame.choosemap?row=7;core.game.freegame.row?row=1&type=1&level=2&tribe=2&team=1
/// --emit=core.game.freegame?map=MP_4P_icicles;core.game.freegame.options?win=1;core.game.freegame.start
/// ]]></code>
/// </summary>
[Overlay("core.game.freegame", Modal = true)]
public sealed class FreeGameOverlay : Overlay<FreeGameParams>
{
    readonly FreeGameScreen screen;
    readonly ModContext ctx;
    FreeGamePanel? panel;

    public FreeGameOverlay(FreeGameScreen screen, ModContext ctx)
    {
        this.screen = screen;
        this.ctx = ctx;
    }

    protected override object? Open(FreeGameParams p)
    {
        var rc = new RenderContext(ctx);
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture) { Intents = Intents };
        var maps = FreeGameMaps.List(rc.Vfs, Locale.Language, Locale.Current?.BaseLanguage ?? "", Locale.Fetch);
        var emblems = TeamEmblems.Of(rc);
        var setup = new FreeGameSetup(rc.Registry) { Colours = PlayerPalette.Of(rc).Count, SlotSetting = ctx.Settings is { } declared ? declared.Find : null };
        panel = new FreeGamePanel(ui, rc.Document(FreeGamePanel.LayoutFile), rc.Document(SelectMapDialog.LayoutFile), setup, maps,
            MatchView.PlayerPalette(rc), path => Load(rc, maps, path), BodyFontSize(rc),
            ctx.Simulation is { } simulation ? Core.Game.Victory.VictoryConditionNames.Added(simulation) : null, path => ctx.Maps?.Look(path),
            SlotColumnOf(ctx.Settings, rc.Registry), emblems);
        panel.StartRequested += () =>
        {
            // the original's bug fixed (StartFreeGame S 005e7350 writes closed rows too): only the rows that play are laid out
            var intent = setup.ToIntent(p.Back, activeOnly: true);
            if (p.Start is { Length: > 0 } start && start != intent.Key) intent = new Intent(start, intent.Params);
            GD.Print($"core.game.freegame: start {intent}");
            Intents.Emit(intent);
        };
        panel.LeaveRequested += Close;
        screen.Panel = panel;
        GD.Print($"core.game.freegame: {maps.Count} free-game maps");
        var first = p.Map is { Length: > 0 } m ? m : maps.Count > 0 ? maps[0].Path : null;
        if (first is not null) panel.SetMap(first);
        return panel;
    }

    protected override void Reopen(FreeGameParams p)
    {
        if (p.Map is { Length: > 0 } m) panel?.SetMap(m);
    }

    public override void Closed()
    {
        if (screen.Panel == panel) screen.Panel = null;
        panel = null;
    }

    /// <summary>
    /// The mod set's slot column (<see cref="SlotColumn"/>: its listed slot settings), labelled by the current language's texts, a
    /// setting of a registry kind's entries offering those of <paramref name="registry"/>.
    /// </summary>
    public static SlotColumn SlotColumnOf(ModSettings settings, Sadk.Engine.Registry.Registry? registry = null) =>
        new(settings, key => Locale.Current?.TryFetch(key, out _) == true, registry);

    /// <summary>
    /// The <c>size</c> of the original's <c>Body_Arial</c> bitmap font in the language's fonts (13 in the installation), or null.
    /// </summary>
    public static int? BodyFontSize(RenderContext rc)
    {
        foreach (var lang in new[] { Locale.Language, Locale.Current?.BaseLanguage ?? "" })
        {
            if (lang.Length == 0 || rc.Vfs.Find($"game/language/{lang}/fonts/Body_Arial.fnt") is not { } fnt) continue;
            var head = System.Text.Encoding.Latin1.GetString(rc.Vfs.ReadAllBytes(fnt)).Split('\n').FirstOrDefault() ?? "";
            var m = System.Text.RegularExpressions.Regex.Match(head, @"\bsize=(-?\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int size)) return Math.Abs(size);
        }
        return null;
    }

    // a package's world part and preview, and its entry of the list (a map outside the list, named by the intent, gets one
    // made from its name)
    static (S2mMapOrError, byte[]?) Load(RenderContext rc, IReadOnlyList<FreeGameMap> maps, string path)
    {
        try
        {
            var loaded = MatchMaps.Load(rc.Vfs, rc.Registry, path);
            var entry = maps.FirstOrDefault(m => string.Equals(m.Path, loaded.Ref.Path, StringComparison.OrdinalIgnoreCase))
                        ?? new FreeGameMap(loaded.Ref.Path, System.IO.Path.GetFileNameWithoutExtension(loaded.Ref.Path),
                            System.IO.Path.GetFileNameWithoutExtension(loaded.Ref.Path), loaded.Map.Info.StartPositions.Count, loaded.Map.Width, loaded.Map.Height);
            return (new S2mMapOrError(loaded.Ref.Path, loaded.Map, entry) { Content = loaded.Content }, FreeGameMaps.Preview(rc.Vfs, loaded.Ref.Path));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or KeyNotFoundException or ArgumentException)
        {
            return (new S2mMapOrError(path, null, null, e.Message), null);
        }
    }
}

/// <summary>
/// The panel's parameters: the map it opens on (a package's logical path or name; the chooser's first when absent), the intent the
/// match's back button emits, and the intent Start emits with the match's parameters (<c>core.game.match</c> when absent).
/// </summary>
public sealed record FreeGameParams(string? Map = null, string Back = "core.mainmenu.main", string? Start = null);

/// <summary>
/// The open free-game panel (core.game's one object of the class), for the handlers that work it unattended.
/// </summary>
public sealed class FreeGameScreen
{
    public FreeGamePanel? Panel { get; internal set; }
}

/// <summary>
/// The free-game panel's controls as intents, for unattended runs and scripts; each does what the player's click does.
/// </summary>
public sealed class FreeGameHandlers
{
    readonly FreeGameScreen screen;

    public FreeGameHandlers(FreeGameScreen screen) => this.screen = screen;

    /// <summary>
    /// A map chosen as the chooser chooses one.
    /// </summary>
    [Handler("core.game.freegame.map")]
    void Map(FreeGameMapParams p) => screen.Panel?.SetMap(p.Map);

    /// <summary>
    /// A row's type, difficulty and tribe entries (−1 leaves them) and clicks on its team, colour and start buttons.
    /// </summary>
    [Handler("core.game.freegame.row")]
    void Row(FreeGameRowParams p)
    {
        if (screen.Panel is not { } panel) return;
        panel.ChangeRow(p.Row, p.Type, p.Tribe, p.Team, p.Colour, p.Hq, p.Level);
        if (p.Setting >= 0) panel.ChangeSlotSetting(p.Row, p.Setting, p.Entry, p.Text);
        if (p.More) panel.ToggleSlotRest(p.Row);
        var s = panel.Setup.Slot(p.Row);
        var tribe = $"{(uint)panel.Setup.TribeOfRow(p.Row):x8}{(panel.Setup.FixedTribe(p.Row) is not null ? " (fixed by the map)" : "")}";
        var values = string.Concat(s.Values.Select(v => $", {v.Key}={v.Value}"));
        GD.Print($"core.game.freegame: row {p.Row}: {s.Kind}, tribe {tribe}, team {s.Team}, colour {s.Colour}, level {s.AiLevel}, difficulty {panel.Setup.DifficultyEntry(p.Row)}, start {panel.Setup.StartOf(p.Row)}{values}");
    }

    /// <summary>
    /// The three options and the remake's god mode (−1 leaves one).
    /// </summary>
    [Handler("core.game.freegame.options")]
    void Options(FreeGameOptionParams p) => screen.Panel?.ChangeOptions(p.Resources, p.Win, p.Fog, p.God);

    /// <summary>
    /// Opens the map chooser; selects a row, and with <c>ok</c> confirms it.
    /// </summary>
    [Handler("core.game.freegame.choosemap")]
    void ChooseMap(FreeGameChooseParams p)
    {
        if (screen.Panel?.Chooser is not { } chooser) return;
        chooser.Open();
        if (p.Row >= 0) chooser.Select(p.Row);
        if (p.Ok) chooser.Confirm();
    }

    /// <summary>
    /// Start, as the start button (only when the start rule holds).
    /// </summary>
    [Handler("core.game.freegame.start")]
    void Start()
    {
        if (screen.Panel is not { } panel) return;
        if (!panel.Setup.CanStart) GD.PrintErr("core.game.freegame.start: the start rule does not hold (two rows on one position or colour, or one side only)");
        else if (!panel.CanStart) GD.PrintErr("core.game.freegame.start: a mod the map needs is missing");
        panel.Start();
    }
}

/// <summary>
/// A map package's logical path or name.
/// </summary>
public sealed record FreeGameMapParams(string Map);

/// <summary>
/// A free-game row's unattended step: the kind's and tribe's entries, the presses of team, colour and start position, the slot
/// column's control <c>setting</c> (its index) with a combo's <c>entry</c> or an edit field's <c>text</c>, <c>more</c> the
/// press of the column's opener of the rest, and <c>level</c> a computer row's difficulty entry (<c>FreeGameSetup.Difficulties</c>).
/// </summary>
public sealed record FreeGameRowParams(int Row, int Type = -1, int Tribe = -1, int Team = 0, int Colour = 0, int Hq = 0, int Setting = -1,
    int Entry = -1, string? Text = null, bool More = false, int Level = -1);

/// <summary>
/// The options' entries (−1 leaves one): start resources, win condition, fog of war, and the remake's god mode (0 off, 1 on).
/// </summary>
public sealed record FreeGameOptionParams(int Resources = -1, int Win = -1, int Fog = -1, int God = -1);

/// <summary>
/// The chooser's row to select (−1 none) and whether to confirm it.
/// </summary>
public sealed record FreeGameChooseParams(int Row = -1, bool Ok = false);
