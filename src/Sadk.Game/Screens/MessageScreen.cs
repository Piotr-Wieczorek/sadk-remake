using Godot;

namespace Sadk.Game.Screens;

/// A centred line of text on a plain background: development screen.
public partial class MessageScreen : PanelContainer
{
    public MessageScreen(string text)
    {
        var center = new CenterContainer();
        center.AddChild(new Label { Text = text });
        AddChild(center);
    }
}
