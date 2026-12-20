using Godot;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// One line of a chat log (<c>ChatLine</c>, 0x24 bytes): the sender tag (the sender's player index, 0 for the game's own
/// lines), the colour (packed ARGB, <c>Gfx_PackColorARGB</c> S 004a8380) and the text of one wrapped piece.
/// </summary>
public readonly record struct ChatLine(int Sender, Color Colour, string Text);

/// <summary>
/// A channel's log (<c>ai::ui::ChatLog</c>, 0x20 bytes: owner, a deque of lines, the scroll-back count, the scrolled-back
/// flag), with the rules of its owner (<see cref="ChatRules"/>) that need no Godot: the word wrap, the eviction, the
/// scroll-back anchoring, the scroll bar's sync and the lines' placement.
/// </summary>
public sealed class ChatLog
{
    readonly List<ChatLine> lines = new();

    /// <summary>
    /// The lines, oldest first.
    /// </summary>
    public IReadOnlyList<ChatLine> Lines => lines;

    /// <summary>
    /// How many of the newest lines lie below the view (<c>+0x18</c>).
    /// </summary>
    public int ScrollBack { get; private set; }

    /// <summary>
    /// The view is scrolled back from the newest line (<c>+0x1c</c>).
    /// </summary>
    public bool ScrolledBack { get; private set; }

    /// <summary>
    /// <c>ChatLog::AddText</c> S 004adb20: the text wrapped to the output's width (<see cref="ChatRules.WordWrap"/> with the
    /// owner's break and trim sets, hard breaks on); per piece the oldest line is dropped first when the log holds
    /// <paramref name="maxLines"/> (also for a piece dropped next); a piece that trims to nothing (the whitespace set) is
    /// dropped; else it is added, and the view stays where it is when scrolled back (the scroll-back count one more, at most
    /// the line count), else it shows the newest line. Returns the number of pieces added.
    /// </summary>
    public int AddText(int sender, string text, Color colour, Func<char, int> advance, int width, int maxLines)
    {
        int added = 0;
        foreach (var piece in ChatRules.WordWrap(text, ChatRules.WordBreakChars, ChatRules.WhitespaceChars, advance, width, hardBreak: true))
        {
            if (lines.Count == maxLines && lines.Count != 0) lines.RemoveAt(0);
            if (ChatRules.Trim(piece, ChatRules.WhitespaceChars).Length == 0) continue;
            lines.Add(new ChatLine(sender, colour, piece));
            added++;
            ScrollBack = ScrolledBack ? Math.Min(ScrollBack + 1, lines.Count) : 0;
        }
        return added;
    }

    /// <summary>
    /// <c>ChatSystem::Update</c> S 004ae670, the scroll bar's sync while the slider changes: the scroll-back count from the
    /// slider's value (<c>lines − value − 1</c>, at least 0); scrolled back when it is not 0.
    /// </summary>
    public void ScrollTo(int sliderValue)
    {
        ScrollBack = Math.Max(0, lines.Count - sliderValue - 1);
        ScrolledBack = ScrollBack != 0;
    }

    /// <summary>
    /// <c>ChatSystem::Update</c> S 004ae670, the scroll bar's sync otherwise: its count is the line count, its value
    /// <c>lines − (scrolled back ? scroll-back : 0) − 1</c>.
    /// </summary>
    public (int Count, int Value) SliderPosition() => (lines.Count, lines.Count - (ScrolledBack ? ScrollBack : 0) - 1);

    /// <summary>
    /// Empties the log (<c>ChatSystem::ClearChannel</c> S 004ad910).
    /// </summary>
    public void Clear()
    {
        lines.Clear();
        ScrollBack = 0;
        ScrolledBack = false;
    }
}

/// <summary>
/// The in-match chat's rules without Godot (<c>nUi::ChatSystem</c>, ingame-ui.md; <see cref="ChatPanel"/> draws them).
/// </summary>
public static class ChatRules
{
    /// <summary>
    /// <c>g_strWordBreakChars</c>, the chat's break set (<c>ChatSystem +0x32fc</c>, ctor S 004ade70).
    /// </summary>
    public const string WordBreakChars = " \t\n.:,;+-*/=";

    /// <summary>
    /// <c>g_strWhitespaceChars</c>, the chat's trim set (<c>ChatSystem +0x3318</c>).
    /// </summary>
    public const string WhitespaceChars = " \t\n";

    /// <summary>
    /// The lines a log keeps (<c>maxLines</c> <c>+0x32f4</c>, set to 0x400 by <c>ChatSystem::Create</c> S 004aca00).
    /// </summary>
    public const int MaxLines = 0x400;

    /// <summary>
    /// The pixels between the input field's top and the output's bottom (<c>UpdateLayout</c> S 004acdd0).
    /// </summary>
    public const int OutputGap = 2;

    /// <summary>
    /// The channel the match's chat has (<c>Game::SetupHud</c> S 005ed700: <c>AddChannel(1, "Chat")</c>, the program's literal,
    /// no text key; then <c>SetActiveChannel(1)</c>).
    /// </summary>
    public const int MatchChannel = 1;

    /// <inheritdoc cref="MatchChannel"/>
    public const string MatchChannelName = "Chat";

    /// <summary>
    /// <c>AddText</c>'s channel for every log (<c>ChatSystem::AddText</c> S 004ae200).
    /// </summary>
    public const int AllChannels = -1;

    /// <summary>
    /// <c>AddText</c>'s channel for the active log (the global at S 007dfc1c that the match's lines pass).
    /// </summary>
    public const int ActiveChannel = -2;

    /// <summary>
    /// <c>String_Trim</c> S 004b6880: the characters of <paramref name="set"/> removed from both ends.
    /// </summary>
    public static string Trim(string s, string set)
    {
        int first = 0, last = s.Length - 1;
        while (first <= last && set.IndexOf(s[first]) >= 0) first++;
        while (last >= first && set.IndexOf(s[last]) >= 0) last--;
        return first > last ? "" : s[first..(last + 1)];
    }

    /// <summary>
    /// <c>String_WordWrap</c> S 004b69c0: the text cut into pieces no wider than <paramref name="maxWidth"/>, each trimmed with
    /// <paramref name="trimChars"/> on both ends; empty pieces are kept. A piece's width is the sum of its characters' advances
    /// (<c>BitmapFont::GetCharAdvance</c> S 004e2660: the glyph's advance plus the font's spacing, 0 for a glyph the font lacks),
    /// a character fits while the sum stays at most the width. A <c>\n</c> ends a piece (it belongs to none). A break character
    /// is remembered before its width is tested; at the first character that does not fit, the piece ends after the last break
    /// character of the line, which stays in it (the trim removes a space). With none on the line, a hard break cuts after the
    /// character that does not fit, which is then the piece's last (so a piece can be one character wider than the width);
    /// without a hard break the piece runs on to the next break character. A break character 16 or more characters back is not
    /// used: the cut is after the character that does not fit. What is left at the end is the last piece.
    /// </summary>
    public static List<string> WordWrap(string text, string breakChars, string trimChars, Func<char, int> advance, int maxWidth, bool hardBreak)
    {
        var pieces = new List<string>();
        int end = text.Length, lineStart = 0, cur = 0, lineWidth = 0, lastBreak = end;
        while (cur != end)
        {
            char c = text[cur];
            if (c == '\n')
            {
                pieces.Add(Trim(text[lineStart..cur], trimChars));
                lineWidth = 0;
                lineStart = ++cur;
                lastBreak = end;
                continue;
            }
            if (breakChars.IndexOf(c) >= 0) lastBreak = cur;
            int w = lineWidth + advance(c);
            if (w <= maxWidth)
            {
                lineWidth = w;
                cur++;
                continue;
            }
            if (lastBreak == end)
            {
                if (hardBreak) lastBreak = cur;
                else
                {
                    int k = cur;
                    while (k != end && breakChars.IndexOf(text[k]) < 0) k++;
                    lastBreak = k;
                }
            }
            else if (cur - lastBreak > 15) lastBreak = cur;
            int cut = lastBreak == end ? end : lastBreak + 1;
            pieces.Add(Trim(text[lineStart..cut], trimChars));
            lineWidth = 0;
            lineStart = cur = cut;
            lastBreak = end;
        }
        if (lineStart != end) pieces.Add(Trim(text[lineStart..end], trimChars));
        return pieces;
    }

    /// <summary>
    /// <c>ChatLog::Draw</c> S 004ac430: the lines drawn and the top of each, newest first, for a log of
    /// <paramref name="count"/> lines viewed <paramref name="scrollBack"/> lines back (0 unless scrolled back), in an output of
    /// <paramref name="height"/> pixels at <paramref name="y"/>, with the font's line height and the spacing. Nothing when the
    /// log is empty, the scroll-back passes its start or a line does not fit; else <c>visible = (height − lh) / step</c> lines
    /// and one more, the newest at <c>y + height − lh − (height − visible · step − lh) / 2</c> (integer division), each older one
    /// <c>step = lh + spacing</c> higher. The x is the output's left edge.
    /// </summary>
    public static List<(int Index, int Top)> Placement(int count, int scrollBack, int y, int height, int lineHeight, int spacing)
    {
        var shown = new List<(int, int)>();
        Placement(shown, count, scrollBack, y, height, lineHeight, spacing);
        return shown;
    }

    /// <summary>
    /// <see cref="Placement(int, int, int, int, int, int)"/> appended to a list the caller keeps (the panel places its lines every
    /// frame).
    /// </summary>
    public static void Placement(List<(int Index, int Top)> shown, int count, int scrollBack, int y, int height, int lineHeight, int spacing)
    {
        if (count == 0 || scrollBack > count) return;
        int step = lineHeight + spacing;
        if (!(0 < lineHeight && lineHeight <= height)) return;
        int visible = (height - lineHeight) / step;
        int top = y - (height - visible * step - lineHeight) / 2 - lineHeight + height;
        int index = count - scrollBack;
        for (int n = 0; index != 0 && n < visible + 1; n++)
        {
            shown.Add((--index, top));
            top -= step;
        }
    }

    /// <summary>
    /// The text of a received line (<c>nMenu::Game::OnChatToAll</c> S 005ef320, <c>OnChatToAllied</c> S 005ef530): the sender's
    /// name, a space, the scope's text in brackets (<c>!ALL</c>, <c>!TEAM</c>, translated), a colon, a space, the text; drawn
    /// white.
    /// </summary>
    public static string Format(string name, string scopeText, string text) => $"{name} ({scopeText}): {text}";

    /// <summary>
    /// The text key of a scope's label in a line.
    /// </summary>
    public static string ScopeKey(Sadk.Session.ChatScope scope) => scope == Sadk.Session.ChatScope.Team ? "!TEAM" : "!ALL";

    /// <summary>
    /// The line <c>Game::OnEnter</c> S 005eed00 adds when the match begins (white, sender tag 0, the active log; not while the
    /// interface is suppressed).
    /// </summary>
    public const string StartKey = "!START";
}
