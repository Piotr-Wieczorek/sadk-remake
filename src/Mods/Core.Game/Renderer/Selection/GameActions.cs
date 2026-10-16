using Godot;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The original's action numbers of the four action buttons (<c>nMenu::ActionButton</c>, ingame-ui.md §3.7, game-commands.md
/// §5.1): the index into <c>g_ActionNames</c> (31 strings, S 0087fe78, filled by S 007c81c0) and
/// <c>g_IngameCommandNames</c> (S 0087fb10), and into the icon table of <c>&lt;actionbuttons&gt;</c>.
/// </summary>
public static class GameActions
{
    public const int None = 0;
    public const int ShipRouteStartExpedition = 1;
    public const int ShipRouteStopExpedition = 2;
    public const int ShipRouteFinishExpedition = 3;
    public const int BuildingDestroy = 4;
    public const int BuildingUpgrade = 5;
    public const int ConstructionPause = 6;
    public const int ConstructionResume = 7;
    public const int FlagDestroy = 8;
    public const int FlagBuildStreet = 9;
    public const int FlagSendGeologist = 10;
    public const int AttackBegin = 11;
    public const int FightRetreat = 12;
    public const int MilitarySetToSwordsMen = 13;
    public const int MilitarySetToBowMen = 14;
    public const int CasernEnableTrainingSword = 15;
    public const int CasernDisableTrainingSword = 16;
    public const int CasernEnableTrainingBow = 17;
    public const int CasernDisableTrainingBow = 18;
    public const int CasernEnableUpgrading = 19;
    public const int CasernDisableUpgrading = 20;
    public const int SacrificeAbortResearch = 21;
    public const int SacrificeStart = 22;
    public const int SacrificeAbortSacrifice = 23;
    public const int ProductionPause = 24;
    public const int ProductionResume = 25;
    public const int CatapultPause = 26;
    public const int CatapultResume = 27;
    public const int StreetDestroy = 28;
    public const int FlagCreate = 29;
    public const int UpgradeCancel = 30;

    /// <summary>
    /// How many actions there are (0..30).
    /// </summary>
    public const int Count = 31;

    /// <summary>
    /// <c>g_ActionNames</c> (S 0087fe78): the names the layout's failure texts are keyed by (<c>&lt;Name&gt;_&lt;code&gt;</c> under
    /// <c>actionfailurecodes</c>).
    /// </summary>
    public static IReadOnlyList<string> Names { get; } = new[]
    {
        "Action_None", "Action_ShipRoute_StartExpedition", "Action_ShipRoute_StopExpedition", "Action_ShipRoute_FinishExpedition",
        "Action_Building_Destroy", "Action_Building_Upgrade", "Action_Construction_Pause", "Action_Construction_Resume",
        "Action_Flag_Destroy", "Action_Flag_BuildStreet", "Action_Flag_SendGeologist", "Action_Attack_Begin", "Action_Fight_Retreat",
        "Action_Military_SetToSwordsMen", "Action_Military_SetToBowMen", "Action_Casern_EnableTraining_Sword",
        "Action_Casern_DisableTraining_Sword", "Action_Casern_EnableTraining_Bow", "Action_Casern_DisableTraining_Bow",
        "Action_Casern_EnableUpgrading", "Action_Casern_DisableUpgrading", "Action_Sacrifice_AbortResearch", "Action_Sacrifice_Start",
        "Action_Sacrifice_AbortSacrifice", "Action_Production_Pause", "Action_Production_Resume", "Action_Catapult_Pause",
        "Action_Catapult_Resume", "Action_Street_Destroy", "Action_Flag_Create", "Action_Upgrade_Cancel",
    };

    /// <summary>
    /// <c>g_IngameCommandNames</c> (S 0087fb10, initialiser S 007c7e35): the tooltip of a button, a key of the original's text
    /// tables; empty for action 0.
    /// </summary>
    public static IReadOnlyList<string> Tooltips { get; } = new[]
    {
        "", "!START EXPEDITION", "!STOP EXPEDITION", "!FINISH EXPEDITION", "!DESTROY BUILDING", "!UPGRADE BUILDING",
        "!PAUSE CONSTRUCTION", "!RESUME CONSTRUCTION", "!REMOVE FLAG", "!BUILD STREET", "!SEND SCHOLAR", "!BEGIN ATTACK", "!RETREAT",
        "!SET TO SWORDSMEN", "!SET TO BOWMEN", "!ENABLE SWORD TRAINING", "!DISABLE SWORD TRAINING", "!ENABLE BOW TRAINING",
        "!DISABLE BOW TRAINING", "!ENABLE UPGRADING", "!DISABLE UPGRADING", "!SACRIFICE ABORT RESEARCH", "!SACRIFICE START",
        "!SACRIFICE ABORT", "!PRODUCTION PAUSE", "!PRODUCTION RESUME", "!CATAPULT PAUSE", "!CATAPULT RESUME", "!DESTROY STREET",
        "!CREATE FLAG", "!CANCEL UPGRADE",
    };

    // the fixed (column, row) of each action's icon (S 00622f40, ingame-ui.md §3.7)
    static readonly (int Column, int Row)[] cells =
    {
        (8, 4), (5, 2), (6, 2), (7, 2), (8, 2), (8, 3), (1, 0), (0, 0), (8, 1), (2, 2), (1, 2), (3, 3), (2, 3), (5, -1), (6, -1),
        (3, 4), (4, 4), (5, 4), (6, 4), (7, 4), (8, 4), (7, 6), (8, 5), (8, 6), (6, 1), (5, 1), (0, 3), (1, 3), (3, 2), (7, 1), (7, 3),
    };

    /// <summary>
    /// The icon cell of an action in the table of <c>&lt;actionbuttons&gt;</c>.
    /// </summary>
    public static (int Column, int Row) Cell(int action) => action >= 0 && action < Count ? cells[action] : cells[0];

    /// <summary>
    /// The icon's rectangle: <c>start + (column, row) · spacing</c>, <c>size</c> (the shipped <c>start="576 288"</c>,
    /// <c>spacing="48 48"</c>, <c>size="44 45"</c> come from the layout).
    /// </summary>
    public static Rect2 IconRect(int action, Vector2 start, Vector2 spacing, Vector2 size)
    {
        var (col, row) = Cell(action);
        return new Rect2(start.X + col * spacing.X, start.Y + row * spacing.Y, size.X, size.Y);
    }

    /// <summary>
    /// The actions whose highlight is red (<c>SetAction</c>, ingame-ui.md §3.7); green for the others.
    /// </summary>
    public static bool IsRed(int action) => action is 2 or 4 or 8 or 12 or 21 or 23 or 28 or 30;

    /// <summary>
    /// The actions that ask for a confirmation before they run (destroy building, destroy flag, retreat, abort research, abort
    /// sacrifice, destroy street; ingame-ui.md §3.7). The red set and this set differ: 2 and 30 are red without confirmation.
    /// </summary>
    public static bool NeedsConfirmation(int action) => action is 4 or 8 or 12 or 21 or 23 or 28;

    /// <summary>
    /// The failure text key of an action and a code (the <c>tag</c> of <c>&lt;Name&gt;_&lt;code&gt;</c> under
    /// <c>actionfailurecodes</c>, read once into a table, S 00624470), or null when the layout has none.
    /// </summary>
    public static string? FailureText(IReadOnlyDictionary<string, string> failureTexts, int action, int code) =>
        action > 0 && action < Count && failureTexts.TryGetValue($"{Names[action]}_{code}", out var t) ? t : null;
}
