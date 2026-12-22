using Godot;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// <c>messages</c> under the HUD root (<c>Game::SetupHud</c> S 005ed700): the message list (<see cref="MessageListView"/>, top
/// left) of the local player's messages; a message's jump moves the camera, its symbol shows on the minimap
/// (<see cref="IMinimapHud"/>, asked when a symbol comes).
/// </summary>
public sealed class MessagesWidget : IHudWidget, IMessagesHud
{
    public const string ElementName = "messages";

    /// <summary>
    /// The message list.
    /// </summary>
    public MessageListView? View { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var c = hud.Match;
        var list = View = new MessageListView(hud.Ui, hud.Element, c.Messages, c.Render.Texture);
        // Messages::Update S 005f86a0: a camera in another mode goes back to the standard one before the jump
        list.GoTo += c.View.GoToMessage;
        var frame = hud.Frame;
        list.Symbol += (type, cell) => frame.Need<IMinimapHud>(ElementName)?.View?.Symbols.Add(type, cell.X, cell.Y);
        frame.AddChild(list);
        hud.Offer<IMessagesHud>(this);
    }
}

/// <summary>
/// <c>sacrificetargetpanel</c> over the frame (<see cref="SacrificeTargetPanel"/>): it opens when the selection asks for a
/// target (action 22 of a sacrifice aimed at other players) and sends its choice through it.
/// </summary>
public sealed class SacrificeTargetsWidget : IHudWidget, ISacrificeTargetsHud
{
    public const string ElementName = "sacrificetargetpanel";

    Action<EntityId, Sadk.Engine.Registry.RegistryEntry?>? open;

    /// <summary>
    /// The target chooser.
    /// </summary>
    public SacrificeTargetPanel? Panel { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var c = hud.Match;
        IMatchHost host = c.Host;
        var setup = c.Setup;
        var colours = c.Colours;
        var frame = hud.Frame;
        int local = c.Local;
        bool campaign = setup.MapType == MapTypes.Campaign;
        bool SlotUsed(int slot) => slot < setup.Slots.Count && setup.Slots[slot].Kind != SlotKind.Closed;
        var selection = hud.Build.Selection;
        var panel = Panel = new SacrificeTargetPanel(hud.Ui, hud.Element);
        frame.AddChild(panel);
        panel.Chosen += selection.StartSacrificeAgainst;
        // sacrifice.targets, asked only while a mod layers it (the same rule the simulation asks, with the roster's enemies)
        var targetRule = c.World.Rules.Slot<Core.Game.Sacrifices.ISacrificeTargetRule>();
        Func<int, bool>? MayTarget(Sadk.Engine.Registry.RegistryEntry? def)
        {
            if (targetRule.IsBase || def?.Definition is not Sadk.Engine.Content.SacrificeDef d) return null;
            var players = c.Players;
            return i => targetRule.Top.MayTarget(new Core.Game.Sacrifices.SacrificeTargetQuery(def, d, local, i, players.Of(i).IsEnemyOf(local)));
        }
        open = (site, def) =>
        {
            // the players as the roster holds them (each tick's answer; a slot's victory state among its values)
            var players = c.Players;
            if (players.Slots == 0) return;
            var targets = SacrificeTargetPanel.Eligible(players, SlotUsed, campaign, local, MayTarget(def));
            var cursor = frame.GetLocalMousePosition();
            panel.Show(site, targets, i => SacrificeTargetPanel.DisplayName(players.Of(i)), colours.Of, cursor);
        };
        selection.SacrificeTargetRequested += (site, def) => open?.Invoke(site, def);
        hud.Offer<ISacrificeTargetsHud>(this);
    }

    /// <summary>
    /// Opens the chooser for a site at the cursor, as action 22 does; without the ordered definition it offers the enemies
    /// (a mod's <c>sacrifice.targets</c> is asked when action 22 opens it, with the definition).
    /// </summary>
    public void Open(EntityId site) => open?.Invoke(site, null);
}

/// <summary>
/// <c>questlog</c> under the HUD root, hidden (<see cref="QuestLogPanel"/>): the quest slots, with the <c>Difficulty&lt;N&gt;</c>
/// picture of the local player's <c>Player +0xec</c> (state 2 without an active player: <c>Player::ctor</c> S 005bfed0).
/// </summary>
public sealed class QuestLogWidget : IHudWidget, IQuestLogHud
{
    public const string ElementName = "questlog";

    /// <summary>
    /// The quest log.
    /// </summary>
    public QuestLogPanel? Panel { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var c = hud.Match;
        var panel = hud.Top("picture");
        panel.Visible = false;
        int difficulty = c.Players.IsActive(c.Local) ? c.Players.Of(c.Local).State : 2;
        Panel = new QuestLogPanel(hud.Ui, panel, hud.Element, hud.Quests, difficulty);
        hud.Offer<IQuestLogHud>(this);
    }

    /// <summary>
    /// The quest log shown, or hidden when it is (<c>Game::OnButtonClick</c> S 005eb850: the log's Close when it is visible,
    /// else its Show).
    /// </summary>
    public void Toggle()
    {
        if (Panel is null) return;
        if (Panel.IsOpen) Panel.Close();
        else Panel.Open();
    }
}

/// <summary>
/// <c>btQuests</c>, the child of <c>miniMapBorder</c> in the layout, right of the minimap: enabled once the quest log is
/// built, it shows or hides it (<c>Game::OnButtonClick</c> S 005eb850), also by its hotkey (<see cref="HudFrame.QuestsAction"/>,
/// while it is shown and enabled); without a quest log it is drawn disabled. <c>btOptions</c>, attached to the border later
/// by S 005ed700, lies at the same place (128, 199); the original shows the <c>!</c> of <c>btQuests</c> there (the
/// maintainer's screenshots): it is drawn above <c>btOptions</c> ([known] <c>Object::RenderRecursive</c> S 004a1370 draws the
/// children in vector order; <c>InitAndAttachToParent</c> S 004a56d0 + <c>SortChildren</c> S 004a0550 / S 0049fe40 sort them by
/// the attach-time zOrder; <c>Game::OnEnter</c> S 005eed00 runs <c>SetupHud</c> S 005ed700, which attaches <c>btOptions</c>,
/// before the XML load creates <c>btQuests</c>).
/// </summary>
public sealed class QuestsButtonWidget : IHudWidget
{
    public const string ElementName = "btQuests";

    HudFrame? frame;

    public void Build(HudWidgetContext hud)
    {
        frame = hud.Frame;
        if (hud.Frame.Need<IQuestLogHud>(ElementName)?.Panel is null || hud.Built is not BaseButton quests)
        {
            hud.Disable();
            return;
        }
        quests.Disabled = false;
        quests.SelfModulate = Colors.White;
        quests.GetParent()?.MoveChild(quests, -1);
        quests.Pressed += hud.Frame.ToggleQuestLog;
        hud.KeyAction(HudFrame.QuestsAction);
    }

    public bool Key(InputEvent e)
    {
        if (frame is null || !e.IsActionPressed(HudFrame.QuestsAction)
            || frame.Built<BaseButton>(ElementName) is not { Disabled: false } quests || !quests.IsVisibleInTree()) return false;
        frame.HotkeyClick(ElementName);
        frame.ToggleQuestLog();
        return true;
    }
}

/// <summary>
/// <c>questInfo</c> under the HUD root (<see cref="QuestInfoPanel"/>): the quest lines at the right edge, standing still while
/// the game is paused.
/// </summary>
public sealed class QuestLinesWidget : IHudWidget, IQuestLinesHud
{
    public const string ElementName = "questInfo";

    /// <summary>
    /// The quest lines.
    /// </summary>
    public QuestInfoPanel? Panel { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var match = hud.Match.Match;
        var panel = hud.Top("picture");
        panel.MouseFilter = Control.MouseFilterEnum.Ignore;
        Panel = new QuestInfoPanel(hud.Ui, panel, hud.Element, hud.Quests, () => match.Paused);
        hud.Offer<IQuestLinesHud>(this);
    }
}

/// <summary>
/// <c>chat</c> under the HUD root: the chat (<c>nUi::ChatSystem</c> at <c>Game +0xcc88</c>, created and configured by
/// <c>Game::SetupHud</c> S 005ed700 from the layout's <c>chat</c>; <see cref="ChatPanel"/>) with the offline session's chat,
/// the fade's length of the layout's root (<c>chatFadeOutTime</c>) and, offline, the typed commands (<see cref="TypedCommands"/>):
/// the world's as commands of the local player, the camera's and the map completion through the match's services.
/// </summary>
public sealed class ChatWidget : IHudWidget, IChatHud
{
    public const string ElementName = "chat";

    /// <summary>
    /// The chat.
    /// </summary>
    public ChatPanel? Panel { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var c = hud.Match;
        var ui = hud.Ui;
        var root = hud.Frame.Root!;
        var host = c.Host;
        bool network = c.Setup.Network;
        var panel = (ChatPanel)hud.Top(ChatPanel.Kind);
        var commands = c.Registries.Get(TypedCommands.Registry);
        panel.TypedLine = line => TypedCommands.Run(commands, new TypedCommandContext(line, cmd => host.Submit(cmd), c.Services));
        float? fade = root.Attr(ChatPanel.FadeOutAttribute) is not null ? root.Float(ChatPanel.FadeOutAttribute, 15f) : null;
        panel.Bind(c.Chat ?? new OfflineChat(c.Local, OfflineChat.LocalName(null)), () => !network, fade);
        Panel = panel;
        hud.Offer<IChatHud>(this);
    }
}
