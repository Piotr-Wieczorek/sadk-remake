namespace Sadk.Presentation.Ui;

/// <summary>
/// The engine theme's type variations (<c>ui/theme.tres</c> in the engine's assets, <see cref="UiTheme"/>): names for
/// the styles that recur on the game's screens. A control takes one through <c>ThemeTypeVariation</c>:
/// <code><![CDATA[
/// var note = new Label { Text = "!mymod.hint", ThemeTypeVariation = ThemeVariations.Note };
/// ]]></code>
/// A mod restyles them for every screen with its own <c>assets/ui/theme.tres</c>, which needs to hold only what it
/// changes, and may declare variations of its own there.
/// </summary>
public static class ThemeVariations
{
    /// <summary>
    /// <c>Label</c>: a section heading (the settings' groups), gold.
    /// </summary>
    public const string Heading = "Heading";

    /// <summary>
    /// <c>Label</c>: a hint below or beside the controls, dimmed.
    /// </summary>
    public const string Note = "Note";

    /// <summary>
    /// <c>Label</c>: an error message.
    /// </summary>
    public const string ErrorText = "ErrorText";

    /// <summary>
    /// <c>Button</c>: a choice of a ring of choices (<see cref="UiRadialMenu"/>), round; drawn pressed for the choice in force.
    /// </summary>
    public const string RadialMenuButton = "RadialMenuButton";

    /// <summary>
    /// <c>Panel</c>: a line around controls that belong together (the soldiers of one garrison slot), drawn over them.
    /// </summary>
    public const string GroupFrame = "GroupFrame";

    /// <summary>
    /// <c>Panel</c>: a glow around a control whose value was set by hand (a garrison slot's level), drawn over it.
    /// </summary>
    public const string MarkedGlow = "MarkedGlow";

    /// <summary>
    /// <c>PanelContainer</c>: a dialog over the screen (the options), opaque, with its margins.
    /// </summary>
    public const string Dialog = "Dialog";

    /// <summary>
    /// <c>PanelContainer</c>: the controls drawn over a world (the map view's switches), translucent.
    /// </summary>
    public const string Hud = "Hud";

    /// <summary>
    /// <c>Panel</c>: the shade behind a modal overlay.
    /// </summary>
    public const string ModalShade = "ModalShade";

    /// <summary>
    /// <c>VBoxContainer</c>: the column of a full screen (the start screens, the shell).
    /// </summary>
    public const string ScreenColumn = "ScreenColumn";

    /// <summary>
    /// <c>VBoxContainer</c>: a list of rows (the mods screen, a dialog's parts).
    /// </summary>
    public const string ListColumn = "ListColumn";

    /// <summary>
    /// <c>VBoxContainer</c>: the rows of a settings form.
    /// </summary>
    public const string FormColumn = "FormColumn";

    /// <summary>
    /// <c>HBoxContainer</c>: a row of buttons.
    /// </summary>
    public const string ButtonRow = "ButtonRow";

    /// <summary>
    /// <c>MarginContainer</c>: the margin around a full screen's content.
    /// </summary>
    public const string ScreenMargin = "ScreenMargin";

    /// <summary>
    /// <c>Label</c>: the original's <c>Head_Garamond</c> role (headings); its font and look follow the interface font
    /// (<see cref="UiFonts"/>; take it with <see cref="UiFonts.Style"/>, which adds the role's material).
    /// </summary>
    public const string GaramondHead = "GaramondHead";

    /// <summary>
    /// <c>Label</c>: the original's <c>Chapter_Garamond</c> role (chapters, menu entries).
    /// </summary>
    public const string GaramondChapter = "GaramondChapter";

    /// <summary>
    /// <c>Label</c>: the original's <c>Subline_Garamond</c> role (sublines, section headings).
    /// </summary>
    public const string GaramondSubline = "GaramondSubline";

    /// <summary>
    /// <c>Button</c>: a menu entry in the <c>Chapter_Garamond</c> role, drawn without a box (only glyphs, so the role's
    /// material touches nothing else).
    /// </summary>
    public const string GaramondButton = "GaramondButton";

    /// <summary>
    /// <c>Label</c>: the original's <c>Body_Arial</c>, the font of every widget's text that names none
    /// (<c>Object::InitAndAttachToParent</c> S 004a56d0): the theme's plain font, emboldened, 12 px, in the mean colour of the
    /// original glyphs' body (197, 179, 108 of <c>Body_Arial_00.tga</c>) with a black shadow one pixel down and right, as the
    /// original's bitmap glyphs (Arial 13 drawn bold, gold, with a dark edge) look; the size makes the theme's plain font as
    /// wide as the original's strings (measured on the settings panel's goods tab: 146 px for <c>!Good is delivered to:</c>).
    /// The line pitch is the language folder's <c>Body_Arial.fnt</c>'s (<see cref="UiFonts"/>). With the <c>Original</c>
    /// interface font, that bitmap font itself.
    /// </summary>
    public const string BodyArial = "BodyArial";

    /// <summary>
    /// <c>Label</c>: the original's <c>Mini_Silk</c> (small captions: the sliders' ends, the statistics' axes), as
    /// <see cref="BodyArial"/> after <c>Mini_Silk.fnt</c>.
    /// </summary>
    public const string MiniSilk = "MiniSilk";

    /// <summary>
    /// <c>Label</c>: the original's <c>small_no_alias_white</c> (player names, diplomacy states), as <see cref="BodyArial"/>
    /// after <c>small_no_alias_white.fnt</c>.
    /// </summary>
    public const string SmallNoAliasWhite = "SmallNoAliasWhite";

    /// <summary>
    /// <c>Panel</c>: the background of the start's own screens before the conversion (the first start), a gradient of
    /// Godot's own; the installation's loading picture lies over it once its folder is known.
    /// </summary>
    public const string StartBackdrop = "StartBackdrop";

    /// <summary>
    /// <c>PanelContainer</c>: the card that holds a screen of the start.
    /// </summary>
    public const string StartCard = "StartCard";

    /// <summary>
    /// <c>Label</c>: the title over the start's card.
    /// </summary>
    public const string StartTitle = "StartTitle";

    /// <summary>
    /// <c>Label</c>: the line under the start's title.
    /// </summary>
    public const string StartSubtitle = "StartSubtitle";

    /// <summary>
    /// <c>Label</c>: the text of a screen of the start.
    /// </summary>
    public const string StartText = "StartText";

    /// <summary>
    /// <c>Label</c>: a quieter line of a screen of the start (the file being converted, the time).
    /// </summary>
    public const string StartNote = "StartNote";

    /// <summary>
    /// <c>Button</c>: a button of a screen of the start.
    /// </summary>
    public const string StartButton = "StartButton";

    /// <summary>
    /// <c>LineEdit</c>: an edit field of a screen of the start (the conversion folder).
    /// </summary>
    public const string StartField = "StartField";

    /// <summary>
    /// <c>ProgressBar</c>: the conversion's bar.
    /// </summary>
    public const string StartBar = "StartBar";

    /// <summary>
    /// <c>ItemList</c>: a list of a screen of the start (the differences, the failed files).
    /// </summary>
    public const string StartList = "StartList";
}
