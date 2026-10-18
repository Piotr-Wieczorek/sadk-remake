using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Simulation;
using Sadk.Presentation.Ui;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// <c>core.game.simdebug {ticks?, quit?, log?, pauseat?, shots?}</c>: a world of the mod set without a map (one player, slot
/// 0) run by the tick driver offline, over the current mode, as the game screen of a match will: the tick, the net tick,
/// the speed and the checksum of the last net tick, the last command and how it ended, the hang state. Its speed button
/// and key emit <c>core.game.cyclespeed</c>, its pause button and the pause key <c>core.game.pause</c> (<see cref="CurrentMatch"/>).
/// With <c>ticks</c> it stops after that many ticks, prints the checksum, writes the command log to <c>log</c> when given
/// (which <c>Sadk.Headless replay --log=</c> runs again) and, with <c>quit</c>, ends the game. With <c>pauseat</c> it pauses
/// after that many ticks as the pause key would, and with <c>shots</c> (a folder) takes pictures of the pause panel: 0.5 s
/// after pausing (fading in), 1.5 s, 2.25 s and 2.75 s (the text's pulse; hanging from 2 s), then unpauses and takes one
/// more 0.5 s later (fading out):
/// <code><![CDATA[
/// --emit=core.game.simdebug?ticks=60&quit=true&log=/tmp/x.sadkreplay --press=!core.game.simdebug.speed
/// --emit=core.game.simdebug?pauseat=20&shots=/tmp/pause&quit=true
/// ]]></code>
/// </summary>
[Overlay("core.game.simdebug")]
public sealed class SimDebugOverlay : Overlay<SimDebugParams>
{
    readonly CurrentMatch match;
    readonly ModContext ctx;
    SimDebugView? view;

    public SimDebugOverlay(CurrentMatch match, ModContext ctx)
    {
        this.match = match;
        this.ctx = ctx;
    }

    protected override object? Open(SimDebugParams p)
    {
        var catalog = ctx.Simulation ?? throw new InvalidOperationException("the mod set has no simulation code");
        var world = new World(catalog, new MatchSetup { Players = new[] { 0 } });
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimHostOptions.For(ctx));
        match.Begin(host);
        view = new SimDebugView(host, match, Intents, p);
        view.CloseRequested += Close;
        view.Finished += ok =>
        {
            if (p.Quit) Intents.Emit("engine.quit", ("code", ok ? 0 : 1));
        };
        return view;
    }

    public override void Closed()
    {
        if (view is not null) match.End(view.Host);
        view?.Stop();
        view = null;
    }
}

public sealed record SimDebugParams(int Ticks = 0, bool Quit = false, string? Log = null, int PauseAt = 0, string? Shots = null);

/// <summary>
/// The overlay's panel; the tick driver's node is its child and goes with it. It runs while the tree is paused (overlays
/// process always), as the original's game screen does.
/// </summary>
public sealed partial class SimDebugView : PanelContainer
{
    readonly SimDriver driver = new();
    readonly CurrentMatch match = null!;
    readonly IntentEmitter intents = null!;
    readonly SimDebugParams p = null!;
    readonly Label status = new();
    readonly Label last = new() { ThemeTypeVariation = ThemeVariations.Note };
    readonly Label hang = new() { ThemeTypeVariation = ThemeVariations.Note, Visible = false };
    readonly Label saved = new() { ThemeTypeVariation = ThemeVariations.Note, Visible = false };
    bool done, pausedOnce;
    uint? lastChecksum;

    public SimDebugView() { }

    /// <param name="host">the tick driver it shows and advances</param>
    /// <param name="match">the game's current match (pause, keys)</param>
    /// <param name="intents">where its buttons emit</param>
    /// <param name="p">ticks to run, quit, log file, pause pictures</param>
    /// <param name="title">its heading, a text key (the debug world's by default; a match names its own)</param>
    public SimDebugView(SimHost host, CurrentMatch match, IntentEmitter intents, SimDebugParams p, string title = "!core.game.simdebug.title")
    {
        Host = host;
        this.match = match;
        this.intents = intents;
        this.p = p;
        this.title = title;
        driver.Host = host;
    }

    readonly string title = "!core.game.simdebug.title";

    public SimHost Host { get; } = null!;

    /// <summary>
    /// The tick driver's node: its <see cref="SimDriver.Published"/> records reach the match's other consumers (the map
    /// objects of a match) in order.
    /// </summary>
    public SimDriver Driver => driver;

    public event Action? CloseRequested;

    /// <summary>
    /// After <c>ticks</c> ticks or the pictures: whether the log and the pictures were written (when asked) and the
    /// simulation did not fail.
    /// </summary>
    public event Action<bool>? Finished;

    public void Stop() => driver.Host = null;

    public override void _Ready()
    {
        ThemeTypeVariation = ThemeVariations.Hud;
        var box = new VBoxContainer { ThemeTypeVariation = ThemeVariations.ListColumn };
        box.AddChild(new Label { Text = title, ThemeTypeVariation = ThemeVariations.Heading });
        box.AddChild(status);
        box.AddChild(last);
        box.AddChild(hang);
        box.AddChild(saved);
        var row = new HBoxContainer { ThemeTypeVariation = ThemeVariations.ButtonRow };
        row.AddChild(Button("!core.game.simdebug.speed", () => intents.Emit("core.game.cyclespeed")));
        row.AddChild(Button("!core.game.simdebug.pause", () => intents.Emit("core.game.pause")));
        row.AddChild(Button("!core.game.simdebug.save", () => Save(null)));
        row.AddChild(Button("!core.game.simdebug.close", () => CloseRequested?.Invoke()));
        box.AddChild(row);
        AddChild(box);
        // in the top right corner, growing to the left as its texts get longer
        GrowHorizontal = GrowDirection.Begin;
        SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, 16);
        driver.Published += Show;
        driver.Advanced += _ => Check();
        driver.Failed += _ => Finish(false);
        AddChild(driver);
        Show(null);
    }

    static Button Button(string text, Action pressed)
    {
        var b = new Button { Text = text };
        b.Pressed += pressed;
        return b;
    }

    /// <summary>
    /// The game screen's keys: the pause key always; the others are swallowed while the session hangs
    /// (<see cref="CurrentMatch.TakesKey"/>). The camera's keys are not the game screen's and stay.
    /// </summary>
    public override void _UnhandledInput(InputEvent e)
    {
        foreach (var (action, intent) in new[] { (CurrentMatch.PauseAction, "core.game.pause"), (CurrentMatch.SpeedAction, "core.game.cyclespeed") })
        {
            if (!e.IsActionPressed(action)) continue;
            GetViewport().SetInputAsHandled();
            if (!match.TakesKey(action)) return;
            // btSpeed's hotkey v clicks it while it is shown and enabled (HandleHotkey S 0049ffc0); the pause is no button
            if (action == CurrentMatch.SpeedAction) match.Hud?.HotkeyClick("btSpeed");
            intents.Emit(intent);
            return;
        }
    }

    void Show(TickRecord? record)
    {
        if (record?.Checksum is { } c) lastChecksum = c;
        foreach (var e in record?.Events.ToArray() ?? Array.Empty<SimEvent>())
            if (e is CommandResolved r) last.Text = Locale.Format("!core.game.simdebug.last", $"{r.Command} ({r.Result})");
        var clock = Host.Clock;
        status.Text = Locale.Format("!core.game.simdebug.status", clock.Tick, Host.Net.NetTick, clock.TimeScale,
                                    lastChecksum is { } sum ? sum.ToString("x8") : "–");
    }

    public override void _Process(double delta)
    {
        // the hang shows while no tick runs (a pause longer than 2 s)
        var state = Host.Clock.Hang;
        hang.Visible = state.IsHanging;
        if (state.IsHanging) hang.Text = Locale.Format("!core.game.simdebug.hang", state.ToString());
    }

    void Check()
    {
        if (!done && !pausedOnce && p.PauseAt > 0 && Host.Clock.Tick >= p.PauseAt - 1)
        {
            pausedOnce = true;
            intents.Emit("core.game.pause");
            if (p.Shots is { } folder) _ = Pictures(folder);
        }
        if (done || p.Ticks <= 0 || Host.Clock.Tick < p.Ticks - 1) return;
        driver.Host = null;
        var log = Host.FinishLog();
        GD.Print($"core.game.simdebug: {log.EndTick + 1} ticks, net tick {Host.Net.NetTick}, {log.Commands.Count} commands, checksum {log.EndChecksum:x8}");
        Finish(p.Log is null || Save(p.Log));
    }

    /// <summary>
    /// The pictures of the pause panel, at real-time offsets from the pause, then the unpause and one more.
    /// </summary>
    async Task Pictures(string folder)
    {
        bool ok = true;
        int pausedAt = Host.Clock.Tick;
        double start = PresentationClock.Current.Real;
        foreach (var (at, name) in new[] { (0.5, "fadein"), (1.5, "pulse-mid"), (2.25, "pulse-high"), (2.75, "pulse-low") })
            ok &= await PictureAt(start + at, Path.Combine(folder, $"pause-{name}.png"));
        intents.Emit("core.game.pause");
        double end = PresentationClock.Current.Real;
        ok &= await PictureAt(end + 0.5, Path.Combine(folder, "pause-fadeout.png"));
        GD.Print($"core.game.simdebug: paused after tick {pausedAt}, pictures in {folder}");
        if (p.Ticks <= 0) Finish(ok);
    }

    async Task<bool> PictureAt(double real, string path)
    {
        while (PresentationClock.Current.Real < real) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var error = GetViewport().GetTexture().GetImage().SavePng(path);
            GD.Print($"core.game.simdebug: {path} ({error}, {Host.Clock.Hang}, paused {match.Paused})");
            return error == Error.Ok;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PrintErr($"core.game.simdebug: cannot write {path}: {e.Message}");
            return false;
        }
    }

    void Finish(bool ok)
    {
        if (done) return;
        done = true;
        Finished?.Invoke(ok && driver.Failure is null);
    }

    /// <summary>
    /// Writes the command log (to the user folder's <c>replays/</c> when no path is given); false when it cannot.
    /// </summary>
    bool Save(string? path)
    {
        path ??= Path.Combine(OS.GetUserDataDir(), "replays", $"simdebug-{DateTime.Now:yyyyMMdd-HHmmss}.sadkreplay");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var log = Host.FinishLog();
            log.Write(path, Host.World.Catalog.Commands);
            saved.Text = Locale.Format("!core.game.simdebug.saved", path);
            saved.Visible = true;
            GD.Print($"core.game.simdebug: log written to {path}");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PrintErr($"core.game.simdebug: cannot write {path}: {e.Message}");
            return false;
        }
    }
}
