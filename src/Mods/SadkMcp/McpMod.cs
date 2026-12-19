using System.Collections.Concurrent;
using Godot;
using Sadk.Engine.Mods;

namespace SadkMcp;

/// <summary>
/// sadk-mcp's entry point: on load it starts the MCP server (<see cref="McpServer"/>) on the loopback port of its setting and
/// hooks the game's frame (<c>SceneTree.ProcessFrame</c>), where the tool calls run on the main thread one after another and
/// the agent's clock holds or releases the match (<see cref="AgentClock"/>); on unload it stops both and gives the match its
/// clock back.
/// </summary>
public sealed class McpMod : IClientMod
{
    readonly ConcurrentQueue<(Func<Task<ToolResult>> Run, TaskCompletionSource<ToolResult> Done)> calls = new();
    readonly List<TaskCompletionSource> frameWaiters = new();
    McpServer? server;
    SceneTree? tree;
    GameScreen? screen;
    AgentClock? clock;
    ModSettings? settings;
    bool running;

    public void OnLoad(ModContext ctx)
    {
        ctx.AddSettingsStage(new McpSettings());
        settings = ctx.Settings;
        context = ctx;
        tree = (SceneTree)Godot.Engine.GetMainLoop();
        screen = new GameScreen(tree);
        // the match's context comes and goes with each match
        var seen = screen;
        matchPart = Core.Game.Rendering.MatchParts.Register("tools.sadkmcp", c =>
        {
            seen.Context = c;
            return new Left(() => { if (ReferenceEquals(seen.Context, c)) seen.Context = null; });
        });
        clock = new AgentClock(screen, () => Setting<string>(McpSettings.Clock) == McpSettings.AgentClock);
        // the settings are declared by the settings stage, which runs after the entry points: the server starts with the first
        // frame of the loaded set
        tree.ProcessFrame += OnFrame;
    }

    ModContext? context;
    bool started;
    IDisposable? matchPart;

    sealed class Left(Action left) : IDisposable
    {
        public void Dispose() => left();
    }

    void StartServer(ModContext ctx)
    {
        var tools = new PlayerTools(ctx, screen!, clock!, NextFrame, () => Setting<int>(McpSettings.MaxWait));
        int port = Setting<int>(McpSettings.Port);
        server = new McpServer(port, tools.All, Dispatch, PlayerTools.Instructions, ctx.Manifest.Version.ToString(), line => GD.Print($"sadk-mcp: {line}"));
        try
        {
            server.Start();
            GD.Print($"sadk-mcp: MCP server at {server.Endpoint} ({tools.All.Count} tools, {Setting<string>(McpSettings.Clock)} clock)");
        }
        catch (System.Net.HttpListenerException e)
        {
            GD.PrintErr($"sadk-mcp: no MCP server on port {port}: {e.Message}");
            server.Dispose();
            server = null;
        }
    }

    public void OnUnload(ModContext ctx)
    {
        if (tree is not null) tree.ProcessFrame -= OnFrame;
        matchPart?.Dispose();
        matchPart = null;
        server?.Dispose();
        server = null;
        clock?.Release();
        while (calls.TryDequeue(out var c)) c.Done.TrySetResult(ToolResult.Error("the mod was unloaded"));
        foreach (var w in frameWaiters) w.TrySetCanceled();
        frameWaiters.Clear();
    }

    T Setting<T>(string name) where T : notnull => settings!.Get<T>($"{McpSettings.Mod}.{name}");

    /// <summary>
    /// The listener's way onto the main thread: the call waits in the queue for the next frame.
    /// </summary>
    Task<ToolResult> Dispatch(Func<Task<ToolResult>> run)
    {
        var done = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        calls.Enqueue((run, done));
        return done.Task;
    }

    /// <summary>
    /// The next frame, for a tool that waits on the game (a mode switch, a match's load, ticks): continues on the main thread.
    /// </summary>
    Task NextFrame()
    {
        var w = new TaskCompletionSource();
        frameWaiters.Add(w);
        return w.Task;
    }

    void OnFrame()
    {
        if (!started && context is not null)
        {
            started = true;
            StartServer(context);
        }
        screen!.Forget();
        clock!.Update();
        if (frameWaiters.Count > 0)
        {
            var due = frameWaiters.ToArray();
            frameWaiters.Clear();
            foreach (var w in due) w.TrySetResult();
        }
        // one call at a time, in the order they came: a call that waits (for ticks, for a load) holds the next ones back
        if (!running && calls.TryDequeue(out var call)) Run(call.Run, call.Done);
    }

    async void Run(Func<Task<ToolResult>> run, TaskCompletionSource<ToolResult> done)
    {
        running = true;
        try { done.TrySetResult(await run()); }
        catch (Exception e) { done.TrySetException(e); }
        finally { running = false; }
    }
}

/// <summary>
/// sadk-mcp's settings (user settings, on a tab of the mod's own in the options): the port, the clock and the longest wait of one call.
/// </summary>
public sealed class McpSettings : ISettingsStage
{
    public const string Mod = "sadk-mcp";
    public const string Port = "port";
    public const string Clock = "clock";
    public const string MaxWait = "maxWait";

    /// <summary>
    /// The agent's clock: the match holds between the agent's calls and runs only while it waits (<see cref="AgentClock"/>).
    /// </summary>
    public const string AgentClock = "agent";

    /// <summary>
    /// The real clock: the match runs as for a human player, whatever the agent does.
    /// </summary>
    public const string RealClock = "realtime";

    public void Declare(ModSettings settings)
    {
        settings.Section(Mod);
        settings.Int(Port, 47800, 1024, 65535, SettingScope.User, "The loopback port of the MCP server (http://127.0.0.1:<port>/mcp); read when the mods are loaded");
        settings.Choice(Clock, AgentClock, new[] { AgentClock, RealClock }, SettingScope.User,
            "agent: the match holds while the agent thinks and runs only while it waits; realtime: the match runs as for a human");
        settings.Int(MaxWait, 120, 5, 600, SettingScope.User, "The longest one wait call takes, in real seconds");
    }
}
