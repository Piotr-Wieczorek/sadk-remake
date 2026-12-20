using Godot;
using Sadk.Presentation.Ui;

namespace Core.MainMenu;

/// <summary>
/// The main menu's button (<c>controltype="MainMenuButton"</c>, <c>nMenu::MainMenuButton</c>, 0x598 bytes, ctor S 00630d20,
/// vtable 007f4ca4; a <c>nUi::Button</c> made by <c>nMenu::Factory</c> S 0060c880): a button whose cursor-over look (the shape's
/// <c>mapping_cursorover</c> picture and the caption in <c>font_cursorover</c>) cross-fades with its normal look.
/// <c>LoadFromXml</c> S 006310b0 reads <c>fadeTime</c> (both times), then <c>fadeInTime</c> and <c>fadeOutTime</c> (0.5 each
/// by default); <c>Update</c> S 00630e80 moves the normal look's opacity <c>normalBlend</c> (+0x594) by
/// <c>dt / fadeOutTime</c> towards 1 while the cursor is away and by <c>dt / fadeInTime</c> towards 0 while it is over the
/// button (focus state not idle), clamped to 0..1, and gives the cursor-over look the opacity <c>1 − normalBlend</c>;
/// <c>Render</c> S 00630fc0 draws the cursor-over look only while the button is enabled. A click sounds <c>uiClick0</c>
/// (the inherited <c>Button::OnClicked</c> S 004b12d0). [known]
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public partial class MainMenuButton : UiButton
{
    /// <summary>
    /// The widget kind (<c>controltype="MainMenuButton"</c>, lower case).
    /// </summary>
    public const string Kind = "mainmenubutton";

    float fadeIn = 0.5f, fadeOut = 0.5f, normalBlend = 1f;
    TextureRect? overShape;
    Label? idleText, overText;
    Color textColour = Colors.White;

    /// <summary>
    /// The caption key the button shows (its <c>&lt;text content&gt;</c>), for the hover help.
    /// </summary>
    public string Caption => Label?.Text ?? "";

    /// <summary>
    /// The text key of the button's <c>&lt;tip description&gt;</c> (also when the tip is <c>hidden</c>), for the hover help
    /// (<c>nUi::Tip +0x10</c>, a tip embedded at <c>Button +0x410</c>; frontend-screens.md §3.2).
    /// </summary>
    public string Description { get; private set; } = "";

    /// <summary>
    /// The layout's <c>hotkey</c> (<see cref="MainMenuRules.ParseHotkey"/>), −1 for none.
    /// </summary>
    public int Hotkey { get; private set; } = -1;

    public override void Setup(UiBuilder ui, UiElement e)
    {
        base.Setup(ui, e);
        float both = MainMenuRules.ParseFloat(e.Attr("fadeTime"), fadeIn);
        fadeIn = MainMenuRules.ParseFloat(e.Attr("fadeInTime"), both);
        fadeOut = MainMenuRules.ParseFloat(e.Attr("fadeOutTime"), both);
        Description = e.Child("tip").Attr("description") ?? "";
        Hotkey = MainMenuRules.ParseHotkey(e.Attr("hotkey"));
        // the cursor-over shape is drawn by the cross-fade, not by the texture button's hover state
        var over = TextureHover;
        TextureHover = TextureNormal;
        TexturePressed = TextureNormal;
        if (over is not null && over != TextureNormal)
        {
            overShape = new TextureRect
            {
                Name = "CursorOver", Texture = over, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore, Modulate = new Color(1, 1, 1, 0),
            };
            overShape.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(overShape);
            MoveChild(overShape, 0);
        }
        if (Label is { } caption && e.Text() is { } text)
        {
            // the normal look is the base's caption (which switches to font_cursorover while hovered, when it is see-through);
            // the cursor-over look a second caption in font_cursorover at the same point (LayoutCaption S 004afa10, style 12)
            idleText = caption;
            string? overFont = e.Attr("font_cursorover") ?? e.Attr("font") ?? text.Font;
            overText = new Label
            {
                Name = "TextOver", Text = caption.Text, Uppercase = caption.Uppercase, MouseFilter = MouseFilterEnum.Ignore,
                Modulate = new Color(1, 1, 1, 0), SelfModulate = caption.SelfModulate,
            };
            AddChild(overText);
            UiFonts.StyleLayout(overText, overFont);
            var size = Size;
            var style = UiButtonStyles.Of(Style);
            UiBuilder.Anchor(overText, screen => TextPlacement.CaptionPoint(size, style, text.Offset, screen), text.Align, text.Wrap);
        }
    }

    /// <summary>
    /// Colours the captions (<c>RefreshCampaignTiles</c> S 005df440 and the disabled <c>BtContinue</c>, S 005e1dfd: white, or
    /// (0.5, 0.5, 0.5, 1) while locked).
    /// </summary>
    public void SetTextColour(Color c)
    {
        textColour = c;
        if (idleText is not null) idleText.SelfModulate = c;
        if (overText is not null) overText.SelfModulate = c;
    }

    /// <summary>
    /// Enables or disables the button with the original's grey captions for a disabled one.
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        Disabled = !enabled;
        SetTextColour(enabled ? Colors.White : MainMenuRules.LockedColour);
    }

    public override void _Process(double delta)
    {
        // Update S 00630e80 runs the blend only while the button is enabled and its parents are shown
        if (Disabled || !IsVisibleInTree())
        {
            Apply(Disabled ? 1f : normalBlend);
            return;
        }
        bool hovered = GetDrawMode() is DrawMode.Hover or DrawMode.Pressed or DrawMode.HoverPressed;
        normalBlend = MainMenuRules.Blend(normalBlend, hovered, (float)delta, fadeIn, fadeOut);
        Apply(normalBlend);
    }

    void Apply(float blend)
    {
        if (idleText is not null) idleText.Modulate = new Color(1, 1, 1, blend);
        float over = Disabled ? 0f : 1f - blend;
        if (overText is not null) overText.Modulate = new Color(1, 1, 1, over);
        if (overShape is not null) overShape.Modulate = new Color(1, 1, 1, over);
    }
}
