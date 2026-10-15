using Godot;

namespace Sadk.Game.Screens;

/// <summary>
/// A centred line of text on a plain background: development screen.
/// </summary>
public partial class MessageScreen : PanelContainer
{
    public MessageScreen(string text)
    {
        var center = new CenterContainer();
        center.AddChild(new Label { Text = text });
        AddChild(center);
    }
}
