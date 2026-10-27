namespace Sadk.Engine.Intents;

/// <summary>
/// A mode: replaces the current mode (exactly one at a time). On a class deriving from <c>Mode</c> or <c>Mode&lt;TParams&gt;</c>;
/// the parameters are <c>TParams</c>'s constructor parameters. <c>Replaces</c> routes another mod's intent here.
/// </summary>
/// <remarks>
/// <para>
/// The C# form of a mod's intents (docs/remake/mods.md §11a): each attribute becomes an element of the mod's intents document,
/// next to what its `intents.xml` writes, before the documents of all mods are merged and patched. Both forms are equal; the same
/// id twice within one mod is a load error.
/// </para>
/// </remarks>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ModeAttribute : Attribute
{
    public ModeAttribute(string id) => Id = id;
    public string Id { get; }
    public string? Replaces { get; set; }
}

/// <summary>
/// An overlay: opens over the current mode and closes with it unless <c>Keep</c>; <c>Modal</c> blocks the input to everything
/// below. On a class deriving from <c>Overlay</c> or <c>Overlay&lt;TParams&gt;</c>.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class OverlayAttribute : Attribute
{
    public OverlayAttribute(string id) => Id = id;
    public string Id { get; }
    public string? Replaces { get; set; }
    public bool Modal { get; set; }
    public bool Keep { get; set; }
}

/// <summary>
/// A handler: a command with one doer and no view. On a method taking nothing, an <c>Intent</c> (any parameters) or a
/// parameter record; an instance method runs on the mod's one object of its class (the entry point when it is that
/// class).
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class HandlerAttribute : Attribute
{
    public HandlerAttribute(string id) => Id = id;
    public string Id { get; }
    public string? Replaces { get; set; }
}

/// <summary>
/// An event: something that happened, with no target of its own; listeners react to it. On the record that carries
/// its parameters (<c>Intents.Emit(new MatchEnded(...))</c>).
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EventAttribute : Attribute
{
    public EventAttribute(string id) => Id = id;
    public string Id { get; }
}

/// <summary>
/// A listener: when <c>Event</c> is emitted and <c>When</c> holds (<c>name=value;name!=value</c>), it emits <c>Emit</c> with the event's
/// parameters the target declares plus <c>Set</c> (<c>"name=value"</c>). On a method it runs the method instead, which takes
/// nothing, the event's <c>Intent</c> or its record, and returns nothing or the <c>Intent</c> to emit. On the assembly it is
/// pure wiring. <c>Id</c> is optional: only for other mods and reports to name it.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class OnAttribute : Attribute
{
    public OnAttribute(string @event) => Event = @event;
    public string Event { get; }
    public string? Id { get; set; }
    public string? When { get; set; }
    public string? Emit { get; set; }
    public string[]? Set { get; set; }
}

/// <summary>
/// A route: <c>Key</c> goes to <c>To</c> instead of its own target (a mode, overlay or handler). A later mod's route of the
/// same key replaces an earlier one.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class RouteAttribute : Attribute
{
    public RouteAttribute(string key, string to)
    {
        Key = key;
        To = to;
    }

    public string Key { get; }
    public string To { get; }
}
