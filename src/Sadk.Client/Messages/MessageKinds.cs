using System.Runtime.CompilerServices;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Presentation.Audio;

namespace Core.Game.Rendering.Messages;

/// <summary>
/// How the message list shows the messages of one type (<see cref="Sadk.Engine.Simulation.MessagePosted.Type"/>, the original's
/// <c>NPlayer::Message +0x7c</c>), an entry of <see cref="MessageKinds.Registry"/>: the row's icon (<c>Messages::SetupSlot</c>
/// S 005f75a0), the interface sound and the minimap symbol of a new message (<c>PollNewMessages</c> S 005f73e0) and the entry of
/// the filter drop-down <c>cbMessages</c> that hides it (<c>Game::LoadFromXml</c> S 005ecaf0, <c>OnFilterButtonToggled</c>
/// S 005f8e80). The list shows a message only when a kind of its type is registered (the original's list leaves out every
/// type above 8, <c>RebuildFilteredList</c> S 005f85b0), so the type of a mod's own messages needs a kind of the mod's.
/// </summary>
/// <param name="Type">the message type the kind shows</param>
[ModApi(Since = "0.4")]
public sealed record MessageKind(int Type)
{
    /// <summary>
    /// The texture of the row's icon, a name under the interface's textures (<c>UiLayout.TexturePath</c>):
    /// the original's <c>ui_ingame5</c> for every type.
    /// </summary>
    public string IconTexture { get; init; } = MessageKinds.IconTexture;

    /// <summary>
    /// The icon's rectangle in <see cref="IconTexture"/>, in pixels: the original's 40 × 37 at y 800 with an x per type.
    /// </summary>
    public Rect2 Icon { get; init; } = MessageKinds.IconAt(80);

    /// <summary>
    /// The interface sound's role (or a sound's name) a new message of the type plays (<see cref="UiSounds"/>):
    /// <see cref="UiSounds.Message0"/> unless the kind says otherwise.
    /// </summary>
    public string Sound { get; init; } = UiSounds.Message0;

    /// <summary>
    /// The kind of the minimap symbol a new message with a cell puts there (<see cref="Minimap.MinimapSymbols"/>): 0 the
    /// original's plain symbol.
    /// </summary>
    public int MinimapSymbol { get; init; }

    /// <summary>
    /// The index of the <c>cbMessages</c> entry whose switch hides the type, or null for none: the type is then always listed
    /// (the original's types 0 and 8, the letters).
    /// </summary>
    public int? FilterEntry { get; init; }
}

/// <summary>
/// The kinds of player messages (<see cref="MessageKind"/>, docs/remake/mods.md §14.5): core.game registers the original's
/// types 0 to 8 under <c>core.game.message.*</c> (<see cref="Register"/>), the rules of <c>Messages::SetupSlot</c> S 005f75a0,
/// <c>PollNewMessages</c> S 005f73e0 and <c>Game::LoadFromXml</c> S 005ecaf0 as entries. A mod gives its own type a look, or
/// replaces the look of a base type under its name:
/// <code><![CDATA[
/// ctx.Register(MessageKinds.Registry, "mymod.message.trade",
///     new MessageKind(0x4d01) { IconTexture = "mymod_icons", Icon = new Rect2(0, 0, 40, 37), MinimapSymbol = 1 });
/// ctx.Wrap(MessageKinds.Registry, MessageKinds.Military, k => k with { Sound = UiSounds.Message0 });
/// ]]></code>
/// Two entries of one type: the later in the registry's listing shows it. The list resolves the kinds once per registry
/// snapshot into a table by type.
/// </summary>
[ModApi(Since = "0.4")]
public static class MessageKinds
{
    /// <summary>
    /// The message kinds by name.
    /// </summary>
    public static readonly RegistryKey<MessageKind> Registry = new("core.game.messageKinds");

    /// <summary>
    /// The texture of the original's row icons (S 005f75a0).
    /// </summary>
    public const string IconTexture = "ui_ingame5";

    /// <summary>
    /// The names of the original's types: 0 (no type), 1 to 7 the filter's entries <c>!Military</c>, <c>!Scholar</c>,
    /// <c>!Economic</c>, <c>!Sacrifice</c>, <c>!Chest</c>, <c>!Navy</c>, <c>!Misc</c> (<c>menuingame.xml &lt;cbMessages&gt;</c>
    /// <c>string0..6</c>), 8 the letters.
    /// </summary>
    public const string None = "core.game.message.none", Military = "core.game.message.military", Scholar = "core.game.message.scholar",
        Economic = "core.game.message.economic", Sacrifice = "core.game.message.sacrifice", Chest = "core.game.message.chest",
        Navy = "core.game.message.navy", Misc = "core.game.message.misc", Letter = "core.game.message.letter";

    /// <summary>
    /// The original's icon of a row at <paramref name="x"/> in <see cref="IconTexture"/> (S 005f75a0: y 800, 40 × 37).
    /// </summary>
    public static Rect2 IconAt(float x) => new(x, 800, 40, 37);

    /// <summary>
    /// Registers the original's nine kinds for <paramref name="to"/> (core.game's client entry point; a test or a tool without a
    /// client mod set for an owner of its choice). The icon's x of the types 1..8 is 240, 280, 360, 160, 200, 320, 80, 0, of any
    /// other 80 (S 005f75a0); type 1 sounds <see cref="UiSounds.Message1"/> (<c>uiMessage1</c>), every other
    /// <see cref="UiSounds.Message0"/>; types 1 and 5 put the minimap symbol of their own number, every other 0 (S 005f73e0); the
    /// filter's entry <c>i</c> carries the user data <c>i + 1</c> (S 005ecaf0), so the types 1..7 have the entries 0..6 and the
    /// types 0 and 8 none.
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register(Registry, None, new MessageKind(0));
        to.Register(Registry, Military, new MessageKind(1) { Icon = IconAt(240), Sound = UiSounds.Message1, MinimapSymbol = 1, FilterEntry = 0 });
        to.Register(Registry, Scholar, new MessageKind(2) { Icon = IconAt(280), FilterEntry = 1 });
        to.Register(Registry, Economic, new MessageKind(3) { Icon = IconAt(360), FilterEntry = 2 });
        to.Register(Registry, Sacrifice, new MessageKind(4) { Icon = IconAt(160), FilterEntry = 3 });
        to.Register(Registry, Chest, new MessageKind(5) { Icon = IconAt(200), MinimapSymbol = 5, FilterEntry = 4 });
        to.Register(Registry, Navy, new MessageKind(6) { Icon = IconAt(320), FilterEntry = 5 });
        to.Register(Registry, Misc, new MessageKind(7) { Icon = IconAt(80), FilterEntry = 6 });
        to.Register(Registry, Letter, new MessageKind(8) { Icon = IconAt(0) });
    }

    /// <summary>
    /// The kind that shows <paramref name="type"/> in the current scope, or null: no kind, so the list leaves such messages out.
    /// </summary>
    public static MessageKind? Of(int type) => Resolved().ByType.GetValueOrDefault(type);

    /// <summary>
    /// The type whose kind's filter entry is <paramref name="entry"/> (a <c>cbMessages</c> entry's index), or null.
    /// </summary>
    public static int? TypeOfFilterEntry(int entry) => Resolved().ByEntry.TryGetValue(entry, out int type) ? type : null;

    sealed class Table
    {
        public readonly Dictionary<int, MessageKind> ByType = new();
        public readonly Dictionary<int, int> ByEntry = new();
    }

    // the kinds of a snapshot of the registry, by type and by filter entry: made once per snapshot, so the list's lookups take
    // no lock and allocate nothing
    static readonly ConditionalWeakTable<object, Table> tables = new();

    static Table Resolved()
    {
        var entries = RegistrySet.Current.Get(Registry).Entries;
        return tables.GetValue(entries, static list =>
        {
            var t = new Table();
            foreach (var e in (IReadOnlyList<RegistryEntry<MessageKind>>)list) t.ByType[e.Value.Type] = e.Value;
            foreach (var k in t.ByType.Values)
                if (k.FilterEntry is int i) t.ByEntry[i] = k.Type;
            return t;
        });
    }
}
