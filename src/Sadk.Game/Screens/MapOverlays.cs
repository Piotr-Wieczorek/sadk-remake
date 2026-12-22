using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// <c>engine.mapcode</c> (docs/remake/map-editor.md §6.3): the question before a map's code runs. It names what the map brings, each
/// mod with its title and version and each script by its file, and says that this runs code from the map's author. The player
/// loads it, goes in without it, or stays where they are.
/// </summary>
public sealed class MapCodeOverlay : Overlay
{
    readonly MapEntry entry;
    Button? without;

    public MapCodeOverlay(MapEntry entry) => this.entry = entry;

    public override object? Open(Intent intent)
    {
        var question = entry.Question;
        var box = EngineBox.Make("!engine.mapcode.title", Text(question));
        Button Add(string text, MapAnswer? answer)
        {
            var b = UiFonts.Button(text);
            b.Pressed += () =>
            {
                Close();
                entry.Answer(answer);
            };
            box.Buttons.AddChild(b);
            return b;
        }
        Add("!engine.mapcode.allow", MapAnswer.Allow);
        // a game with other players runs the map's code or is not joined (map-editor.md §6.3)
        without = Add("!engine.mapcode.without", MapAnswer.Without);
        without.Visible = question is not { CodeRequired: true };
        Add("!engine.mapcode.cancel", null);
        return box;
    }

    /// <summary>
    /// Another map was picked while the question is open: it is about that one now.
    /// </summary>
    public override void Reopen(Intent intent)
    {
        if (View is not EngineBox box) return;
        box.Say(Text(entry.Question));
        if (without is not null) without.Visible = entry.Question is not { CodeRequired: true };
    }

    static string Text(MapDecision? question)
    {
        if (question is null) return "";
        var brought = question.Set.Code.Select(m => Locale.Format("!engine.mapcode.mod", m.Manifest.Title, m.Manifest.Version))
            .Concat(question.Map.Scripts.Select(s => Locale.Format("!engine.mapcode.script", System.IO.Path.GetFileName(s.Name))));
        return Locale.Format(question.CodeRequired ? "!engine.mapcode.textmatch" : "!engine.mapcode.text", question.Map.Name, string.Join("\n", brought));
    }
}

/// <summary>
/// <c>engine.message {title?, text}</c>: a message box over any mode, with OK. Title and text are text keys or texts.
/// </summary>
public sealed class MessageOverlay : Overlay
{
    public override object? Open(Intent intent)
    {
        var box = EngineBox.Make(intent.String("title") ?? "", intent.String("text") ?? "");
        var ok = UiFonts.Button("!engine.message.ok");
        ok.Pressed += Close;
        box.Buttons.AddChild(ok);
        return box;
    }

    /// <summary>
    /// Another message while one is open: shown below it, so none is lost.
    /// </summary>
    public override void Reopen(Intent intent)
    {
        if (View is EngineBox box && intent.String("text") is { } text) box.Append(text);
    }
}

/// <summary>
/// A box of the engine's own in the middle of the screen: a heading, a text and a row of buttons, in the game's dialog look. A
/// text taller than most of the screen scrolls, so the buttons are always there.
/// </summary>
public sealed partial class EngineBox : CenterContainer
{
    readonly Label text = new()
    {
        AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(TextWidth, 0),
    };

    readonly ScrollContainer scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };

    // the text's width in pixels, and the share of the screen's height it takes before it scrolls
    const float TextWidth = 560, TallestText = 0.65f;

    public override void _Ready()
    {
        text.MinimumSizeChanged += Fit;
        Resized += Fit;
        Fit();
    }

    // the text's own height as long as the screen has room for it
    void Fit()
    {
        var needs = text.GetCombinedMinimumSize();
        bool scrolls = needs.Y > Size.Y * TallestText;
        scroll.CustomMinimumSize = new Vector2(needs.X + (scrolls ? scroll.GetVScrollBar().GetCombinedMinimumSize().X : 0), scrolls ? Size.Y * TallestText : needs.Y);
    }

    /// <summary>
    /// The row under the text.
    /// </summary>
    public HBoxContainer Buttons { get; } = new() { Alignment = BoxContainer.AlignmentMode.Center, ThemeTypeVariation = ThemeVariations.ButtonRow };

    public static EngineBox Make(string title, string text)
    {
        var box = new EngineBox { Name = "EngineBox" };
        box.SetAnchorsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer { ThemeTypeVariation = ThemeVariations.Dialog };
        var column = new VBoxContainer { ThemeTypeVariation = ThemeVariations.ScreenColumn };
        if (title.Length > 0) column.AddChild(UiFonts.Style(new Label { Text = title, HorizontalAlignment = HorizontalAlignment.Center }, GaramondRole.Head));
        box.text.Text = text;
        box.scroll.AddChild(box.text);
        column.AddChild(box.scroll);
        column.AddChild(box.Buttons);
        panel.AddChild(column);
        box.AddChild(panel);
        return box;
    }

    /// <summary>
    /// Another text in the box.
    /// </summary>
    public void Say(string other) => text.Text = other;

    /// <summary>
    /// A further paragraph.
    /// </summary>
    public void Append(string more) => text.Text = $"{Locale.Fetch(text.Text)}\n\n{Locale.Fetch(more)}";
}
