using Core.Game.Sacrifices;
using Sadk.Engine.Lua;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The original's <c>menu</c> table as map scripts use it (<c>nMenu::System::Initialize</c> S 005dda30 registers it at
/// start-up; lua-runtime.md §3.7; docs/remake/lua.md §5.3, §6.1). Two kinds of function: those that change the simulation
/// (resources, buildings, streets, the lock maps, the sacrifice offers; <c>MenuLibrary.World.cs</c>), which the original
/// runs unguarded and the remake guards with a Lua error ([deviation: crash]), and the presentation's (letters, book,
/// cinematic pages, tutorial pages, minimap symbols, action overrides), which become <see cref="ScriptUi"/> events.
/// <c>menu.startCinematic</c> is both: it pauses the sacrifices and the cinematic's other subsystems inside the calling tick
/// (<c>nGame::System::BeginCinematic</c> S 00782b60), and the presentation ends it with the command
/// <see cref="CinematicFinished"/>.
/// </summary>
[LuaLibrary("menu")]
public sealed partial class MenuLibrary : MapScriptLibrary
{
    /// <summary>
    /// <c>menu.createLetter(text)</c> S 005da720: a letter to the local player.
    /// </summary>
    [LuaFunction("createLetter", Class = BindingClass.Msg)]
    public LuaResult CreateLetter(LuaArgs a) => Ui("menu.createLetter", a, Script.LocalPlayer);

    /// <summary>
    /// <c>menu.addMinimapSymbol(kind, x, y)</c>: a minimap marker (kind 2 = quest marker in the scripts); x, y read as floats.
    /// Not saved.
    /// </summary>
    [LuaFunction("addMinimapSymbol", Class = BindingClass.Ui)]
    public LuaResult AddMinimapSymbol(LuaArgs a) => Ui("menu.addMinimapSymbol", a);

    /// <summary>
    /// <c>menu.removeMinimapSymbol(kind, x, y)</c>.
    /// </summary>
    [LuaFunction("removeMinimapSymbol", Class = BindingClass.Ui)]
    public LuaResult RemoveMinimapSymbol(LuaArgs a) => Ui("menu.removeMinimapSymbol", a);

    /// <summary>
    /// <c>menu.allowActions(type, allow [, code])</c> S 005d9570: the action-button override per building type
    /// (game-commands.md §5.1); UI only.
    /// </summary>
    [LuaFunction("allowActions", Class = BindingClass.Ui)]
    public LuaResult AllowActions(LuaArgs a) => Ui("menu.allowActions", a);

    /// <summary>
    /// <c>menu.openBookDialog(text)</c> S 005dd5e0: the book with its first page.
    /// </summary>
    [LuaFunction("openBookDialog", Class = BindingClass.Ui)]
    public LuaResult OpenBookDialog(LuaArgs a) => Ui("menu.openBookDialog", a);

    /// <summary>
    /// <c>menu.addPage(text)</c>: a further book page.
    /// </summary>
    [LuaFunction("addPage", Class = BindingClass.Ui)]
    public LuaResult AddPage(LuaArgs a) => Ui("menu.addPage", a);

    /// <summary>
    /// <c>menu.addPicture(name)</c>: the book's picture.
    /// </summary>
    [LuaFunction("addPicture", Class = BindingClass.Ui)]
    public LuaResult AddPicture(LuaArgs a) => Ui("menu.addPicture", a);

    /// <summary>
    /// <c>menu.startCinematic()</c> S 005dd3c0: closes all dialogs and opens the cinematic screen, whose <c>OnShow</c> runs
    /// <c>nGame::System::BeginCinematic</c> S 00782b60: <c>cinematicActive</c> and the sacrifice pause
    /// (<see cref="SacrificeSystem.BeginCinematic"/>; the computer players and chests the original also stops come with those
    /// systems). The screen's pages follow (<c>addCinematicPage</c>); the presentation shows or skips them and sends
    /// <see cref="CinematicFinished"/>, which ends the cinematic and calls <c>quest_cinematicDone</c>, as the screen's
    /// <c>OnHide</c> S 005faee0 does. A headless run sends it at once.
    /// </summary>
    [LuaFunction("startCinematic", Class = BindingClass.Sim)]
    public LuaResult StartCinematic(LuaArgs a)
    {
        if (Sys<SacrificeSystem>() is { CinematicActive: false } sacrifices) sacrifices.BeginCinematic();
        return Ui("menu.startCinematic", a);
    }

    /// <summary>
    /// <c>menu.addCinematicPage(textKey, titleKey, cutscene [, x, y])</c> S 005dd410: a page of the cinematic screen; x, y only
    /// when argument 4 is a number, else −1, −1. The cutscene is a short name (<c>"1intro"</c> → <c>&lt;map&gt;_1intro.lua</c>) or a
    /// full <c>[data]\...</c> path.
    /// </summary>
    [LuaFunction("addCinematicPage", Class = BindingClass.Ui)]
    public LuaResult AddCinematicPage(LuaArgs a)
    {
        bool cell = a.Raw(3) is double;
        World.Emit(new ScriptUi(-1, "menu.addCinematicPage", new object?[]
        {
            a.Raw(0) is null ? "" : a.String(0), a.Raw(1) is null ? "" : a.String(1), a.Raw(2) is null ? "" : a.String(2),
            (double)(cell ? a.Int(3) : -1), (double)(cell ? a.Int(4) : -1),
        }));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>menu.updateCinematic()</c> S 005dd5c0: one page-timer step of the cinematic screen (<c>nMenu::Cinematic::Update</c>
    /// S 005fb3e0), synchronously in the calling tick: it starts the first page.
    /// </summary>
    [LuaFunction("updateCinematic", Class = BindingClass.Ui)]
    public LuaResult UpdateCinematic(LuaArgs a) => Ui("menu.updateCinematic", a);

    /// <summary>
    /// <c>menu.addTutorialPage(key)</c> S 005daa30: tutorial page <c>key</c> with the description <c>key_desc</c>, shown.
    /// </summary>
    [LuaFunction("addTutorialPage", Class = BindingClass.Ui)]
    public LuaResult AddTutorialPage(LuaArgs a) => Ui("menu.addTutorialPage", a, Script.LocalPlayer);

    /// <summary>
    /// <c>menu.showSacrificeEffect()</c> S 005d9550: the HUD's sacrifice picture.
    /// </summary>
    [LuaFunction("showSacrificeEffect", Class = BindingClass.Ui)]
    public LuaResult ShowSacrificeEffect(LuaArgs a) => Ui("menu.showSacrificeEffect", a);

    /// <summary>
    /// <c>menu.showMinimap()</c> S 005d9530.
    /// </summary>
    [LuaFunction("showMinimap", Class = BindingClass.Ui)]
    public LuaResult ShowMinimap(LuaArgs a) => Ui("menu.showMinimap", a);

    /// <summary>
    /// <c>menu.addCutsceneDebugName(name)</c>: a row of the debug cutscene list.
    /// </summary>
    [LuaFunction("addCutsceneDebugName", Class = BindingClass.Ui)]
    public LuaResult AddCutsceneDebugName(LuaArgs a) => Ui("menu.addCutsceneDebugName", a);

    /// <summary>
    /// <c>menu.addDebriefing(x)</c>: bound to a function that returns 0 in the original; does nothing.
    /// </summary>
    [LuaFunction("addDebriefing", Class = BindingClass.Ui)]
    public LuaResult AddDebriefing(LuaArgs a) => LuaResult.None;

    /// <summary>
    /// <c>menu.addExtro(x)</c>: bound to a function that returns 0 in the original; does nothing.
    /// </summary>
    [LuaFunction("addExtro", Class = BindingClass.Ui)]
    public LuaResult AddExtro(LuaArgs a) => LuaResult.None;

    /// <summary>
    /// <c>menu.setLanguage(code)</c>: <c>menu.cfg</c> only (recorded at start-up in the remake); in a match a request.
    /// </summary>
    [LuaFunction("setLanguage", Class = BindingClass.Ui)]
    public LuaResult SetLanguage(LuaArgs a) => Ui("menu.setLanguage", a);

    /// <summary>
    /// <c>menu.setVideoVoiceStream(code, n)</c>: <c>menu.cfg</c> only.
    /// </summary>
    [LuaFunction("setVideoVoiceStream", Class = BindingClass.Ui)]
    public LuaResult SetVideoVoiceStream(LuaArgs a) => Ui("menu.setVideoVoiceStream", a);

    /// <summary>
    /// <c>menu.setPlayerColor(i, r, g, b)</c>: <c>menu.cfg</c> only.
    /// </summary>
    [LuaFunction("setPlayerColor", Class = BindingClass.Ui)]
    public LuaResult SetPlayerColor(LuaArgs a) => Ui("menu.setPlayerColor", a);
}

/// <summary>
/// The original's <c>ui</c> table as map scripts use it (lua-runtime.md §3.7; lua.md §6.1): the widgets of the book's quest
/// list. In shipped play they never run (the quest list opens only through <c>openBriefing()</c>, which nothing calls); each
/// becomes a <see cref="ScriptUi"/> event. <c>ui.isDialogCreated</c> answers false: the remake has no script widgets yet.
/// </summary>
[LuaLibrary("ui")]
public sealed class UiLibrary : MapScriptLibrary
{
    [LuaFunction("createPicture", Class = BindingClass.Ui)]
    public LuaResult CreatePicture(LuaArgs a) => Ui("ui.createPicture", a);

    [LuaFunction("createLabel", Class = BindingClass.Ui)]
    public LuaResult CreateLabel(LuaArgs a) => Ui("ui.createLabel", a);

    [LuaFunction("createTextBlock", Class = BindingClass.Ui)]
    public LuaResult CreateTextBlock(LuaArgs a) => Ui("ui.createTextBlock", a);

    [LuaFunction("createCheckedButton", Class = BindingClass.Ui)]
    public LuaResult CreateCheckedButton(LuaArgs a) => Ui("ui.createCheckedButton", a);

    [LuaFunction("createIcon", Class = BindingClass.Ui)]
    public LuaResult CreateIcon(LuaArgs a) => Ui("ui.createIcon", a);

    [LuaFunction("show", Class = BindingClass.Ui)]
    public LuaResult Show(LuaArgs a) => Ui("ui.show", a);

    [LuaFunction("enable", Class = BindingClass.Ui)]
    public LuaResult Enable(LuaArgs a) => Ui("ui.enable", a);

    [LuaFunction("setContent", Class = BindingClass.Ui)]
    public LuaResult SetContent(LuaArgs a) => Ui("ui.setContent", a);

    [LuaFunction("setMarkFlag", Class = BindingClass.Ui)]
    public LuaResult SetMarkFlag(LuaArgs a) => Ui("ui.setMarkFlag", a);

    [LuaFunction("isDialogCreated", Class = BindingClass.Ui)]
    public LuaResult IsDialogCreated(LuaArgs a) => LuaResult.Of(false);

    // the second registration (LuaUi_RegisterLibrary S 004c5ab0: widgets by name anywhere in the UI tree) and the info pages'
    // functions; no shipped map script calls them

    [LuaFunction("bringToFront", Class = BindingClass.Ui)]
    public LuaResult BringToFront(LuaArgs a) => Ui("ui.bringToFront", a);

    [LuaFunction("centerCursor", Class = BindingClass.Ui)]
    public LuaResult CenterCursor(LuaArgs a) => Ui("ui.centerCursor", a);

    [LuaFunction("enableAllButtons", Class = BindingClass.Ui)]
    public LuaResult EnableAllButtons(LuaArgs a) => Ui("ui.enableAllButtons", a);

    [LuaFunction("enableClipping", Class = BindingClass.Ui)]
    public LuaResult EnableClipping(LuaArgs a) => Ui("ui.enableClipping", a);

    [LuaFunction("enableObject", Class = BindingClass.Ui)]
    public LuaResult EnableObject(LuaArgs a) => Ui("ui.enableObject", a);

    [LuaFunction("fadeIn", Class = BindingClass.Ui)]
    public LuaResult FadeIn(LuaArgs a) => Ui("ui.fadeIn", a);

    [LuaFunction("fadeOut", Class = BindingClass.Ui)]
    public LuaResult FadeOut(LuaArgs a) => Ui("ui.fadeOut", a);

    [LuaFunction("infoLabel", Class = BindingClass.Ui)]
    public LuaResult InfoLabel(LuaArgs a) => Ui("ui.infoLabel", a);

    [LuaFunction("infoLabel2", Class = BindingClass.Ui)]
    public LuaResult InfoLabel2(LuaArgs a) => Ui("ui.infoLabel2", a);

    [LuaFunction("infoPicture", Class = BindingClass.Ui)]
    public LuaResult InfoPicture(LuaArgs a) => Ui("ui.infoPicture", a);

    [LuaFunction("infoText", Class = BindingClass.Ui)]
    public LuaResult InfoText(LuaArgs a) => Ui("ui.infoText", a);

    [LuaFunction("setAlignX", Class = BindingClass.Ui)]
    public LuaResult SetAlignX(LuaArgs a) => Ui("ui.setAlignX", a);

    [LuaFunction("setAlignY", Class = BindingClass.Ui)]
    public LuaResult SetAlignY(LuaArgs a) => Ui("ui.setAlignY", a);

    [LuaFunction("setAlpha", Class = BindingClass.Ui)]
    public LuaResult SetAlpha(LuaArgs a) => Ui("ui.setAlpha", a);

    [LuaFunction("setAnchor", Class = BindingClass.Ui)]
    public LuaResult SetAnchor(LuaArgs a) => Ui("ui.setAnchor", a);

    [LuaFunction("setFocus", Class = BindingClass.Ui)]
    public LuaResult SetFocus(LuaArgs a) => Ui("ui.setFocus", a);

    [LuaFunction("setHeight", Class = BindingClass.Ui)]
    public LuaResult SetHeight(LuaArgs a) => Ui("ui.setHeight", a);

    [LuaFunction("setName", Class = BindingClass.Ui)]
    public LuaResult SetName(LuaArgs a) => Ui("ui.setName", a);

    [LuaFunction("setOpacity", Class = BindingClass.Ui)]
    public LuaResult SetOpacity(LuaArgs a) => Ui("ui.setOpacity", a);

    [LuaFunction("setVisible", Class = BindingClass.Ui)]
    public LuaResult SetVisible(LuaArgs a) => Ui("ui.setVisible", a);

    [LuaFunction("setWidth", Class = BindingClass.Ui)]
    public LuaResult SetWidth(LuaArgs a) => Ui("ui.setWidth", a);

    [LuaFunction("setXpos", Class = BindingClass.Ui)]
    public LuaResult SetXpos(LuaArgs a) => Ui("ui.setXpos", a);

    [LuaFunction("setYpos", Class = BindingClass.Ui)]
    public LuaResult SetYpos(LuaArgs a) => Ui("ui.setYpos", a);
}

/// <summary>
/// The original's <c>gfx</c> table (registered with <c>logic</c>, S 005b2990): <c>gfx.createParticel(effect, x, y [, dx, dy,
/// dz])</c> S 005aca40 starts the named particle effect at the cell's world position, plus the float offset when argument 4
/// is a number; looping; presentation only, not saved (scripts restart looping effects in <c>onLoaded</c>).
/// </summary>
[LuaLibrary("gfx")]
public sealed class GfxLibrary : MapScriptLibrary
{
    [LuaFunction("createParticel", Class = BindingClass.Ui)]
    public LuaResult CreateParticel(LuaArgs a)
    {
        bool offset = a.Raw(3) is double;
        World.Emit(new ScriptUi(-1, "gfx.createParticel", new object?[]
        {
            a.Raw(0) is null ? "" : a.String(0), (double)a.Int(1), (double)a.Int(2),
            offset ? (double)a.Float(3) : 0.0, offset ? (double)a.Float(4) : 0.0, offset ? (double)a.Float(5) : 0.0,
        }));
        return LuaResult.None;
    }
}
