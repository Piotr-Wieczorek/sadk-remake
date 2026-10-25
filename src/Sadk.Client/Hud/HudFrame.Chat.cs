using Core.Game.Rendering.Panels;
using Sadk.Session;

namespace Core.Game.Rendering.Hud;

public sealed partial class HudFrame
{
    /// <summary>
    /// The chat, once attached.
    /// </summary>
    public ChatPanel? Chat { get; private set; }

    /// <summary>
    /// Attaches the chat (<c>nUi::ChatSystem</c> at <c>Game +0xcc88</c>, created and configured by <c>Game::SetupHud</c>
    /// S 005ed700 from the layout's <c>chat</c>; <see cref="ChatPanel"/>) under the HUD root, with the session's chat, the
    /// offline test of the typed cheats and the fade's length of the layout's root (<c>chatFadeOutTime</c>).
    /// </summary>
    /// <param name="ui">builds the panel</param>
    /// <param name="chat">the session's chat</param>
    /// <param name="offline">the session is offline (the cheats' gate)</param>
    /// <param name="cheats">the typed cheats' effects</param>
    public void AttachChat(UiBuilder ui, IChatTransport chat, Func<bool> offline, TypedCheats cheats)
    {
        if (Root is null || !Root.Child("chat").Exists) return;
        ui.Kinds.TryAdd("chat", () => new ChatPanel());
        ui.Kinds.TryAdd("editex", () => new UiEdit());
        var panel = (ChatPanel)Top(ui, Root.Child("chat"), "chat");
        panel.Cheats = cheats;
        float? fade = Root.Attr(ChatPanel.FadeOutAttribute) is not null ? Root.Float(ChatPanel.FadeOutAttribute, 15f) : null;
        panel.Bind(chat, offline, fade);
        Chat = panel;
    }
}
