using System.Xml.Linq;
using Core.Game;
using Core.Game.Debug;
using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The in-match chat without a scene tree (<c>nUi::ChatSystem</c>, ingame-ui.md §8, camera-input-cutscenes.md §3.12): the word
/// wrap (<c>String_WordWrap</c> S 004b69c0), the log's eviction and scroll-back (<c>ChatLog::AddText</c> S 004adb20), the lines'
/// placement (<c>ChatLog::Draw</c> S 004ac430), the line format, the offline chat's loop back, the typed cheats' tests and the
/// layout's values. The layout case needs the converted installation.
/// </summary>
public sealed class ChatTests
{
    // a font of 6 pixels per character
    static int Six(char _) => 6;

    static List<string> Wrap(string text, int width, bool hard = true) =>
        ChatRules.WordWrap(text, ChatRules.WordBreakChars, ChatRules.WhitespaceChars, Six, width, hard);

    [Fact]
    public void TheWrapBreaksAfterTheLastBreakCharacterAndTrims()
    {
        // 10 characters fit in 60 pixels; "hello there" overflows at its 11th character; the space is the last break
        Assert.Equal(new[] { "hello", "there you" }, Wrap("hello there you", 60));
        // a break character other than whitespace stays at the line's end
        Assert.Equal(new[] { "abc,", "defghij" }, Wrap("abc,defghij", 42));
        // a line break ends a piece and belongs to none; an empty piece is kept
        Assert.Equal(new[] { "ab", "", "cd" }, Wrap("ab\n\ncd", 600));
        // all of it fits: one piece, trimmed
        Assert.Equal(new[] { "x y" }, Wrap("  x y  ", 600));
    }

    [Fact]
    public void AHardBreakCutsAfterTheCharacterThatDoesNotFit()
    {
        // 4 characters fit in 24 pixels; the 5th does not and ends the piece (one character wider than the width)
        Assert.Equal(new[] { "abcde", "fghij", "k" }, Wrap("abcdefghijk", 24));
        // without a hard break the piece runs on to the next break character
        Assert.Equal(new[] { "abcdefg", "hi" }, Wrap("abcdefg hi", 24, hard: false));
    }

    [Fact]
    public void ABreakCharacterSixteenOrMoreBackIsNotUsed()
    {
        // "a " and letters at a width of 21 characters: the break (index 1) lies 20 back from the overflow (index 21)
        string text = "a " + new string('b', 30);
        var pieces = Wrap(text, 21 * 6);
        Assert.Equal("a " + new string('b', 20), pieces[0]);
        // within 15: the break is used
        Assert.Equal(new[] { "a", "bbbbb" }, Wrap("a bbbbb", 5 * 6));
    }

    [Fact]
    public void TheLogEvictsPerPieceAndKeepsAScrolledBackView()
    {
        var log = new ChatLog();
        for (int i = 0; i < 5; i++) log.AddText(0, $"line {i}", Colors.White, Six, 600, maxLines: 4);
        Assert.Equal(new[] { "line 1", "line 2", "line 3", "line 4" }, log.Lines.Select(l => l.Text));
        // a whitespace-only piece adds nothing but still evicts when the log is full
        Assert.Equal(0, log.AddText(0, "   ", Colors.White, Six, 600, maxLines: 4));
        Assert.Equal(3, log.Lines.Count);
        // the slider moved one line back: the view stays on its line when one more arrives
        log.ScrollTo(log.Lines.Count - 2);
        Assert.True(log.ScrolledBack);
        Assert.Equal(1, log.ScrollBack);
        log.AddText(0, "new", Colors.White, Six, 600, maxLines: 4);
        Assert.Equal(2, log.ScrollBack);
        Assert.Equal((4, 1), log.SliderPosition());
        // back at the newest line: the next line snaps the view to it
        log.ScrollTo(log.Lines.Count - 1);
        Assert.False(log.ScrolledBack);
        log.AddText(0, "newer", Colors.White, Six, 600, maxLines: 4);
        Assert.Equal(0, log.ScrollBack);
    }

    [Fact]
    public void TheLinesStandFromTheBottomUp()
    {
        // line height 12, spacing 2: (100 − 12) / 14 = 6 lines and one more; the newest at y + 100 − 12 − (100 − 84 − 12) / 2
        var shown = ChatRules.Placement(count: 10, scrollBack: 0, y: 30, height: 100, lineHeight: 12, spacing: 2);
        Assert.Equal(7, shown.Count);
        Assert.Equal((9, 30 + 100 - 12 - 2), shown[0]);
        Assert.Equal((8, 30 + 100 - 12 - 2 - 14), shown[1]);
        // scrolled back by 3: the newest shown is the 7th
        Assert.Equal(6, ChatRules.Placement(10, 3, 30, 100, 12, 2)[0].Index);
        // fewer lines than room: all of them
        Assert.Equal(2, ChatRules.Placement(2, 0, 30, 100, 12, 2).Count);
        // a line that does not fit, an empty log: nothing
        Assert.Empty(ChatRules.Placement(10, 0, 30, 10, 12, 2));
        Assert.Empty(ChatRules.Placement(0, 0, 30, 100, 12, 2));
    }

    [Fact]
    public void TheOfflineChatSendsEveryLineBackAsTheLocalPlayers()
    {
        var chat = new OfflineChat(2, OfflineChat.LocalName(null));
        var got = new List<ChatMessage>();
        chat.Received += got.Add;
        chat.Send(ChatScope.All, "");
        Assert.Empty(got);
        chat.Send(ChatScope.All, "hello");
        chat.Send(ChatScope.Team, "team");
        Assert.Equal(new[] { new ChatMessage(2, "default", ChatScope.All, "hello"), new ChatMessage(2, "default", ChatScope.Team, "team") }, got);
        Assert.Equal("default (Alle): hello", ChatRules.Format("default", "Alle", "hello"));
        Assert.Equal("!TEAM", ChatRules.ScopeKey(ChatScope.Team));
        Assert.Equal("!ALL", ChatRules.ScopeKey(ChatScope.All));
    }

    sealed class Outcome : IMatchOutcome
    {
        public int Completions;
        public bool Ended => Completions > 0;
        public void CompleteLocally() => Completions++;
    }

    sealed class Camera : IMatchCamera
    {
        public int Toggles;
        public void ToggleFreeFlight() => Toggles++;
    }

    /// <summary>
    /// The typed commands as the chat runs them: the base game's five lines from the registry, each whole line exact and
    /// case-sensitive, the world's as the local player's commands, the end and the view through the match's services.
    /// </summary>
    static (List<IGameCommand> Sent, Outcome Outcome, Camera Camera, Func<string, bool> Type) TypedCommandsOfAMatch(
        Sadk.Engine.Mods.RegistrySet scope)
    {
        var sent = new List<IGameCommand>();
        var outcome = new Outcome();
        var camera = new Camera();
        scope.Services.Provide<IMatchOutcome>(outcome);
        scope.Services.Provide<IMatchCamera>(camera);
        var commands = scope.Get(TypedCommands.Registry);
        return (sent, outcome, camera, line => TypedCommands.Run(commands, new TypedCommandContext(line, sent.Add, scope.Services)));
    }

    [Fact]
    public void TheCheatsAreTheWholeLineCaseSensitive()
    {
        using var scope = new Sadk.Engine.Mods.RegistrySet("match");
        TypedCommands.Register(scope.For("core.game"));
        var (sent, outcome, camera, type) = TypedCommandsOfAMatch(scope);
        foreach (var miss in new[] { "whatthehell", "WhatTheHell ", " ItsLikeAJackpot", "ItsLikeAJackpot!", "hello", "" }) Assert.False(type(miss));
        Assert.Empty(sent);
        Assert.True(type("WhatTheHell"));
        Assert.True(type("WhatCanEyeSee"));
        Assert.True(type("ItsLikeAJackpot"));
        Assert.True(type("ThatsANiceView"));
        Assert.True(type("DontWantToLose"));
        Assert.Equal(new IGameCommand[] { new SetGameSpeed(20), new CheatExplore(), new CheatJackpot() }, sent);
        Assert.Equal((1, 1), (camera.Toggles, outcome.Completions));
        Assert.Equal(new[] { "WhatTheHell", "WhatCanEyeSee", "DontWantToLose", "ThatsANiceView", "ItsLikeAJackpot" },
            TypedCommands.Lines(scope.Get(TypedCommands.Registry)));
    }

    [Fact]
    public void AModsTypedCommandRunsAndAReplacedOneRunsTheMods()
    {
        using var scope = new Sadk.Engine.Mods.RegistrySet("match");
        TypedCommands.Register(scope.For("core.game"));
        var (sent, outcome, _, type) = TypedCommandsOfAMatch(scope);
        int mine = 0;
        var mod = scope.For("mymod");
        using (mod.Register(TypedCommands.Registry, "ShowMeTheMoney", _ => mine++))
        using (mod.Register(TypedCommands.Registry, TypedCommands.DontWantToLose, c => c.Submit(new CheatExplore())))
        {
            Assert.True(type("ShowMeTheMoney"));
            Assert.True(type("DontWantToLose"));
            Assert.Equal((1, 0), (mine, outcome.Completions));
            Assert.Equal(new IGameCommand[] { new CheatExplore() }, sent);
        }
        // gone with its registration: the line is chat again, the base game's line is back
        Assert.False(type("ShowMeTheMoney"));
        Assert.True(type("DontWantToLose"));
        Assert.Equal(1, outcome.Completions);
    }

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    [Fact]
    public void TheChatsLayoutIsTheMatchsOverLobbyChat()
    {
        var doc = Converted(UiLayout.IngameFile);
        if (doc is null) return;
        var t = new UiTemplates(Converted(UiLayout.TemplatesFile));
        var root = t.Element(doc.Root!);
        Assert.Equal("15.0", root.Attr(ChatPanel.FadeOutAttribute));
        var chat = root.Child("chat");
        var screen = new Vector2(1024, 768);
        // bottom left, offset 4 −250, 320 × 384; MinHeight 72, MaxHeight 384 (LobbyChat)
        Assert.Equal(new Rect2(4, 768 - 384 - 250, 320, 384), chat.Rect(screen, screen));
        Assert.Equal(72f, chat.Float("MinHeight", 0));
        Assert.Equal(384f, chat.Float("MaxHeight", 0));
        Assert.True(chat.Bool("clipping", false));
        // ChatOutput: the match's y 30 over LobbyChat's 17
        var output = chat.Child("ChatOutput");
        Assert.Equal((34, 30, 232, 2), (output.Int("x", 0), output.Int("y", 0), output.Int("width", 0), output.Int("lineSpacing", 0)));
        var input = chat.Child("ChatInput");
        Assert.Equal("255", input.Attr("maxLength"));
        Assert.True(input.Bool("clearonesc", false));
        Assert.Equal(new Rect2((320 - 308) / 2f - 4, 384 - 28 - 10, 308, 28), input.Rect(new Vector2(320, 384), screen));
        Assert.Equal("115 195 58 13", t.Template("ChatButtonActive")!.Attr("mapping"));
        Assert.Equal("35 195 58 13", chat.Child("ChatButton").Attr("mapping"));
        Assert.Equal("1", chat.Child("ChatScrollbar").Attr("SnapCount"));
    }
}
