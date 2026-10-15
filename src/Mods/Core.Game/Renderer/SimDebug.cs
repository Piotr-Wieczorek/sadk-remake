using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Simulation;
using Sadk.Presentation.Ui;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The simulation this game runs (core.game's one object of the class): the overlay of the test world sets it now, a
/// match mode later. Its handlers are how the interface reaches the simulation: a button emits an intent, the handler
/// submits a command, and the command runs where the session schedules it (docs/remake/sim-boundary.md §7). Nothing in the
/// interface calls the simulation.
/// </summary>
public sealed class CurrentMatch
{
    public ISimHost? Host { get; internal set; }

    /// <summary>
    /// The speed button (<c>btSpeed</c> of the original's game screen): the next speed of the cycle 1 → 2 → 3 → 1,
    /// <c>floor(current) % 3 + 1</c> (<c>SendCycleGameSpeedCommand</c> S 00782950), as <see cref="SetGameSpeed"/>.
    /// </summary>
    [Handler("core.game.cyclespeed")]
    void CycleSpeed()
    {
        if (Host is not { } host) return;
        int next = (int)MathF.Floor(host.Clock.TimeScale) % 3 + 1;
        var result = host.Submit(new SetGameSpeed(next));
        if (!result.Queued) GD.Print($"core.game.cyclespeed: {result}");
    }
}

/// <summary>
/// <c>core.game.simdebug {ticks?, quit?, log?}</c>: a world of the mod set without a map (one player, slot 0) run by the tick
/// driver offline, over the current mode: the tick, the net tick, the speed and the checksum of the last net tick, the
/// last command and how it ended. Its speed button emits <c>core.game.cyclespeed</c>; pause stops the scene tree, as an
/// offline pause does. With <c>ticks</c> it stops after that many ticks, prints the checksum, writes the command log to
/// <c>log</c> when given (which <c>Sadk.Headless replay --log=</c> runs again) and, with <c>quit</c>, ends the game:
/// <code><![CDATA[
/// --emit=core.game.simdebug?ticks=60&quit=true&log=/tmp/x.sadkreplay --press=!core.game.simdebug.speed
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
        match.Host = host;
        view = new SimDebugView(host, Intents, p);
        view.CloseRequested += Close;
        view.Finished += ok =>
        {
            if (p.Quit) Intents.Emit("engine.quit", ("code", ok ? 0 : 1));
        };
        return view;
    }

    public override void Closed()
    {
        if (match.Host == view?.Host) match.Host = null;
        view?.Stop();
        view = null;
    }
}

public sealed record SimDebugParams(int Ticks = 0, bool Quit = false, string? Log = null);

/// <summary>
/// The overlay's panel; the tick driver's node is its child, so it stops with a paused tree and goes with the panel.
/// </summary>
public sealed partial class SimDebugView : PanelContainer
{
    readonly SimDriver driver = new();
    readonly IntentEmitter intents = null!;
    readonly SimDebugParams p = null!;
    readonly Label status = new();
    readonly Label last = new() { ThemeTypeVariation = ThemeVariations.Note };
    readonly Label saved = new() { ThemeTypeVariation = ThemeVariations.Note, Visible = false };
    bool pausedHere, done;

    public SimDebugView() { }

    public SimDebugView(SimHost host, IntentEmitter intents, SimDebugParams p)
    {
        Host = host;
        this.intents = intents;
        this.p = p;
        driver.Host = host;
    }

    public SimHost Host { get; } = null!;

    public event Action? CloseRequested;

    /// <summary>
    /// After <c>ticks</c> ticks: whether the log was written (when asked) and the simulation did not fail.
    /// </summary>
    public event Action<bool>? Finished;

    public void Stop()
    {
        driver.Host = null;
        if (pausedHere && IsInsideTree()) GetTree().Paused = false;
    }

    public override void _Ready()
    {
        ThemeTypeVariation = ThemeVariations.Hud;
        var box = new VBoxContainer { ThemeTypeVariation = ThemeVariations.ListColumn };
        box.AddChild(new Label { Text = "!core.game.simdebug.title", ThemeTypeVariation = ThemeVariations.Heading });
        box.AddChild(status);
        box.AddChild(last);
        box.AddChild(saved);
        var row = new HBoxContainer { ThemeTypeVariation = ThemeVariations.ButtonRow };
        row.AddChild(Button("!core.game.simdebug.speed", () => intents.Emit("core.game.cyclespeed")));
        row.AddChild(Button("!core.game.simdebug.pause", TogglePause));
        row.AddChild(Button("!core.game.simdebug.save", () => Save(null)));
        row.AddChild(Button("!core.game.simdebug.close", () => CloseRequested?.Invoke()));
        box.AddChild(row);
        AddChild(box);
        // in the top right corner, growing to the left as its texts get longer
        GrowHorizontal = GrowDirection.Begin;
        SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, 16);
        driver.Published += Show;
        driver.Advanced += _ => Check();
        driver.Failed += e => Finish(false);
        AddChild(driver);
        Show(null);
    }

    static Button Button(string text, Action pressed)
    {
        var b = new Button { Text = text };
        b.Pressed += pressed;
        return b;
    }

    void TogglePause()
    {
        var tree = GetTree();
        tree.Paused = !tree.Paused;
        pausedHere = tree.Paused;
    }

    uint? lastChecksum;

    void Show(TickRecord? record)
    {
        if (record?.Checksum is { } c) lastChecksum = c;
        foreach (var e in record?.Events.ToArray() ?? Array.Empty<SimEvent>())
            if (e is CommandResolved r) last.Text = Locale.Format("!core.game.simdebug.last", $"{r.Command} ({r.Result})");
        var clock = Host.Clock;
        status.Text = Locale.Format("!core.game.simdebug.status", clock.Tick, Host.Net.NetTick, clock.TimeScale,
                                    lastChecksum is { } sum ? sum.ToString("x8") : "–");
    }

    void Check()
    {
        if (done || p.Ticks <= 0 || Host.Clock.Tick < p.Ticks - 1) return;
        driver.Host = null;
        var log = Host.FinishLog();
        GD.Print($"core.game.simdebug: {log.EndTick + 1} ticks, net tick {Host.Net.NetTick}, {log.Commands.Count} commands, checksum {log.EndChecksum:x8}");
        Finish(p.Log is null || Save(p.Log));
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
        path ??= System.IO.Path.Combine(OS.GetUserDataDir(), "replays", $"simdebug-{DateTime.Now:yyyyMMdd-HHmmss}.sadkreplay");
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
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
