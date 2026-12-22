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
    // the world without a map activates player 0 alone
    static readonly IReadOnlyList<int> PlayerZero = [0];

    readonly CurrentMatch match;
    readonly ModContext ctx;
    MatchSession? session;
    SimDebugView? view;

    public SimDebugOverlay(CurrentMatch match, ModContext ctx)
    {
        this.match = match;
        this.ctx = ctx;
    }

    protected override object? Open(SimDebugParams p)
    {
        var catalog = ctx.Simulation ?? throw new InvalidOperationException("the mod set has no simulation code");
        var world = new World(catalog, new MatchSetup { Players = PlayerZero });
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimHostOptions.For(ctx));
        match.Begin(host);
        session = new MatchSession(host, match, Intents, p.Ticks, p.Log);
        // a simulation that throws names the mods whose patches may have caused it (mod-surface.md §3.2 P10)
        session.Driver.Patchers = ctx.PatchersOf;
        view = new SimDebugView(session, match, Intents, p);
        // the overlay owns the session; it lives under the panel, the overlay's one node
        view.AddChild(session);
        view.CloseRequested += Close;
        view.Finished += ok =>
        {
            if (p.Quit) Intents.Emit("engine.quit", ("code", ok ? 0 : 1));
        };
        return view;
    }

    public override void Closed()
    {
        if (session is not null)
        {
            match.End(session.Host);
            session.Stop();
            // the overlay owns the debug world's host: its world goes with the overlay (World.Drop)
            session.Host.Dispose();
        }
        session = null;
        view = null;
    }
}

public sealed record SimDebugParams(int Ticks = 0, bool Quit = false, string? Log = null, int PauseAt = 0, string? Shots = null);

/// <summary>
/// The debug panel of a running match (<see cref="MatchSession"/>, which its owner keeps): it shows the tick driver's records
/// and state, saves the command log on request, and with <c>pauseat</c> pauses as the pause key would and takes the pictures.
/// It runs while the tree is paused (overlays process always), as the original's game screen does.
/// </summary>
public sealed partial class SimDebugView : PanelContainer
{
    readonly MatchSession session = null!;
    readonly CurrentMatch match = null!;
    readonly IntentEmitter intents = null!;
    readonly SimDebugParams p = null!;
    readonly Label status = new();
    readonly Label last = new() { ThemeTypeVariation = ThemeVariations.Note };
    readonly Label hang = new() { ThemeTypeVariation = ThemeVariations.Note, Visible = false };
    readonly Label saved = new() { ThemeTypeVariation = ThemeVariations.Note, Visible = false };
    bool done, pausedOnce;
    NetTickCheck? lastChecksum;

    public SimDebugView() { }

    /// <param name="session">the running match it shows</param>
    /// <param name="match">the game's current match (pause)</param>
    /// <param name="intents">where its buttons emit</param>
    /// <param name="p">the pause pictures (<c>pauseat</c>, <c>shots</c>); the session runs <c>ticks</c> and writes <c>log</c></param>
    /// <param name="title">its heading, a text key (the debug world's by default; a match names its own)</param>
    public SimDebugView(MatchSession session, CurrentMatch match, IntentEmitter intents, SimDebugParams p, string title = "!core.game.simdebug.title")
    {
        this.session = session;
        this.match = match;
        this.intents = intents;
        this.p = p;
        this.title = title;
        session.Driver.Published += Show;
        session.Driver.Advanced += _ => CheckPause();
        session.Finished += Finish;
        session.LogWritten += path =>
        {
            saved.Text = Locale.Format("!core.game.simdebug.saved", path);
            saved.Visible = true;
        };
    }

    readonly string title = "!core.game.simdebug.title";

    IMatchHost Host => session.MatchHost;

    public event Action? CloseRequested;

    /// <summary>
    /// After the session's <c>ticks</c> or the pictures: whether the log and the pictures were written (when asked) and the
    /// simulation did not fail.
    /// </summary>
    public event Action<bool>? Finished;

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
        row.AddChild(Button("!core.game.simdebug.save", () => session.WriteLog(null)));
        row.AddChild(Button("!core.game.simdebug.close", () => CloseRequested?.Invoke()));
        box.AddChild(row);
        AddChild(box);
        // in the top right corner, growing to the left as its texts get longer
        GrowHorizontal = GrowDirection.Begin;
        SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, 16);
        Show(null);
    }

    static Button Button(string text, Action pressed)
    {
        var b = new Button { Text = text };
        b.Pressed += pressed;
        return b;
    }

    // a tick record's checksum and last resolved command noted; the texts made only while the panel shows (a match keeps it
    // hidden unless debug=true), and again when it is shown
    void Show(TickRecord? record)
    {
        if (record?.Checksum is { } c) lastChecksum = c;
        if (record is not null)
            foreach (var e in record.Events.Span)
                if (e is CommandResolved r) lastResolved = r;
        if (IsVisibleInTree()) Refresh();
    }

    CommandResolved? lastResolved;

    void Refresh()
    {
        if (lastResolved is { } r) last.Text = Locale.Format("!core.game.simdebug.last", $"{r.Command} ({r.Result})");
        var clock = Host.Clock;
        status.Text = Locale.Format("!core.game.simdebug.status", clock.Tick, Host.Net.NetTick, clock.TimeScale,
                                    lastChecksum is { } sum ? $"{sum.Random:x8} {sum.Hash:x8}" : "–");
    }

    public override void _Notification(int what)
    {
        if (what == NotificationVisibilityChanged && IsVisibleInTree()) Refresh();
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // the hang shows while no tick runs (a pause longer than 2 s)
        var state = Host.Clock.Hang;
        hang.Visible = state.IsHanging;
        if (state.IsHanging) hang.Text = Locale.Format("!core.game.simdebug.hang", state.ToString());
    }

    // pauseat: the pause key's pause after that many ticks, and the pictures
    void CheckPause()
    {
        if (done || pausedOnce || p.PauseAt <= 0 || Host.Clock.Tick < p.PauseAt - 1) return;
        pausedOnce = true;
        intents.Emit("core.game.pause");
        if (p.Shots is { } folder) _ = Pictures(folder);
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
        Finished?.Invoke(ok && session.Driver.Failure is null);
    }
}
