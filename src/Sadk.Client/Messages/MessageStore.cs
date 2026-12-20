using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.Messages;

/// <summary>
/// One player message as the message list keeps it (<c>NPlayer::Message</c>, 0x80 bytes, players-victory.md §2.7): an id, the
/// remaining time (<c>+0x18</c>, 600 for a new message), the cell it points at (<c>+0x1c</c>; <see cref="MapPos.None"/> for
/// none), the text key (<c>+0x24</c>), the argument (<c>+0x5c</c>, a name the list looks up as well), the read flag
/// (<c>+0x78</c>) and the type 1..8 (<c>+0x7c</c>).
/// </summary>
public sealed class PlayerMessage
{
    public required long Id { get; init; }
    public required string Key { get; init; }

    /// <summary>
    /// The second text (<c>+0x40</c>): kept from a loaded save and written back; the remake's posts leave it empty.
    /// </summary>
    public string Key2 { get; init; } = "";

    public string Arg { get; init; } = "";
    public required int Type { get; init; }
    public MapPos Cell { get; init; } = MapPos.None;
    public float TimeRemaining { get; set; } = MessageStore.Lifetime;
    public bool Read { get; set; }

    /// <summary>
    /// The message points at a cell (the original's <c>x ≠ −1</c>).
    /// </summary>
    public bool HasCell => !Cell.IsNone && Cell.X >= 0 && Cell.Y >= 0;
}

/// <summary>
/// The local player's message store (<c>NPlayer::Messages</c>, players-victory.md §2.7, §3.9; hud-panels.md §3.5): the
/// simulation posts <see cref="MessagePosted"/> events and the presentation keeps the list for its local player
/// (sim-boundary.md §5.1; the remake's player has no message store of its own). A post appends a new message at the end
/// (<c>Messages::AddWithPosition</c> S 005c2360: no limit, oldest first); a post with <see cref="MessagePosted.Refresh"/> first
/// looks for a message of the same type, key and argument within hex distance &lt; <see cref="MessagePosted.RefreshDistance"/>
/// of the cell (1 for most posters, 7 for a geologist's find, S 0077b2f0) and only resets its time to 600
/// (<c>PlayerMessages_SendOrRefreshToPlayer</c> S 005c0270, <c>Timer_ResetTo600AndRegister</c> S 005c0230; the listed message
/// keeps its cell; <see cref="MessagePosted.MatchKeyOnly"/> leaves the argument out of the match); a post with
/// <see cref="MessagePosted.UnlessPending"/> is dropped when such a message is there. <see cref="RemoveExpired"/> removes the
/// messages whose time is ≤ 0 (<c>Messages::RemoveExpired</c> S 005c1c10), <see cref="Remove"/> one by id (<c>RemoveById</c> S 005c1ad0, the right
/// click).
/// <para>
/// The time: the original subtracts the frame's real time once per logic tick (<c>Messages::UpdateTimers</c> in
/// <c>Player::Update</c> S 005bf8a0), so a message lives longer the higher the frame rate and the slower the game runs
/// (players-victory.md §8). The remake subtracts the tick's simulated time per tick (<see cref="Tick"/>; 0.1 s at the
/// original's tick), so a message lives 600 s of game time [the remake's own: the original's rule depends on the frame
/// rate and cannot be reproduced].
/// </para>
/// <para>
/// The list is the only memory of what was reported: a refreshing post (a geologist's find within 6 cells of a listed
/// <c>!Found Resource</c> of the same good) adds nothing while the matching message is listed.
/// </para>
/// <para>
/// The original saves every player's list with the player (<c>NPlayer::Messages::Store</c> S 005c1900, <c>Load</c> S 005c2520:
/// the letters, type 8, left out on load). The remake's save adapter (sim-boundary.md §7, §9) takes the list from
/// <see cref="Archive"/> and a load gives it back through <see cref="Restore"/>, times and ids included, so a refreshing post
/// after a load still finds the message it refreshed before.
/// </para>
/// </summary>
public sealed class MessageStore
{
    /// <summary>
    /// A new or refreshed message's time (600.0, <c>0x44160000</c> in S 005c0270).
    /// </summary>
    public const float Lifetime = 600f;

    /// <summary>
    /// The types the list knows (1..8); a type ≥ 9 is never listed (S 005f85b0).
    /// </summary>
    public const int TypeCount = 9;

    readonly List<PlayerMessage> messages = new();
    long nextId = 1;

    /// <summary>
    /// The messages, oldest first.
    /// </summary>
    public IReadOnlyList<PlayerMessage> Messages => messages;

    public int Count => messages.Count;

    /// <summary>
    /// A message was added (the listener's "added" callback, slot 1).
    /// </summary>
    public event Action<PlayerMessage>? Added;

    /// <summary>
    /// A message's time was reset by a refresh (the listener's "updated" callback).
    /// </summary>
    public event Action<PlayerMessage>? Refreshed;

    /// <summary>
    /// The list was replaced by a loaded one (<see cref="Restore"/>).
    /// </summary>
    public event Action? Restored;

    /// <summary>
    /// Takes a posted message: refreshes a matching one when the post asks for it, leaves a matching one alone for a post
    /// <see cref="MessagePosted.UnlessPending"/>, else appends a new one. A post with <see cref="MessagePosted.TextFormat"/> is
    /// added with the composed text (<see cref="ComposedText"/>) as its key and no argument.
    /// </summary>
    public PlayerMessage Post(MessagePosted m)
    {
        if (m.TextFormat is not null) m = m with { MessageKey = ComposedText(m), Args = Array.Empty<string>(), TextFormat = null };
        var arg = m.Args.Count > 0 ? m.Args[0] : "";
        if ((m.Refresh || m.UnlessPending) && FindNear(m) is { } found)
        {
            if (!m.Refresh) return found;
            found.TimeRemaining = Lifetime;
            Refreshed?.Invoke(found);
            return found;
        }
        var msg = new PlayerMessage { Id = nextId++, Key = m.MessageKey, Arg = arg, Type = m.Type, Cell = m.Cell };
        messages.Add(msg);
        Added?.Invoke(msg);
        return msg;
    }

    /// <summary>
    /// The text of a post with <see cref="MessagePosted.TextFormat"/>: the format with the key's text in the local language
    /// (<c>Localization::GetTextCStr</c>, <see cref="Locale.FetchMap"/>) and the arguments, as the original's stringstream builds
    /// it (S 00535b90 for the <c>!DEFEAT</c> letter).
    /// </summary>
    public static string ComposedText(MessagePosted m) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, m.TextFormat ?? "{0}",
            new object[] { Locale.FetchMap(m.MessageKey) }.Concat(m.Args).ToArray());

    /// <summary>
    /// <c>Messages::FindMatchingWithArg</c> S 005c1e40 for a post: the first listed message, oldest first, of the post's type,
    /// key and argument whose cell lies at a hex distance below the post's <see cref="MessagePosted.RefreshDistance"/>
    /// (<see cref="MessagePosted.Refreshes"/>: distance 1 is the same cell; two messages without a cell lie at distance 0).
    /// </summary>
    public PlayerMessage? FindNear(MessagePosted post)
    {
        foreach (var m in messages)
            if (post.Refreshes(m.Type, m.Key, m.Arg, m.Cell)) return m;
        return null;
    }

    /// <summary>
    /// One simulated tick of <paramref name="seconds"/>: every message's time falls by it.
    /// </summary>
    public void Tick(float seconds)
    {
        foreach (var m in messages) m.TimeRemaining -= seconds;
    }

    /// <summary>
    /// Removes the messages whose time ran out (≤ 0); whether any went.
    /// </summary>
    public bool RemoveExpired() => messages.RemoveAll(m => !(m.TimeRemaining > 0f)) > 0;

    /// <summary>
    /// Removes one message (the row's right click); whether it was there.
    /// </summary>
    public bool Remove(long id) => messages.RemoveAll(m => m.Id == id) > 0;

    /// <summary>
    /// <c>RebuildFilteredList</c> S 005f85b0: the messages whose type is below 9 and whose filter is on, in store order.
    /// </summary>
    public List<PlayerMessage> Filtered(IReadOnlyList<bool> filter) =>
        messages.Where(m => m.Type >= 0 && m.Type < TypeCount && m.Type < filter.Count && filter[m.Type]).ToList();

    /// <summary>
    /// The read flag of a message (the row's left click).
    /// </summary>
    public void MarkRead(long id)
    {
        foreach (var m in messages)
            if (m.Id == id) m.Read = true;
    }

    public void Clear() => messages.Clear();

    /// <summary>
    /// The list as the save keeps it (<c>NPlayer::Message::Store</c> S 005c0300), oldest first.
    /// </summary>
    public IReadOnlyList<SavedMessage> Archive() =>
        messages.Select(m => new SavedMessage(m.TimeRemaining, m.Cell, m.Key, m.Key2, m.Type, m.Read, m.Id, m.Arg)).ToList();

    /// <summary>
    /// The list replaced by a loaded one (<c>NPlayer::Messages::Load</c> S 005c2520: cleared, then the save's messages in order,
    /// without the letters, which <see cref="MessagesLoaded"/> already left out); the ids go on after the highest loaded one.
    /// No <see cref="Added"/>: the original's load pushes the messages into the vector without its listener (no sound, no
    /// minimap symbol).
    /// </summary>
    /// <param name="saved">the messages, oldest first</param>
    /// <param name="letters">the letters too: the remake's, for a network match's list carried over its own resync (the view built
    /// again from the host's world, docs/remake/multiplayer.md §5), where nothing was loaded and the letters of the desync belong</param>
    public void Restore(IEnumerable<SavedMessage> saved, bool letters = false)
    {
        messages.Clear();
        foreach (var m in saved)
        {
            if (m.Type == SavedMessage.LetterType && !letters) continue;
            var msg = new PlayerMessage
            {
                Id = m.Id, Key = m.Key, Key2 = m.Key2, Arg = m.Arg, Type = m.Type, Cell = m.Cell, TimeRemaining = m.TimeRemaining,
                Read = m.Read,
            };
            messages.Add(msg);
            if (m.Id >= nextId) nextId = m.Id + 1;
        }
        Restored?.Invoke();
    }
}

/// <summary>
/// The save adapter of one machine's message list (<see cref="IMessageArchive"/>, sim-boundary.md §7): the local player's
/// list from its store; every other player's list as the world was loaded with it.
/// </summary>
public sealed class LocalMessageArchive(MessageStore store, int localPlayer) : IMessageArchive
{
    /// <inheritdoc/>
    public IReadOnlyList<SavedMessage>? MessagesOf(int player) => player == localPlayer ? store.Archive() : null;
}

/// <summary>
/// What the message list shows (<c>nMenu::Messages</c>, hud-panels.md §2.6, §3.5): the nine filter bytes (all on), the
/// filtered list, the scroll index over a window of seven rows with "stick to the newest" (on when the list is attached,
/// S 005f8fa0), and the rows shown (<c>Messages::Refresh</c> S 005f8b90, <c>RebuildSlots</c> S 005f82b0).
/// </summary>
public sealed class MessageListModel
{
    /// <summary>
    /// The rows filled (the panel has eight slot widgets and fills seven, S 005f82b0).
    /// </summary>
    public const int Rows = 7;

    readonly MessageStore store;
    readonly bool[] filter = Enumerable.Repeat(true, MessageStore.TypeCount).ToArray();
    List<PlayerMessage> filtered = new();

    public MessageListModel(MessageStore store) => this.store = store;

    /// <summary>
    /// The filter byte per type (S 005f8e80 writes the byte of the toggled entry's type).
    /// </summary>
    public IReadOnlyList<bool> Filter => filter;

    /// <summary>
    /// The first row's index in the filtered list.
    /// </summary>
    public int ScrollIndex { get; private set; }

    /// <summary>
    /// The window follows the newest message (set by "last" and by scrolling down to the end, cleared by scrolling up).
    /// </summary>
    public bool StickToNewest { get; private set; } = true;

    public IReadOnlyList<PlayerMessage> FilteredMessages => filtered;

    /// <summary>
    /// <c>Messages::Refresh</c> S 005f8b90: the filtered list again; with stick the index goes to <c>count − 7</c>; it is then
    /// clamped to <c>0 .. count − 7</c> (0 below seven messages).
    /// </summary>
    public void Refresh()
    {
        filtered = store.Filtered(filter);
        shown = null;
        int count = filtered.Count;
        if (StickToNewest) ScrollIndex = count - Rows;
        if (ScrollIndex < 0 || count < Rows) ScrollIndex = 0;
        else if (ScrollIndex > count - Rows) ScrollIndex = count - Rows;
    }

    /// <summary>
    /// The rows shown: up to seven messages from the scroll index.
    /// </summary>
    public IReadOnlyList<PlayerMessage> Shown => shown ??= filtered.Skip(ScrollIndex).Take(Rows).ToList();

    // the rows shown, made once after each Refresh (the only place the filtered list and the scroll index change): the list
    // view reads them every frame
    List<PlayerMessage>? shown;

    /// <summary>
    /// <c>down</c> is shown while rows lie below the window, <c>up</c> while rows lie above it.
    /// </summary>
    public bool CanScrollDown => ScrollIndex < filtered.Count - Rows;

    public bool CanScrollUp => ScrollIndex > 0;

    /// <summary>
    /// <c>up</c> pressed (S 005f86a0): one row up, stick off.
    /// </summary>
    public void ScrollUp()
    {
        ScrollIndex--;
        StickToNewest = false;
        Refresh();
    }

    /// <summary>
    /// <c>down</c> pressed: one row down; stick on when the window reaches the end.
    /// </summary>
    public void ScrollDown()
    {
        ScrollIndex++;
        if (ScrollIndex == filtered.Count - Rows) StickToNewest = true;
        Refresh();
    }

    /// <summary>
    /// <c>last</c> clicked: to the newest, stick on.
    /// </summary>
    public void Last()
    {
        StickToNewest = true;
        Refresh();
    }

    /// <summary>
    /// <c>OnFilterButtonToggled</c> S 005f8e80: a type's filter on or off; the list again when it changed.
    /// </summary>
    public void SetFilter(int type, bool on)
    {
        if (type < 0 || type >= filter.Length || filter[type] == on) return;
        filter[type] = on;
        Refresh();
    }

    /// <summary>
    /// A row's opacity (S 005f86a0): <c>alphaMin + (1 − alphaMin) × timeRemaining / 600</c>.
    /// </summary>
    public static float RowAlpha(PlayerMessage m, float alphaMin) => alphaMin + (1f - alphaMin) * m.TimeRemaining / MessageStore.Lifetime;
}

/// <summary>
/// The message list's rules per type (ingame-ui.md §2.10; <c>Messages::SetupSlot</c> S 005f75a0, <c>PollNewMessages</c>
/// S 005f73e0): the row icon's x in <c>ui_ingame5</c> (y 800, 40 × 37), the new-message sound and minimap symbol.
/// </summary>
public static class MessageTypes
{
    /// <summary>
    /// The icon texture of the rows.
    /// </summary>
    public const string IconTexture = "ui_ingame5";

    /// <summary>
    /// The icon's source rectangle of a type: x 240, 280, 360, 160, 200, 320, 80, 0 for the types 1..8, 80 for any other;
    /// y 800, 40 × 37 (S 005f75a0).
    /// </summary>
    public static (float X, float Y, float W, float H) Icon(int type) => (type switch
    {
        1 => 240f,
        2 => 280f,
        3 => 360f,
        4 => 160f,
        5 => 200f,
        6 => 320f,
        7 => 80f,
        8 => 0f,
        _ => 80f,
    }, 800f, 40f, 37f);

    /// <summary>
    /// The interface sound's role of a new message of the type (S 005f73e0): <see cref="Sadk.Presentation.Audio.UiSounds.Message1"/>
    /// (<c>uiMessage1</c> in core.game's <c>audio/ui.xml</c>) for type 1, else <see cref="Sadk.Presentation.Audio.UiSounds.Message0"/>
    /// (<c>uiMessage0</c>).
    /// </summary>
    public static string Sound(int type) => type == 1 ? Sadk.Presentation.Audio.UiSounds.Message1 : Sadk.Presentation.Audio.UiSounds.Message0;

    /// <summary>
    /// The minimap symbol of a new message of the type: 1 for type 1, 5 for type 5, else 0 (S 005f73e0).
    /// </summary>
    public static int Symbol(int type) => type switch { 1 => 1, 5 => 5, _ => 0 };

    /// <summary>
    /// The filter entry of a type: the <c>cbMessages</c> item <c>i</c> carries the user data <c>i + 1</c> (S 005ecaf0), so the
    /// seven entries are the types 1..7; types 0 and 8 (letters) have none and are always listed.
    /// </summary>
    public static int? FilterEntry(int type) => type is >= 1 and <= 7 ? type - 1 : null;
}
