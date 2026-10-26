namespace Sadk.Engine.Intents;

/// <summary>
/// How a mod emits intents: under its own id, through the game's bus. A mod gets one in its <c>ModContext</c>, its modes
/// and overlays have one as <c>Intents</c>, and a constructor may ask for one.
/// </summary>
[ModApi]
public sealed class IntentEmitter
{
    readonly IntentBus? bus;
    readonly Action<string>? log;

    public string Owner { get; }

    public IntentEmitter(IntentBus? bus, string owner, Action<string>? log = null)
    {
        this.bus = bus;
        Owner = owner;
        this.log = log;
    }

    public void Emit(Intent intent)
    {
        if (bus is null) { log?.Invoke($"[{Owner}] {intent.Key}: no intent bus in this run (headless)"); return; }
        bus.Emit(intent.WithEmitter(Owner));
    }

    public void Emit(string key, params (string Name, object Value)[] parameters) => Emit(Intent.Of(key, parameters));

    public void Emit(string key, IReadOnlyDictionary<string, object> parameters) => Emit(new Intent(key, parameters));

    /// <summary>
    /// An event record (a class with <c>[Event]</c>).
    /// </summary>
    public void Emit(object eventRecord)
    {
        var e = eventRecord.GetType().GetCustomAttributes(typeof(EventAttribute), false).OfType<EventAttribute>().FirstOrDefault()
                ?? throw new ArgumentException($"{eventRecord.GetType().FullName} has no [Event] attribute");
        Emit(new Intent(e.Id, IntentParams.From(eventRecord)));
    }
}

/// <summary>
/// What modes and overlays share: their id, owner and emitter. Mods derive from <c>Mode</c> or <c>Overlay</c>.
/// </summary>
[ModApi]
public abstract class IntentView
{
    private protected IntentView() { }

    public string Id { get; private set; } = "";

    /// <summary>
    /// The mod that declared it (<c>engine</c> for the game's own).
    /// </summary>
    public string Owner { get; private set; } = "";

    protected IntentEmitter Intents { get; private set; } = null!;

    internal IntentBus? Bus { get; private set; }

    /// <summary>
    /// The view the host shows: a Godot <c>Control</c> in the game, null in a headless run.
    /// </summary>
    public object? View { get; internal set; }

    internal void Attach(string id, string owner, IntentEmitter emitter, IntentBus bus)
    {
        Id = id;
        Owner = owner;
        Intents = emitter;
        Bus = bus;
    }

    internal abstract object? Begin(Intent intent);
    internal abstract void End();
}

/// <summary>
/// A mode (docs/remake/mods.md §11a): an exclusive state of the game, such as the main menu, the lobby world or a
/// match. <c>Enter</c> builds its view; the host shows it in place of the previous mode's. A new instance is made for
/// every entry; the constructor may ask for the mod's <c>ModContext</c>, its emitter or its entry point.
/// </summary>
[ModApi]
public abstract class Mode : IntentView
{
    internal sealed override object? Begin(Intent intent) => Enter(intent);
    internal sealed override void End() => Exit();

    public abstract object? Enter(Intent intent);

    /// <summary>
    /// Called before the view is removed.
    /// </summary>
    public virtual void Exit() { }
}

/// <summary>
/// A mode whose parameters are a record.
/// </summary>
[ModApi]
public abstract class Mode<TParams> : Mode where TParams : class
{
    public sealed override object? Enter(Intent intent) => Enter(IntentParams.Create<TParams>(intent));
    protected abstract object? Enter(TParams p);
}

/// <summary>
/// An overlay (mods.md §11a): opens over the current mode, belongs to it and closes when it is left (unless declared
/// <c>keep</c>). Emitting its intent while it is open calls <c>Reopen</c> instead of opening a second one; minimizing is the
/// overlay's own business.
/// </summary>
[ModApi]
public abstract class Overlay : IntentView
{
    internal sealed override object? Begin(Intent intent) => Open(intent);
    internal sealed override void End() => Closed();

    public abstract object? Open(Intent intent);

    /// <summary>
    /// The overlay's intent was emitted again while it is open; the host has already brought it to the front.
    /// </summary>
    public virtual void Reopen(Intent intent) { }

    /// <summary>
    /// Called before the view is removed.
    /// </summary>
    public virtual void Closed() { }

    /// <summary>
    /// Closes this overlay (its own close button).
    /// </summary>
    protected void Close() => Bus?.Close(this);
}

/// <summary>
/// An overlay whose parameters are a record.
/// </summary>
[ModApi]
public abstract class Overlay<TParams> : Overlay where TParams : class
{
    public sealed override object? Open(Intent intent) => Open(IntentParams.Create<TParams>(intent));
    public sealed override void Reopen(Intent intent) => Reopen(IntentParams.Create<TParams>(intent));
    protected abstract object? Open(TParams p);
    protected virtual void Reopen(TParams p) { }
}
