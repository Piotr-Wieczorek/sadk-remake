using System.Reflection;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <remarks>
/// <para>
/// Triggers: what the script waits for. A trigger is kept by the name of the method it calls, never by a piece of code: a save writes
/// the name, the loaded match finds the method again, and the same name cancels it. So a method of the script is given
/// (<c>After(60, SendHelp)</c>), and a lambda is refused, at compile time and here.
/// </para>
/// </remarks>
public abstract partial class MapScript
{
    /// <summary>
    /// The running triggers in the order they were asked for, which is the order they run in within a tick.
    /// </summary>
    [Saved(Name = "core.triggers")]
    List<MapScriptTrigger> triggers = new();

    /// <summary>
    /// Calls <paramref name="then"/> once, after some seconds of the match's time.
    /// </summary>
    /// <param name="seconds">seconds at normal speed; a tenth is the least</param>
    /// <param name="then">a method of the script, by its name</param>
    public void After(float seconds, Action then) => AfterTicks(TicksOf(seconds), then);

    /// <summary>
    /// <see cref="After(float, Action)"/> with a number for the method: the player, the wave, the step it is about.
    /// </summary>
    public void After(float seconds, Action<int> then, int number) => Start(TriggerKind.Once, then, TicksOf(seconds), number: number);

    /// <summary>
    /// <see cref="After(float, Action)"/> in ticks, ten to a second.
    /// </summary>
    public void AfterTicks(int ticks, Action then) => Start(TriggerKind.Once, then, ticks);

    /// <summary>
    /// Calls <paramref name="then"/> again and again, the first time after <paramref name="seconds"/>, until
    /// <see cref="Cancel(Action)"/>.
    /// </summary>
    public void Every(float seconds, Action then) => EveryTicks(TicksOf(seconds), then);

    /// <summary>
    /// <see cref="Every(float, Action)"/> with a number for the method.
    /// </summary>
    public void Every(float seconds, Action<int> then, int number) => Start(TriggerKind.Again, then, TicksOf(seconds), number: number);

    /// <summary>
    /// <see cref="Every(float, Action)"/> in ticks, ten to a second.
    /// </summary>
    public void EveryTicks(int ticks, Action then) => Start(TriggerKind.Again, then, ticks);

    /// <summary>
    /// Calls <paramref name="then"/> once, as soon as <paramref name="condition"/> is true. The condition is asked after every
    /// tick, so it only looks and changes nothing.
    /// <code><![CDATA[
    /// When(BridgeIsOurs, OpenTheGate);
    /// ...
    /// bool BridgeIsOurs() => OwnerOf(Place("bridge")) == 0;
    /// ]]></code>
    /// </summary>
    public void When(Func<bool> condition, Action then) => Start(TriggerKind.Condition, then, 1, condition: NameOf(condition, "When"));

    /// <summary>
    /// Calls <paramref name="then"/> for every event of the type and of the types derived from it (<c>EntityRemoved</c> also
    /// brings every <c>BuildingRemoved</c>), until <see cref="Cancel(Action)"/>: the events of the simulation
    /// (<see cref="SimEvent"/>), such as <c>BuildingCompleted</c>, <c>BuildingRemoved</c>, <c>PlayerDefeated</c>. The event is
    /// what happened, not a request: it has already been done when the method runs. What the map's own build raises before the
    /// first tick reaches no script.
    /// <code><![CDATA[
    /// On<BuildingCompleted>(SomethingWasBuilt);
    /// ...
    /// void SomethingWasBuilt(BuildingCompleted e) { if (World.Building(e.Id) is { } b && b.Is("castle")) ... }
    /// ]]></code>
    /// </summary>
    public void On<T>(Action<T> then) where T : SimEvent
    {
        Start(TriggerKind.Event, then, 0);
        Script.Listen(typeof(T));
    }

    /// <summary>
    /// Ends every trigger that calls the method, whatever it waits for; nothing when none does.
    /// </summary>
    public void Cancel(Action method) => CancelNamed(NameOf(method, "Cancel"));

    /// <inheritdoc cref="Cancel(Action)"/>
    public void Cancel(Action<int> method) => CancelNamed(NameOf(method, "Cancel"));

    /// <inheritdoc cref="Cancel(Action)"/>
    public void Cancel<T>(Action<T> method) where T : SimEvent => CancelNamed(NameOf(method, "Cancel"));

    /// <summary>
    /// Whether a trigger will still call the method.
    /// </summary>
    public bool IsWaiting(Action method) => triggers.Exists(t => t.Method == NameOf(method, "IsWaiting"));

    /// <inheritdoc cref="IsWaiting(Action)"/>
    public bool IsWaiting(Action<int> method) => triggers.Exists(t => t.Method == NameOf(method, "IsWaiting"));

    void CancelNamed(string method)
    {
        foreach (var t in triggers)
            if (t.Method == method) t.Ended = true;
        triggers.RemoveAll(t => t.Ended);
    }

    void Start(TriggerKind kind, Delegate then, int ticks, int number = 0, string condition = "") =>
        triggers.Add(new MapScriptTrigger
        {
            Kind = kind, Method = NameOf(then, kind.ToString()), Condition = condition, Ticks = Math.Max(1, ticks), Due = World.Tick + Math.Max(1, ticks), Number = number,
        });

    // a method of this script by which a save can name it
    string NameOf(Delegate method, string asked)
    {
        if (method is null) throw new ArgumentNullException(nameof(method));
        if (ReferenceEquals(method.Target, this) && !method.Method.Name.Contains('<')) return method.Method.Name;
        throw new ArgumentException($"{asked} takes a method of the script by its name, as in After(60, SendHelp): a save could not name this one");
    }

    /// <summary>
    /// The timers and conditions of a tick that is over: each trigger that was there when the tick ended, in their order; one
    /// cancelled by an earlier one no longer runs, one asked for now waits for the next tick.
    /// </summary>
    internal void RunTriggers(int tick)
    {
        if (triggers.Count == 0) return;
        foreach (var t in triggers.ToArray())
        {
            if (t.Ended || t.Kind == TriggerKind.Event || !Find(t)) continue;
            if (t.Kind == TriggerKind.Condition)
            {
                bool holds = false;
                if (!Script.Guard(t.Condition, () => holds = t.Test!()) || !holds || t.Ended) continue;
            }
            else if (tick < t.Due) continue;
            // one that a match without its script left behind goes on from now, it does not make up for what it missed
            if (t.Kind == TriggerKind.Again) t.Due = t.Due + t.Ticks > tick ? t.Due + t.Ticks : tick + t.Ticks;
            else
            {
                t.Ended = true;
                triggers.Remove(t);
            }
            Script.Guard(t.Method, () => t.Call!(null));
        }
    }

    /// <summary>
    /// An event to the triggers that wait for its type.
    /// </summary>
    internal void RunEvent(SimEvent e, Type asked)
    {
        // the world hands an event to the subscription of its own type and to those of its base types (EventDispatcher):
        // each subscription runs the triggers that asked for its type, so a trigger runs once per event
        foreach (var t in triggers.ToArray())
            if (!t.Ended && t.Kind == TriggerKind.Event && Find(t) && t.EventType == asked) Script.Guard(t.Method, () => t.Call!(e));
    }

    /// <summary>
    /// After a load: the world told which events the saved triggers wait for, and the triggers whose method the script no longer has
    /// reported and dropped.
    /// </summary>
    internal void RestoreTriggers()
    {
        triggers ??= new();
        foreach (var t in triggers.ToArray())
            if (Find(t) && t.EventType is { } type) Script.Listen(type);
    }

    // the trigger's methods, looked up by name the first time; a script that was changed since the save may lack them
    bool Find(MapScriptTrigger t)
    {
        if (t.Call is not null) return true;
        t.Call = t.Kind == TriggerKind.Event ? EventMethod(t) : PlainMethod(t.Method);
        if (t.Kind == TriggerKind.Condition) t.Test = Method(t.Condition, typeof(Func<bool>)) as Func<bool>;
        if (t.Call is not null && (t.Kind != TriggerKind.Condition || t.Test is not null)) return true;
        string lost = t.Call is null ? t.Method : t.Condition;
        Script.ReportOnce($"lost:{lost}", $"the save waits to call {lost}, which the map's script does not have any more: it is not called");
        t.Ended = true;
        triggers.Remove(t);
        return false;

        Action<SimEvent?>? PlainMethod(string name) =>
            Method(name, typeof(Action)) is Action a ? _ => a() : Method(name, typeof(Action<int>)) is Action<int> b ? _ => b(t.Number) : null;
    }

    const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    IEnumerable<MethodInfo> Methods(string name)
    {
        for (var c = GetType(); c is not null && c != typeof(object); c = c.BaseType!)
            foreach (var m in c.GetMethods(Own))
                if (m.Name == name) yield return m;
    }

    Delegate? Method(string name, Type form) =>
        Methods(name).Select(m => Delegate.CreateDelegate(form, this, m, throwOnBindFailure: false)).FirstOrDefault(d => d is not null);

    Action<SimEvent?>? EventMethod(MapScriptTrigger t)
    {
        var method = Methods(t.Method).FirstOrDefault(m => m.ReturnType == typeof(void) && m.GetParameters() is [var p] && p.ParameterType.IsSubclassOf(typeof(SimEvent)));
        if (method is null) return null;
        t.EventType = method.GetParameters()[0].ParameterType;
        return (Action<SimEvent?>)typeof(MapScript).GetMethod(nameof(Caller), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(t.EventType).Invoke(null, new object[] { this, method })!;
    }

    static Action<SimEvent?> Caller<T>(MapScript script, MethodInfo method) where T : SimEvent
    {
        var call = method.CreateDelegate<Action<T>>(script);
        return e => call((T)e!);
    }
}

/// <summary>
/// What a trigger waits for.
/// </summary>
enum TriggerKind
{
    Once,
    Again,
    Condition,
    Event,
}

/// <summary>
/// One running trigger of a map's script (<see cref="MapScript.After(float, Action)"/> and its kin), saved with the script's state.
/// </summary>
sealed class MapScriptTrigger
{
    [Saved] public TriggerKind Kind;

    /// <summary>
    /// The method of the script it calls, and the one that says whether its condition holds.
    /// </summary>
    [Saved] public string Method = "";
    [Saved] public string Condition = "";

    /// <summary>
    /// The tick after which it runs next, the ticks between two runs, and the number its method gets.
    /// </summary>
    [Saved] public int Due;
    [Saved] public int Ticks;
    [Saved] public int Number;

    // the methods once found, and whether it has run out or was cancelled while the tick's triggers run
    internal Action<SimEvent?>? Call;
    internal Func<bool>? Test;
    internal Type? EventType;
    internal bool Ended;
}
