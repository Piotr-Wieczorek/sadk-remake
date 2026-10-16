using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Intents;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The end-of-game dialogs <c>Victory</c> and <c>Defeat</c> (base <c>nMenu::GameEnded</c>, <c>menuGameEnd.xml</c>;
/// frontend-screens.md §2.9, §3.10; S 0061ffe0, S 00600c50): the frame <c>dialog</c> with its background, the title (the root's
/// <c>wonTitle</c> or <c>defeatTitle</c>) in <c>title</c>, the text (<c>wonDesc</c> or <c>defeatDesc</c>) in <c>text</c>, and the
/// buttons <c>btContinue</c> (<c>!Continue Game</c>: toggles the statistics panel and fades the dialog out; the match goes on;
/// disabled on a defeat) and <c>btEnd</c> (<c>!Quit</c>: the same, and closing the statistics then leaves the match, the
/// statistics panel's "leave on close" byte +0x1028). Without a statistics panel <c>btEnd</c> leaves at once. Opening hides
/// nothing of the HUD here (the original hides <c>btQuests</c>, which the remake does not build yet). The <c>MP</c> text variant
/// of a network role does not apply offline.
/// </summary>
public sealed partial class GameEndDialog : Control
{
    /// <summary>
    /// The dialogs' layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menugameend.xml";

    /// <summary>
    /// The fade in and out (S 00600c50: 0.2 s).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    readonly string wonTitle = "", wonDesc = "", defeatTitle = "", defeatDesc = "";
    readonly StatisticsPanel? statistics;
    Label? title, text;
    UiButton? continueButton;
    bool leaveOnClose;

    public GameEndDialog() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the layout (<see cref="LayoutFile"/>)</param>
    /// <param name="statistics">the match's statistics panel, or null</param>
    public GameEndDialog(UiBuilder ui, XDocument? layout, StatisticsPanel? statistics)
    {
        this.statistics = statistics;
        Name = "GameEnd";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        if (layout?.Root is not { } rootXml)
        {
            GD.PrintErr($"core.game: {LayoutFile} missing; the end of a match is not shown");
            return;
        }
        var root = ui.Templates.Element(rootXml);
        wonTitle = root.Attr("wonTitle") ?? "";
        wonDesc = root.Attr("wonDesc") ?? "";
        defeatTitle = root.Attr("defeatTitle") ?? "";
        defeatDesc = root.Attr("defeatDesc") ?? "";
        // the frame: its size centred on the screen; the title and the frame's members are placed in it
        var frameElement = root.Child("dialog");
        var rect = frameElement.Rect(ui.Screen, ui.Screen);
        Size = rect.Size;
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -rect.Size.X / 2;
        OffsetRight = rect.Size.X / 2;
        OffsetTop = -rect.Size.Y / 2;
        OffsetBottom = rect.Size.Y / 2;
        var frame = new UiNode { Name = "dialog", Size = rect.Size, MouseFilter = MouseFilterEnum.Stop };
        AddChild(frame);
        ui.Shape(frame, frameElement.Child("background"), frameElement);
        foreach (var child in frameElement.Created()) ui.Build(child, frame, rect.Size);
        // the text wraps inside its box (440 × 100 at 30 86, wrapSize 420), from the box's top
        if (frame.FindChild("text", false, false) is UiNode box)
        {
            if (box.Label is { } built) built.Visible = false;
            var wrap = frameElement.Child("text").Child("text").Pair("wrapSize")?.X ?? box.Size.X;
            text = new Label
            {
                Name = "Wrapped", AutowrapMode = TextServer.AutowrapMode.WordSmart, Position = Vector2.Zero, Size = new Vector2(Math.Min(wrap, box.Size.X), box.Size.Y),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            box.AddChild(text);
        }
        var titleElement = root.Child("title");
        if (titleElement.Exists && titleElement.Text() is { } t)
        {
            var at = new Control { Name = "title", Position = titleElement.Rect(rect.Size, ui.Screen).Position, MouseFilter = MouseFilterEnum.Ignore };
            frame.AddChild(at);
            title = UiBuilder.Text(at, t, centred: false);
        }
        continueButton = frame.FindChild("btContinue", false, false) as UiButton;
        if (continueButton is not null) continueButton.Pressed += () => Close(leave: false);
        if (frame.FindChild("btEnd", false, false) is UiButton end) end.Pressed += () => Close(leave: true);
        if (statistics is not null) statistics.VisibilityChanged += OnStatisticsVisibility;
    }

    /// <summary>
    /// The player chose to leave the match (<c>btEnd</c>, after the statistics closed).
    /// </summary>
    public event Action? Leave;

    /// <summary>
    /// Whether the dialog shows a victory.
    /// </summary>
    public bool Won { get; private set; }

    /// <summary>
    /// Opens the victory or the defeat dialog; a defeat disables <c>btContinue</c>.
    /// </summary>
    public void Open(bool won)
    {
        Won = won;
        if (title is not null) title.Text = won ? wonTitle : defeatTitle;
        if (text is not null) text.Text = won ? wonDesc : defeatDesc;
        if (continueButton is not null)
        {
            continueButton.Disabled = !won;
            continueButton.Modulate = won ? Colors.White : new Color(0.5f, 0.5f, 0.5f, 1f);
        }
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        CreateTween().TweenProperty(this, "modulate:a", 1f, FadeSeconds);
        GetParent()?.MoveChild(this, -1);
    }

    /// <summary>
    /// <c>btContinue</c> (<paramref name="leave"/> false) or <c>btEnd</c>: the statistics panel toggled, the dialog faded out.
    /// </summary>
    public void Close(bool leave)
    {
        var tween = CreateTween();
        tween.TweenProperty(this, "modulate:a", 0f, FadeSeconds);
        tween.TweenCallback(Callable.From(() => Visible = false));
        if (statistics is null)
        {
            if (leave) Leave?.Invoke();
            return;
        }
        leaveOnClose |= leave;
        statistics.Toggle();
    }

    void OnStatisticsVisibility()
    {
        if (leaveOnClose && statistics is { Visible: false }) Leave?.Invoke();
    }

    public override void _ExitTree()
    {
        if (statistics is not null && IsInstanceValid(statistics)) statistics.VisibilityChanged -= OnStatisticsVisibility;
    }
}

/// <summary>
/// <c>core.game.gameend {won}</c> (debug): opens the victory or the defeat dialog as the match's end would, for pictures and
/// unattended checks of the way back.
/// </summary>
public sealed class GameEndHandlers
{
    readonly CurrentMatch match;

    public GameEndHandlers(CurrentMatch match) => this.match = match;

    [Handler("core.game.gameend")]
    void Open(GameEndParams p) => match.GameEnd?.Open(p.Won);

    /// <summary>
    /// <c>core.game.gameend.close {leave}</c>: <c>btEnd</c> (leave) or <c>btContinue</c>.
    /// </summary>
    [Handler("core.game.gameend.close")]
    void Close(GameEndCloseParams p) => match.GameEnd?.Close(p.Leave);
}

/// <summary>
/// Victory (true) or defeat.
/// </summary>
public sealed record GameEndParams(bool Won = true);

/// <summary>
/// <c>btEnd</c> (true) or <c>btContinue</c>.
/// </summary>
public sealed record GameEndCloseParams(bool Leave = true);
