using Core.Game.ReadModel.Queries;
using Sadk.Engine.Simulation.ReadModel;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The sacrifice target chooser (<c>nMenu::SacrificeTargetPanel</c>, <c>menuingame.xml &lt;sacrificetargetpanel&gt;</c>;
/// ingame-ui.md §3.8.9): the frame <c>ui_ingame5 312 156 104 87</c> (border 10, stretched), 104 wide, and the member
/// <c>entry</c> (a button of 100 × 20, centred across, hover <c>ui_ingame5 312 256 102 16</c>, its text in Subline_Garamond)
/// cloned once per target.
/// <list type="bullet">
/// <item><c>ShowTargetChoice</c> S 00627210 (action 22 on a sacrifice aimed at other players): one entry per player 0..7 whose
/// slot is used, who is active, shown in player lists (<c>Player::IsShownInPlayerLists</c> S 005be7a0: not a nameless player
/// of a campaign map), an enemy of the local player (<c>Player::IsEnemyOf</c> S 005be280) and still playing
/// (<c>VictoryConditions +0xe8 + i × 4</c> = 0), its text the player's name in the player's colour; then the panel is laid out
/// and faded in over 0.2 s.</item>
/// <item><c>LayoutButtons</c> S 00626ea0: the entries one under the other from the top, each at its own x; the panel as high as
/// they are and centred on the cursor.</item>
/// <item><c>OnChildClicked</c> S 00626c20: <c>0x20026 GE_Sacrifice_StartOrdered</c> for the building and the entry's player,
/// and the panel faded out over 0.2 s.</item>
/// <item><c>OnKeyDown</c> S 00626d60: Esc fades the panel out over 0.2 s and is consumed.</item>
/// </list>
/// An empty choice still opens (a frame of height 0) as the original's does.
/// </summary>
public sealed partial class SacrificeTargetPanel : Control
{
    /// <summary>
    /// The fades (S 00627210, S 00626c20: 0.2 s).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    readonly UiBuilder ui = null!;
    readonly UiElement entry = null!;
    readonly List<(UiButton Button, int Player)> entries = new();
    EntityId building;

    public SacrificeTargetPanel() { }

    /// <param name="ui">builds the entries</param>
    /// <param name="e">the layout's <c>sacrificetargetpanel</c></param>
    public SacrificeTargetPanel(UiBuilder ui, UiElement e)
    {
        this.ui = ui;
        entry = e.Child("entry");
        Name = "sacrificetargetpanel";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        Size = e.Rect(ui.Screen, ui.Screen).Size;
        ui.Shape(this, e.Child("shape"), e);
    }

    /// <summary>
    /// The players offered, in order.
    /// </summary>
    public IReadOnlyList<int> Targets => entries.Select(t => t.Player).ToList();

    /// <summary>
    /// The player chose a target: the building and the player (<c>0x20026</c> goes out from here).
    /// </summary>
    public event Action<EntityId, int>? Chosen;

    /// <summary>
    /// The players <c>ShowTargetChoice</c> offers to the local player <paramref name="local"/>.
    /// </summary>
    /// <param name="players">the player table</param>
    /// <param name="victory">the victory states, or null</param>
    /// <param name="slotUsed">a slot of the map's setup is used (<c>MapInfo</c>'s player kind is not 0)</param>
    /// <param name="campaign">the map is a campaign map (map type 1)</param>
    /// <param name="local">the local player</param>
    [ReadsWorld]
    public static IReadOnlyList<int> Eligible(IPlayersView players, IVictoryView? victory, Func<int, bool> slotUsed, bool campaign, int local)
    {
        var result = new List<int>();
        if (!players.IsActive(local)) return result;
        var me = players.PlayerOf(local);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            if (!slotUsed(i) || !players.IsActive(i)) continue;
            var p = players.PlayerOf(i);
            if (campaign && p.Name.Length == 0) continue;
            // Player::IsEnemyOf S 005be280: another index and another team, or no team
            if (p.Index == me.Index || p.Team == me.Team && p.Team != -1) continue;
            if ((victory?.StateOf(i) ?? 0) != 0) continue;
            result.Add(i);
        }
        return result;
    }

    /// <summary>
    /// <see cref="Eligible(IPlayersView, IVictoryView, Func{int, bool}, bool, int)"/> from the match's player roster (the rows
    /// carry each slot's victory state and its enemies as <c>players.hostility</c> answers, the original's team formula
    /// S 005be280 in the base game); with <paramref name="mayTarget"/> (a mod's <c>sacrifice.targets</c>) the players it allows
    /// instead of the enemies.
    /// </summary>
    public static IReadOnlyList<int> Eligible(PlayerRoster players, Func<int, bool> slotUsed, bool campaign, int local,
        Func<int, bool>? mayTarget = null)
    {
        var result = new List<int>();
        if (!players.IsActive(local)) return result;
        for (int i = 0; i < players.Slots; i++)
        {
            if (!slotUsed(i) || !players.IsActive(i)) continue;
            var p = players.Of(i);
            if (campaign && p.Name.Length == 0) continue;
            if (mayTarget is null ? !p.IsEnemyOf(local) : !mayTarget(i)) continue;
            if (p.VictoryState != 0) continue;
            result.Add(i);
        }
        return result;
    }

    /// <summary>
    /// <c>ShowTargetChoice</c> S 00627210: the entries of <paramref name="targets"/> for <paramref name="site"/>, the panel
    /// centred on <paramref name="cursor"/> (in its parent's pixels) and faded in.
    /// </summary>
    public void Show(EntityId site, IReadOnlyList<int> targets, Func<int, string> name, Func<int, Color> colour, Vector2 cursor)
    {
        building = site;
        foreach (var (b, _) in entries) b.QueueFree();
        entries.Clear();
        float y = 0;
        foreach (int player in targets)
        {
            var b = (UiButton)ui.Build(entry, this, Size, "button");
            b.Name = $"entry{player}";
            b.Visible = true;
            b.Position = new Vector2(b.Position.X, y);
            y += b.Size.Y;
            if (b.Label is { } label)
            {
                label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
                label.Text = name(player);
                label.SelfModulate = colour(player);
            }
            int target = player;
            b.Pressed += () => Choose(target);
            entries.Add((b, player));
        }
        // LayoutButtons S 00626ea0: as high as the entries, centred on the cursor
        Size = new Vector2(Size.X, y);
        Position = cursor - Size / 2;
        UiFader.Of(this).In(FadeSeconds, from: 0f);
        GetParent()?.MoveChild(this, -1);
    }

    /// <summary>
    /// <c>OnChildClicked</c> S 00626c20: an entry's click.
    /// </summary>
    public void Choose(int player)
    {
        if (!Visible || entries.All(t => t.Player != player)) return;
        Chosen?.Invoke(building, player);
        Close();
    }

    /// <summary>
    /// The panel faded out.
    /// </summary>
    public void Close()
    {
        UiFader.Of(this).Out(FadeSeconds);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed(InputActions.Name("ui_cancel"))) return;
        GetViewport().SetInputAsHandled();
        Close();
    }

    /// <summary>
    /// <c>Player_GetDisplayName</c>: the name, a computer's localised.
    /// </summary>
    [ReadsWorld]
    public static string DisplayName(IPlayerView p) => p.NameIsKey ? Locale.Fetch(p.Name) : p.Name;

    /// <summary>
    /// <see cref="DisplayName(IPlayerView)"/> of a player's row in the roster.
    /// </summary>
    public static string DisplayName(in PlayerRow p) => p.NameIsKey ? Locale.Fetch(p.Name) : p.Name;
}
