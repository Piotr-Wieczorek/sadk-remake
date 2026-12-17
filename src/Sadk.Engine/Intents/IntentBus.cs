using System.Reflection;

namespace Sadk.Engine.Intents;

/// <summary>
/// What the game does for the bus: shows and removes the views of modes and overlays (Godot nodes in the game).
/// </summary>
[ModApi(Since = "0.3")]
public interface IIntentHost
{
    /// <summary>
    /// Shows the mode's <c>View</c> in place of the previous mode's.
    /// </summary>
    void ShowMode(IntentView mode);

    /// <summary>
    /// Shows an overlay's <c>View</c> above the mode and the overlays opened before it; a modal one blocks the input below.
    /// </summary>
    void ShowOverlay(IntentView overlay, bool modal);

    /// <summary>
    /// Brings an open overlay to the front.
    /// </summary>
    void RaiseOverlay(IntentView overlay);

    /// <summary>
    /// Removes a mode's or overlay's view at once (so nothing of a mod is left when its code is unloaded).
    /// </summary>
    void Remove(IntentView view);

    void Log(string line);
    void LogError(string line);
}

/// <summary>
/// The mods' objects as the bus needs them (the mod set provides them).
/// </summary>
public interface IModObjects
{
    /// <summary>
    /// A new object of a mod's class (a mode or overlay); its constructor may ask for the mod's context, emitter, entry
    /// point or other classes of the mod.
    /// </summary>
    object Create(string mod, Type type);

    /// <summary>
    /// The mod's one object of a class, for instance methods of handlers and listeners (the entry point when it is that
    /// class).
    /// </summary>
    object Shared(string mod, Type type);
}

/// <summary>
/// Carries intents (docs/remake/mods.md §11a): one for the game's whole run; the mod set's table changes under it.
/// <c>Emit</c> only queues; <c>Pump</c>, called once a frame by the game, processes the queue in order, so a mode switch never
/// happens inside a button's own signal. A mode switch closes the overlays that belong to the mode; a mode or overlay
/// whose code throws falls back to <c>engine.shell</c>; a handler or listener that throws is logged and the rest goes on.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class IntentBus
{
    readonly IIntentHost host;
    readonly Queue<Intent> queue = new();
    readonly Dictionary<string, Func<Mode>> hostModes = new(StringComparer.Ordinal);
    readonly Dictionary<string, Func<Overlay>> hostOverlays = new(StringComparer.Ordinal);
    readonly Dictionary<string, Action<Intent>> hostHandlers = new(StringComparer.Ordinal);
    readonly Dictionary<string, IntentEmitter> emitters = new(StringComparer.Ordinal);
    readonly List<(Overlay View, IntentDeclaration Decl)> overlays = new();
    IntentTable? table;
    IModObjects? objects;
    Mode? current;
    IntentDeclaration? currentDecl;
    Intent? startInto;
    // the map of the overlay a start goes on to: the mode entered under it keeps the overlay's mods
    MapUse? mapAbove;

    public IntentBus(IIntentHost host) => this.host = host;

    /// <summary>
    /// Logs every intent with where it went.
    /// </summary>
    public bool Trace { get; set; }

    /// <summary>
    /// At most this many intents per <c>Pump</c>; the rest waits for the next frame.
    /// </summary>
    public int MaxPerPump { get; set; } = 256;

    /// <summary>
    /// Asked before a mode is entered, while the mode that runs is still shown: the mode's id, the map it enters
    /// (<see cref="IMapMode"/>, null for a mode without one) and the intent. False keeps the mode out; whoever asked brings the
    /// intent back when the mode may be entered (docs/remake/map-editor.md §6.3). The engine's shell is entered unasked. Asked too
    /// before an overlay that is an <see cref="IMapMode"/> opens or is opened again.
    /// </summary>
    public Func<string, MapUse?, Intent, bool>? Gate { get; set; }

    public IntentTable? Table => table;
    public IntentView? CurrentMode => current;
    public string? CurrentModeId => currentDecl?.Id;
    public IReadOnlyList<IntentView> Overlays => overlays.Select(o => (IntentView)o.View).ToList();

    public int Pending { get { lock (queue) return queue.Count; } }

    /// <summary>
    /// An engine mode the game implements (<c>engine.mods</c>, <c>engine.shell</c>).
    /// </summary>
    public void HostMode(string id, Func<Mode> create) => hostModes[id] = create;

    /// <summary>
    /// An engine overlay the game implements (<c>engine.options</c>).
    /// </summary>
    public void HostOverlay(string id, Func<Overlay> create) => hostOverlays[id] = create;

    /// <summary>
    /// An engine handler the game implements (<c>engine.quit</c>).
    /// </summary>
    public void HostHandler(string id, Action<Intent> run) => hostHandlers[id] = run;

    public IntentEmitter Emitter(string owner)
    {
        if (!emitters.TryGetValue(owner, out var e)) emitters[owner] = e = new IntentEmitter(this, owner, host.Log);
        return e;
    }

    /// <summary>
    /// A loaded mod set's table and objects.
    /// </summary>
    public void Use(IntentTable newTable, IModObjects modObjects)
    {
        table = newTable;
        objects = modObjects;
    }

    /// <summary>
    /// Before the mod set unloads: the mods' overlays close, a mod's mode is left (a mode of the game stays), the queue
    /// is dropped, and nothing of the mods is kept.
    /// </summary>
    public void Release()
    {
        lock (queue) queue.Clear();
        startInto = null;
        mapAbove = null;
        for (int i = overlays.Count - 1; i >= 0; i--)
            if (overlays[i].Decl.Owner != IntentTable.Engine) CloseAt(i);
        if (current is not null && currentDecl?.Owner != IntentTable.Engine) Leave();
        table = null;
        objects = null;
        foreach (var owner in emitters.Keys.Where(o => o != IntentTable.Engine).ToList()) emitters.Remove(owner);
    }

    public void Emit(Intent intent)
    {
        lock (queue) queue.Enqueue(intent);
    }

    /// <summary>
    /// <c>engine.start</c> for a set loaded while the player was on the way into a mode (a map's mods,
    /// docs/remake/map-editor.md §6.1): its listeners run as at the game's start (a mod adds its menus there), and the given
    /// intent goes on in place of the first mode they would enter; an overlay's goes on over that mode.
    /// </summary>
    public void StartInto(Intent into)
    {
        startInto = into;
        Emit(EngineIds.Start, IntentTable.Engine);
    }

    public void Emit(string key, string emitter, params (string Name, object Value)[] parameters) =>
        Emit(Intent.Of(key, parameters).WithEmitter(emitter));

    /// <summary>
    /// Processes the queue; returns how many intents were handled.
    /// </summary>
    public int Pump()
    {
        int n = 0;
        while (n < MaxPerPump)
        {
            Intent? next;
            lock (queue) next = queue.Count > 0 ? queue.Dequeue() : null;
            if (next is null) break;
            n++;
            Process(next);
        }
        lock (queue)
            if (queue.Count > 16 * MaxPerPump)
            {
                host.LogError($"intents: {queue.Count} waiting, the mods emit in a loop; the queue is dropped");
                queue.Clear();
            }
        return n;
    }

    void Process(Intent intent)
    {
        if (table is null) { host.LogError($"intents: {intent.Key} from {intent.Emitter}: no mod set is loaded"); return; }
        var decl = table.Find(intent.Key);
        if (decl is null) { host.LogError($"intents: {intent.Emitter} emits {intent.Key}, which nobody declares"); return; }
        var target = decl.Kind == IntentKind.Event ? decl : table.Resolve(intent.Key)!;
        var args = Check(intent, target);
        if (args is null) return;
        if (Trace) host.Log($"intent {intent} from {Show(intent.Emitter)} → {target.Kind.ToString().ToLowerInvariant()} {target.Id}");
        switch (target.Kind)
        {
            case IntentKind.Event: Dispatch(target, args); break;
            case IntentKind.Mode: Enter(target, args); break;
            case IntentKind.Overlay: Open(target, args); break;
            case IntentKind.Handler: Run(target, args); break;
        }
    }

    static string Show(string emitter) => emitter.Length == 0 ? "?" : emitter;

    /// <summary>
    /// The intent's parameters as the target declares them: converted, defaults filled in; a missing required one or a
    /// value of the wrong type drops the intent; an undeclared one is a warning (passed on to an open target).
    /// </summary>
    Intent? Check(Intent intent, IntentDeclaration target)
    {
        var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in target.Params)
        {
            if (intent.Params.TryGetValue(p.Name, out var given) && given is not null)
            {
                if (!IntentParams.Convert(p.Type, given, out var v))
                {
                    host.LogError($"intents: {Show(intent.Emitter)} emits {intent.Key} with {p.Name} = {Intent.Text(given)}, which is no {p.Type}; dropped");
                    return null;
                }
                values[p.Name] = v!;
            }
            else if (p.Default is not null) values[p.Name] = p.Default;
            else if (p.Required)
            {
                host.LogError($"intents: {Show(intent.Emitter)} emits {intent.Key} without the required {p.Name}; dropped");
                return null;
            }
        }
        foreach (var (name, value) in intent.Params)
            if (target.Param(name) is null)
            {
                if (target.Open) values[name] = value;
                else host.Log($"intents: {Show(intent.Emitter)} emits {intent.Key} with {name}, which {target.Id} does not declare; ignored");
            }
        return new Intent(target.Id, values, intent.Emitter);
    }

    /// <summary>
    /// The listeners of an event, in order. Their intents are queued; of those that would switch the mode only one goes
    /// on: a conditional listener's beats an unconditional one's, a later listener's an earlier one's.
    /// </summary>
    void Dispatch(IntentDeclaration ev, Intent args)
    {
        (IntentListener Listener, Intent Intent)? best = null;
        var overruled = new List<(IntentListener Listener, Intent Intent)>();
        foreach (var l in table!.ListenersOf(ev.Id))
        {
            if (!l.When.All(c => c.Holds(args))) continue;
            Intent? produced;
            try { produced = Produce(l, args); }
            catch (Exception e)
            {
                host.LogError($"intents: the listener {l.Name} failed on {ev.Id}: {Unwrap(e)}");
                continue;
            }
            if (produced is null) continue;
            if (table.Resolve(produced.Key)?.Kind == IntentKind.Mode)
            {
                if (best is null || Beats(l, best.Value.Listener))
                {
                    if (best is not null) overruled.Add(best.Value);
                    best = (l, produced);
                }
                else overruled.Add((l, produced));
            }
            else Emit(produced);
        }
        if (ev.Id == EngineIds.Start && startInto is { } into)
        {
            startInto = null;
            if (table.Resolve(into.Key) is { Kind: IntentKind.Overlay } overlay && best is { } under)
            {
                mapAbove = MapOf(overlay, into);
                Emit(under.Intent);
            }
            Emit(into);
        }
        else if (best is { } b)
        {
            Emit(b.Intent);
            foreach (var o in overruled)
                host.Log($"intents: {ev.Id}: the listener {o.Listener.Name} would switch to {o.Intent.Key}; {b.Listener.Name} wins");
        }
        else if (ev.Id == EngineIds.Start && hostModes.ContainsKey(EngineIds.Shell))
            Emit(Intent.Of(EngineIds.Shell, ("reason", "no mod enters a mode at engine.start")).WithEmitter(IntentTable.Engine));
    }

    static bool Beats(IntentListener a, IntentListener b) =>
        a.Conditional != b.Conditional ? a.Conditional : a.Order > b.Order;

    Intent? Produce(IntentListener l, Intent args)
    {
        if (l.Emit is not null)
        {
            var target = table!.Resolve(l.Emit);
            var ps = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in args.Params)
                if (target is null || target.Open || target.Param(name) is not null) ps[name] = value;
            foreach (var (name, value) in l.Set) ps[name] = value;
            return new Intent(l.Emit, ps, l.Owner);
        }
        return (Invoke(l.Owner, l.Method!, args) as Intent)?.WithEmitter(l.Owner);
    }

    object? Invoke(string owner, MethodInfo m, Intent args)
    {
        object? target = m.IsStatic ? null : objects!.Shared(owner, m.DeclaringType!);
        var ps = m.GetParameters();
        object?[] a = ps.Length == 0 ? Array.Empty<object?>()
            : ps[0].ParameterType == typeof(Intent) ? new object?[] { args }
            : new[] { IntentParams.Create(ps[0].ParameterType, args) };
        return m.Invoke(target, a);
    }

    static string Unwrap(Exception e)
    {
        var x = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
        return $"{x.GetType().Name}: {x.Message}";
    }

    void Enter(IntentDeclaration decl, Intent args)
    {
        if (decl.Id != EngineIds.Shell && Gate is { } gate && !gate(decl.Id, MapOf(decl, args) ?? mapAbove, args)) return;
        for (int i = overlays.Count - 1; i >= 0; i--)
            if (!overlays[i].Decl.Keep) CloseAt(i);
        Leave();
        Mode mode;
        try
        {
            mode = hostModes.TryGetValue(decl.Id, out var make) ? make()
                : (Mode)objects!.Create(decl.Owner, decl.Class ?? throw new InvalidOperationException($"{decl.Id} has no code"));
            mode.Attach(decl.Id, decl.Owner, Emitter(decl.Owner), this);
            mode.View = mode.Begin(args);
        }
        catch (Exception e)
        {
            host.LogError($"intents: the mode {decl.Id} of {decl.Owner} failed to enter: {Unwrap(e)}");
            if (decl.Id != EngineIds.Shell && hostModes.ContainsKey(EngineIds.Shell) && table?.Find(EngineIds.Shell) is { } shell)
                Enter(shell, Intent.Of(EngineIds.Shell, ("reason", $"the mode {decl.Id} failed: {Unwrap(e)}")));
            return;
        }
        current = mode;
        currentDecl = decl;
        host.ShowMode(mode);
    }

    // the map the mode or overlay would enter: asked on an object of its own, since the one entered is made after the running mode is left
    MapUse? MapOf(IntentDeclaration decl, Intent args)
    {
        if (decl.Class is not { } type || !typeof(IMapMode).IsAssignableFrom(type)) return null;
        try { return ((IMapMode)objects!.Create(decl.Owner, type)).MapOf(args); }
        catch (Exception e)
        {
            // the mode reports what it cannot read itself
            host.LogError($"intents: {decl.Id} cannot say which map it enters: {Unwrap(e)}");
            return null;
        }
    }

    void Leave()
    {
        if (current is null) return;
        try { current.End(); }
        catch (Exception e) { host.LogError($"intents: the mode {currentDecl?.Id} failed to exit: {Unwrap(e)}"); }
        host.Remove(current);
        current.View = null;
        current = null;
        currentDecl = null;
    }

    void Open(IntentDeclaration decl, Intent args)
    {
        if (Gate is { } gate && decl.Class is { } type && typeof(IMapMode).IsAssignableFrom(type))
        {
            var map = MapOf(decl, args);
            mapAbove = null;
            if (!gate(decl.Id, map, args)) return;
        }
        int at = overlays.FindIndex(o => o.Decl.Id == decl.Id);
        if (at >= 0)
        {
            var open = overlays[at].View;
            try { open.Reopen(args); }
            catch (Exception e) { host.LogError($"intents: the overlay {decl.Id} failed to reopen: {Unwrap(e)}"); }
            overlays.RemoveAt(at);
            overlays.Add((open, decl));
            host.RaiseOverlay(open);
            return;
        }
        Overlay overlay;
        try
        {
            overlay = hostOverlays.TryGetValue(decl.Id, out var make) ? make()
                : (Overlay)objects!.Create(decl.Owner, decl.Class ?? throw new InvalidOperationException($"{decl.Id} has no code"));
            overlay.Attach(decl.Id, decl.Owner, Emitter(decl.Owner), this);
            overlay.View = overlay.Begin(args);
        }
        catch (Exception e)
        {
            host.LogError($"intents: the overlay {decl.Id} of {decl.Owner} failed to open: {Unwrap(e)}");
            return;
        }
        overlays.Add((overlay, decl));
        host.ShowOverlay(overlay, decl.Modal);
    }

    /// <summary>
    /// An overlay's own close: queued as <c>engine.close</c>, so the view is not freed inside its own button's signal.
    /// </summary>
    internal void Close(Overlay overlay) => Emit(Intent.Of(EngineIds.Close, ("overlay", overlay.Id)).WithEmitter(overlay.Owner));

    void CloseAt(int i)
    {
        var (view, decl) = overlays[i];
        overlays.RemoveAt(i);
        try { view.End(); }
        catch (Exception e) { host.LogError($"intents: the overlay {decl.Id} failed to close: {Unwrap(e)}"); }
        host.Remove(view);
        view.View = null;
    }

    void Run(IntentDeclaration decl, Intent args)
    {
        try
        {
            if (hostHandlers.TryGetValue(decl.Id, out var run)) run(args);
            else if (decl.Id == EngineIds.Close)
            {
                int at = overlays.FindIndex(o => o.Decl.Id == args.String("overlay"));
                if (at >= 0) CloseAt(at);
            }
            else if (decl.Method is { } m) Invoke(decl.Owner, m, args);
            else host.LogError($"intents: the handler {decl.Id} has no code");
        }
        catch (Exception e) { host.LogError($"intents: the handler {decl.Id} of {decl.Owner} failed: {Unwrap(e)}"); }
    }
}
