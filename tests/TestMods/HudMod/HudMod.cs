using Core.Game.Rendering.Hud;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace HudMod;

/// <summary>
/// A client mod with a HUD button of its own: its patch adds <c>hudmod.btHello</c> to <c>menuingame.xml</c>, its widget puts
/// the button on the minimap's border and makes its click emit <see cref="HelloIntent"/>, which its handler counts. The widget
/// is registered by its attribute (<see cref="HudWidgetAttribute"/>): the mod's code registers nothing and keeps no handle.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    /// <summary>
    /// The button's layout element.
    /// </summary>
    public const string ButtonName = "hudmod.btHello";

    /// <summary>
    /// The intent the button emits.
    /// </summary>
    public const string HelloIntent = "hudmod.hello";

    /// <summary>
    /// How often the intent came.
    /// </summary>
    public static int Hellos { get; private set; }

    public void OnLoad(ModContext ctx)
    {
    }

    [Handler(HelloIntent)]
    void Hello()
    {
        Hellos++;
        Console.WriteLine($"hudmod.hello: {Hellos}");
    }
}

/// <summary>
/// The button's widget: built under the minimap's border, its click emits the mod's intent.
/// </summary>
[HudWidget(ClientEntry.ButtonName, Order = 1000)]
public sealed class HelloButton : IHudWidget
{
    public void Build(HudWidgetContext hud)
    {
        var button = hud.Under("miniMapBorder", "roundingamebutton");
        hud.Press(() => hud.Intents.Emit(ClientEntry.HelloIntent));
        button.Ready += () => Console.WriteLine($"hudmod.btHello: built, {button.GetGlobalRect()}");
    }
}
