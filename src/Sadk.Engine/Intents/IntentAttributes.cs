namespace Sadk.Engine.Intents;

// The C# form of a mod's intents (docs/remake/mods.md §11a): each attribute becomes an element of the mod's intents
// document, next to what its `intents.xml` writes, before the documents of all mods are merged and patched. Both
// forms are equal; the same id twice within one mod is a load error.

/// A mode: replaces the current mode (exactly one at a time). On a class deriving from `Mode` or `Mode<TParams>`;
/// the parameters are `TParams`'s constructor parameters. `Replaces` routes another mod's intent here.
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ModeAttribute : Attribute
{
    public ModeAttribute(string id) => Id = id;
    public string Id { get; }
    public string? Replaces { get; set; }
}

/// An overlay: opens over the current mode and closes with it unless `Keep`; `Modal` blocks the input to everything
/// below. On a class deriving from `Overlay` or `Overlay<TParams>`.
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class OverlayAttribute : Attribute
{
    public OverlayAttribute(string id) => Id = id;
    public string Id { get; }
    public string? Replaces { get; set; }
    public bool Modal { get; set; }
    public bool Keep { get; set; }
}

/// A handler: a command with one doer and no view. On a method taking nothing, an `Intent` (any parameters) or a
/// parameter record; an instance method runs on the mod's one object of its class (the entry point when it is that
/// class).
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class HandlerAttribute : Attribute
{
    public HandlerAttribute(string id) => Id = id;
    public string Id { get; }
    public string? Replaces { get; set; }
}

/// An event: something that happened, with no target of its own; listeners react to it. On the record that carries
/// its parameters (`Intents.Emit(new MatchEnded(...))`).
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EventAttribute : Attribute
{
    public EventAttribute(string id) => Id = id;
    public string Id { get; }
}

/// A listener: when `Event` is emitted and `When` holds (`name=value;name!=value`), it emits `Emit` with the event's
/// parameters the target declares plus `Set` (`"name=value"`). On a method it runs the method instead, which takes
/// nothing, the event's `Intent` or its record, and returns nothing or the `Intent` to emit. On the assembly it is
/// pure wiring. `Id` is optional: only for other mods and reports to name it.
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

/// A route: `Key` goes to `To` instead of its own target (a mode, overlay or handler). A later mod's route of the
/// same key replaces an earlier one.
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
