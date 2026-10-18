namespace Sadk.Engine.Simulation;

/// <summary>
/// One player message as the original's save keeps it (<c>NPlayer::Message::Store</c> S 005c0300, <c>Message</c> v2;
/// players-victory.md §7 item 7): the time left (<c>+0x18</c>, float), the cell (<c>+0x1c</c>, a <c>PatternCursor</c>), the text key
/// (<c>+0x24</c>), the second text (<c>+0x40</c>), the type (<c>+0x7c</c>, u32), the read flag (<c>+0x78</c>, u32), the message's
/// own unique id (<c>+8</c>, from the presentation's counter, not the simulation's) and the argument (<c>+0x5c</c>).
/// <para>
/// Messages are presentation state (sim-boundary.md §7, §9): the simulation never reads them; the save adapter
/// (<see cref="IMessageArchive"/>) hands the presentation's lists to the save, and a load gives them back as
/// <see cref="MessagesLoaded"/>.
/// </para>
/// </summary>
/// <param name="TimeRemaining">The seconds left before the message expires (600 when new or refreshed).</param>
/// <param name="Cell">The cell it points at, (−1, −1) for none.</param>
/// <param name="Key">The text key (<c>"!Lost Territory."</c>).</param>
/// <param name="Key2">The second text (kept as read; the remake's messages leave it empty).</param>
/// <param name="Type">The message type 1..8 (8 a letter).</param>
/// <param name="Read">The read flag (a left click on the row).</param>
/// <param name="Id">The message's id.</param>
/// <param name="Arg">The argument (a type's or good's name; empty for none).</param>
public sealed record SavedMessage(float TimeRemaining, MapPos Cell, string Key, string Key2, int Type, bool Read, long Id, string Arg)
{
    /// <summary>
    /// The type of a letter: <c>NPlayer::Messages::Load</c> S 005c2520 reads it and leaves it out of the list.
    /// </summary>
    public const int LetterType = 8;
}

/// <summary>
/// The save adapter of the message lists (sim-boundary.md §7: "the remake's save adapter writes the presentation's message
/// list into the original's <c>Messages</c> record and reads it back, the one place the two meet"): the presentation hands one
/// to <see cref="World.Save(LogicClock, IMessageArchive)"/>, between two ticks, and the player table writes each player's list
/// from it.
/// </summary>
public interface IMessageArchive
{
    /// <summary>
    /// The player's messages, oldest first; null for a player whose list the presentation does not keep (another machine's
    /// player, or no presentation at all), whose list the save then writes as the world was loaded with it (empty for a new
    /// game).
    /// </summary>
    IReadOnlyList<SavedMessage>? MessagesOf(int player);
}

/// <summary>
/// A loaded save's message list of one player (sim-boundary.md §9; <c>NPlayer::Messages::Load</c> S 005c2520): the messages in
/// the save's order with their times, letters (type 8) left out as the original leaves them out. Emitted inside the load's
/// re-announcement (<see cref="LoadRebuildBegin"/> .. <see cref="LoadRebuildEnd"/>) for every active player; the presentation
/// restores its list from it. Not simulation state: nothing reads it back.
/// </summary>
/// <param name="Player">The player 0..7.</param>
/// <param name="Messages">The player's messages, oldest first.</param>
public sealed record MessagesLoaded(int Player, IReadOnlyList<SavedMessage> Messages) : SimEvent;
