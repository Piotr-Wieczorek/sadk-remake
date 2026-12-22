using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Ui;

/// <summary>
/// What a request makes of the mouse pointer, weakest first: a stronger request wins over a weaker one.
/// </summary>
[ModApi]
public enum CursorState
{
    /// <summary>
    /// Shown and free (no request stands).
    /// </summary>
    Visible = 0,

    /// <summary>
    /// Not drawn, but free to move (the HUD hidden).
    /// </summary>
    Hidden = 1,

    /// <summary>
    /// Not drawn and held in the window, every motion reported as relative (a first-person mouse look, the match camera's drag and
    /// look-around).
    /// </summary>
    Captured = 2,
}

/// <summary>
/// The requests on the mouse pointer and the state they make (<see cref="CursorMode"/>): the strongest standing request wins
/// (<see cref="CursorState"/>), the latest of equal ones; with none the pointer is <see cref="CursorState.Visible"/>. Each change
/// of the result goes to the sink once.
/// </summary>
public sealed class CursorRequests
{
    sealed class Request : IDisposable
    {
        readonly CursorRequests owner;
        public readonly string Reason;
        public readonly CursorState State;

        public Request(CursorRequests owner, string reason, CursorState state)
        {
            this.owner = owner;
            Reason = reason;
            State = state;
        }

        public void Dispose() => owner.Withdraw(this);
    }

    readonly List<Request> standing = new();
    readonly Action<CursorState> sink;

    /// <param name="sink">what puts a new state into effect</param>
    public CursorRequests(Action<CursorState> sink) => this.sink = sink;

    /// <summary>
    /// The state the standing requests make.
    /// </summary>
    public CursorState Current { get; private set; } = CursorState.Visible;

    /// <summary>
    /// The standing requests, oldest first.
    /// </summary>
    public IReadOnlyList<(string Reason, CursorState State)> Standing => standing.Select(r => (r.Reason, r.State)).ToList();

    /// <summary>
    /// Asks for <paramref name="state"/> until the returned request is disposed (a second disposal does nothing).
    /// </summary>
    /// <param name="reason">who asks (shown in <see cref="Standing"/>)</param>
    /// <param name="state">what the pointer should be</param>
    public IDisposable Ask(string reason, CursorState state)
    {
        var r = new Request(this, reason, state);
        standing.Add(r);
        Update();
        return r;
    }

    void Withdraw(Request r)
    {
        if (standing.Remove(r)) Update();
    }

    void Update()
    {
        var next = standing.Count == 0 ? CursorState.Visible : standing.Max(r => r.State);
        if (next == Current) return;
        Current = next;
        sink(next);
    }
}

/// <summary>
/// The one owner of the mouse pointer (Godot's <c>Input.MouseMode</c>): whoever wants it hidden or captured asks here and gives
/// it back by disposing the request, so two parts never undo each other's state (the match camera's look-around ends while the
/// HUD is hidden; a mod's mouse look captures the pointer while the camera's look-around hides it). The strongest standing
/// request wins (<see cref="CursorState"/>). Nothing else sets <c>Input.MouseMode</c>.
/// <code><![CDATA[
/// var look = CursorMode.Request("mymod.look", CursorState.Captured);
/// ...
/// look.Dispose();   // the pointer as the other requests make it
/// ]]></code>
/// </summary>
[ModApi]
public static class CursorMode
{
    static readonly CursorRequests requests = new(Apply);

    /// <summary>
    /// Asks for the pointer's <paramref name="state"/> until the returned request is disposed.
    /// </summary>
    /// <param name="reason">who asks (<see cref="Standing"/>), for example the mod's id</param>
    /// <param name="state">what the pointer should be</param>
    public static IDisposable Request(string reason, CursorState state) => requests.Ask(reason, state);

    /// <summary>
    /// The pointer's state as the standing requests make it.
    /// </summary>
    public static CursorState Current => requests.Current;

    /// <summary>
    /// The standing requests, oldest first.
    /// </summary>
    public static IReadOnlyList<(string Reason, CursorState State)> Standing => requests.Standing;

    static void Apply(CursorState state)
    {
        // a headless run has no pointer
        if (DisplayServer.GetName() == "headless") return;
        Input.MouseMode = state switch
        {
            CursorState.Hidden => Input.MouseModeEnum.Hidden,
            CursorState.Captured => Input.MouseModeEnum.Captured,
            _ => Input.MouseModeEnum.Visible,
        };
    }
}
