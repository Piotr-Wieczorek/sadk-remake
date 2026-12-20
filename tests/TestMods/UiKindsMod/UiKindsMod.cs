using Core.MainMenu;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Presentation.Campaign;
using Sadk.Presentation.Lobby;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Ui;

namespace UiKindsMod;

/// <summary>
/// A client mod over the one layout interpreter (docs/remake/mod-api.md M12, api-26): its widget kind
/// (<see cref="DialWidget"/>, <c>controltype="uikindsmod.dial"</c>) in a layout of its own (<see cref="LayoutFile"/>), whose
/// button sends <see cref="HelloIntent"/> by its <c>action</c>; a button style (<see cref="Style"/>) and a font
/// (<see cref="TitleFont"/>) as theme data; an entry of the main menu's "Mods &amp; tools" panel (its <c>intents.xml</c>)
/// that leads to a main menu panel of its own. Over the profile, host and menu (api-38): that panel's controller
/// (<see cref="Gallery"/>) and camera preset (<see cref="Preset"/>), a section of the player's profile (<see cref="Section"/>,
/// the hellos counted there), a consumer of the mod set (<see cref="Consumer"/>) and a <c>lod_class</c> of the lobby village
/// (<see cref="LodClass"/>). The mod keeps no handle: its registrations go with it.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    /// <summary>
    /// The widget kind.
    /// </summary>
    public const string Kind = "uikindsmod.dial";

    /// <summary>
    /// The mod's layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/uikindsmod.xml";

    /// <summary>
    /// The intent the layout's button sends.
    /// </summary>
    public const string HelloIntent = "uikindsmod.hello";

    /// <summary>
    /// The mod's button style (a number no original style has).
    /// </summary>
    public const string Style = "40";

    /// <summary>
    /// The mod's font, which the layout's title names.
    /// </summary>
    public const string TitleFont = "UiKindsMod_Title";

    /// <summary>
    /// The mod's main menu panel's controller.
    /// </summary>
    public const string Gallery = "uikindsmod.gallery";

    /// <summary>
    /// The mod's camera preset of the lobby village, which its panel declares.
    /// </summary>
    public const int Preset = 3;

    /// <summary>
    /// The mod's section of the profile.
    /// </summary>
    public const string Section = "uikindsmod";

    /// <summary>
    /// The mod's consumer of the mod set.
    /// </summary>
    public const string Consumer = "uikindsmod.sets";

    /// <summary>
    /// The mod's <c>lod_class</c>, drawn as the minor vegetation is.
    /// </summary>
    public const string LodClass = "uikindsmod_shrub";

    /// <summary>
    /// What the button's intents added up to.
    /// </summary>
    public static int Hellos { get; private set; }

    /// <summary>
    /// How many sets the mod's consumer took and has not released.
    /// </summary>
    public static int SetsInUse { get; private set; }

    ModContext ctx = null!;

    public void OnLoad(ModContext ctx)
    {
        this.ctx = ctx;
        ctx.Register(UiWidgetKinds.Registry, Kind, () => new DialWidget());
        ctx.Register(UiButtonStyles.Registry, Style, UiButtonStyles.Default with { Font = "Chapter_Garamond", Colour = Colors.Gold, CaptionRaise = 0f });
        ctx.Register(UiLayoutFonts.Registry, TitleFont, new UiLayoutFont(ThemeVariations.GaramondHead, GaramondRole.Head));
        ctx.Register(MenuPanelControllers.Registry, Gallery, () => new GalleryController());
        ctx.Register(LobbyCameraPresets.Registry, Preset.ToString(System.Globalization.CultureInfo.InvariantCulture),
            new LobbyCameraPreset(new System.Numerics.Vector3(-30f, 3.5f, -30f), -0.08f, -6.3f));
        ctx.Register(LobbyLodClasses.Registry, LodClass, LobbyRenderCategory.VegetationMinor);
        // after the host's consumers (the registry's default order), released before them
        ctx.Register(ModSetConsumers.Registry, Consumer, new ModSetConsumer(_ => SetsInUse++, _ => SetsInUse--));
    }

    [Handler(HelloIntent)]
    void Hello(HelloParams p)
    {
        Hellos += p.By;
        // kept per player in the mod's own section of the profile (the set's service)
        if (ctx.Services.Get<UserProfile>() is { } profile)
        {
            profile.Section(Section).SetAttributeValue("hellos", Hellos);
            profile.Save();
        }
        Console.WriteLine($"uikindsmod: hello {Hellos}");
    }
}

/// <summary>
/// The parameters of <see cref="ClientEntry.HelloIntent"/>.
/// </summary>
public sealed record HelloParams(int By = 1);

/// <summary>
/// The mod's panel: its layout built by the engine's interpreter, closed by <c>engine.close?overlay=uikindsmod.panel</c>.
/// </summary>
[Overlay("uikindsmod.panel", Modal = true)]
public sealed class PanelOverlay : Overlay<PanelParams>
{
    readonly ModContext ctx;

    public PanelOverlay(ModContext ctx) => this.ctx = ctx;

    protected override object? Open(PanelParams p)
    {
        var rc = new RenderContext(ctx);
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture) { Intents = Intents };
        var root = new Control { Name = "UiKindsMod", MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        if (rc.Document(ClientEntry.LayoutFile)?.Root?.Element("panel") is { } panel)
            ui.Build(ui.Templates.Element(panel), root, ui.Screen);
        return root;
    }
}

/// <summary>
/// The parameters of the mod's panel (none).
/// </summary>
public sealed record PanelParams;

/// <summary>
/// The controller of the mod's main menu panel: it counts its builds and shows (printed, for the game run's log).
/// </summary>
public sealed class GalleryController : IMenuPanelController
{
    /// <summary>
    /// How often a gallery panel was shown.
    /// </summary>
    public static int Entered { get; private set; }

    public void Build(MenuPanelContext panel) => Console.WriteLine($"uikindsmod: gallery built on {panel.Node.Name}");

    public void Enter(float seconds) => Console.WriteLine($"uikindsmod: gallery shown {++Entered}");

    public void Leave(float seconds) => Console.WriteLine("uikindsmod: gallery left");
}

/// <summary>
/// The mod's widget: a plain frame of the layout (<see cref="UiNode"/>) that reads an attribute of its own.
/// </summary>
public partial class DialWidget : UiNode
{
    /// <summary>
    /// The layout's <c>notches</c>.
    /// </summary>
    public int Notches { get; private set; }

    public override void Setup(UiBuilder ui, UiElement e)
    {
        base.Setup(ui, e);
        Notches = e.Int("notches", 0);
        for (int i = 0; i < Notches; i++)
            AddChild(new ColorRect { Name = $"notch{i}", Color = Colors.Gold, Position = new Vector2(8 + i * 15, 52), Size = new Vector2(10, 16), MouseFilter = MouseFilterEnum.Ignore });
    }
}
