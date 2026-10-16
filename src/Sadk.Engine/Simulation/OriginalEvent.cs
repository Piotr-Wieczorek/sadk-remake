namespace Sadk.Engine.Simulation;

/// <summary>
/// The original's event classes that carry commands, by their wire tag (game-commands.md §2.2; network-session.md §2.8,
/// the factory <c>NComm_Event_CreateFromStream</c> S 00420540). The three the original never builds for sending
/// (<c>Event4Integer</c>, <c>EventInt64_2Integer</c>, <c>EventInt64_3Integer</c>) are here for reading foreign input.
/// </summary>
public enum OriginalEventClass : uint
{
    EventBase = 0x00000101,
    Event1Integer = 0x11111010,
    Event2Integer = 0x11110202,
    Event3Integer = 0x11113030,
    Event4Integer = 0x11110440,
    EventInt64 = 0x22220101,
    EventInt64_1Integer = 0x22222020,
    EventInt64_2Integer = 0x22220303,
    EventInt64_3Integer = 0x22224040,
    EventData = 0x33331010,
}

/// <summary>
/// How a command with an original id maps to the original's command event (game-commands.md §2.2): the class follows from
/// the record's fields, flattened in order (a nested record such as a cell gives its fields): no field <c>EventBase</c>; one
/// to four 32-bit values <c>Event1Integer</c>..<c>Event4Integer</c> (an <c>int</c>, <c>uint</c>, enum, <c>bool</c>, or a <c>float</c> as its
/// raw bits); a 64-bit id first and up to three 32-bit values <c>EventInt64</c>..<c>EventInt64_3Integer</c>; one <c>byte[]</c>,
/// or one list (array or <c>IReadOnlyList&lt;T&gt;</c>) whose element is made of 32-bit values, <c>EventData</c>. On the wire:
/// the class tag, the type id, the sender's net id and slot, then the values as raw little-endian memory (the 64-bit id low
/// dword first); <c>EventData</c> writes a link id (0), the byte count and the bytes, for a list the elements one after the
/// other with their values in field order (the <c>{good, rank}</c> list of <c>0x20021</c>: 8 bytes per entry, game-commands.md
/// §3.4).
/// </summary>
public sealed class OriginalLayout
{
    OriginalLayout(OriginalEventClass eventClass, IReadOnlyList<OriginalSlot> slots)
    {
        EventClass = eventClass;
        Slots = slots;
    }

    public OriginalEventClass EventClass { get; }
    public IReadOnlyList<OriginalSlot> Slots { get; }

    /// <summary>
    /// The layout of a record's fields; null when they fit no class of the original.
    /// </summary>
    public static OriginalLayout? Of(RecordShape shape)
    {
        if (shape.OriginalSlots() is not { } slots) return null;
        int ints = slots.Count(s => s == OriginalSlot.Int32);
        int longs = slots.Count(s => s == OriginalSlot.Int64);
        int data = slots.Count(s => s == OriginalSlot.Data);
        OriginalEventClass? c = (longs, data, ints) switch
        {
            (0, 0, 0) => OriginalEventClass.EventBase,
            (0, 0, 1) => OriginalEventClass.Event1Integer,
            (0, 0, 2) => OriginalEventClass.Event2Integer,
            (0, 0, 3) => OriginalEventClass.Event3Integer,
            (0, 0, 4) => OriginalEventClass.Event4Integer,
            (1, 0, 0) => OriginalEventClass.EventInt64,
            (1, 0, 1) => OriginalEventClass.EventInt64_1Integer,
            (1, 0, 2) => OriginalEventClass.EventInt64_2Integer,
            (1, 0, 3) => OriginalEventClass.EventInt64_3Integer,
            (0, 1, 0) => OriginalEventClass.EventData,
            _ => null,
        };
        // the 64-bit id comes before any 32-bit value on the wire
        if (c is null || (longs == 1 && slots[0] != OriginalSlot.Int64)) return null;
        return new OriginalLayout(c.Value, slots);
    }
}

/// <summary>
/// A command read from the original's form, with the header fields the session maps to a player: the sender's net id
/// and session slot.
/// </summary>
public sealed record OriginalCommand(CommandType Type, IGameCommand Command, uint SenderNetId, int SenderSlot);
