using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

// at the start the main menu shows (other mods may route or replace this listener by its id)
[assembly: On("engine.start", Id = "core.mainmenu.boot", Emit = "core.mainmenu.main")]

namespace Core.MainMenu;

/// <summary>
/// core.mainmenu (docs/remake/mods.md §11a): the main menu as a mode, and the entries other mods add to it with
/// <c>core.mainmenu.addmenuitem</c>. A first stub: the original's menu layout comes when the UI format exists, and its
/// background, the lobby map rendered live (<c>menumain.xml</c>: <c>BG_3D</c>, <c>campaignName="Main"</c>), when maps render; until
/// then the menu is a column of buttons in the original's Chapter Garamond on a plain colour.
/// <para>
/// Its texts are text keys (docs/remake/assets.md §8), which the buttons and labels translate themselves: the original's
/// where it has one (<c>!SplashText</c>, <c>!SETTINGS</c>, <c>!EXIT</c>), the mod's own otherwise (<c>!core.mainmenu.mods</c>, in
/// <c>assets/game/language/&lt;lang&gt;/core.mainmenu.txt</c>). Its own entries ("Settings", the engine's options screen;
/// "Mods"; "Quit") are added like any other mod's, by listeners in its <c>intents.xml</c>.
/// </para>
/// </summary>
public sealed class MainMenuMod : IClientMod
{
    readonly List<MenuItem> items = new();

    /// <summary>
    /// The entries in their order (lower first, then as added).
    /// </summary>
    public IReadOnlyList<MenuItem> Items => items.Select((item, i) => (item, i)).OrderBy(x => x.item.Order).ThenBy(x => x.i).Select(x => x.item).ToList();

    /// <summary>
    /// The entries changed; an open menu shows them again.
    /// </summary>
    public event Action? Changed;

    public void OnLoad(ModContext ctx) { }

    /// <summary>
    /// Adds an entry, or replaces the entry of the same id (so a mod may add its entries at every start).
    /// </summary>
    [Handler("core.mainmenu.addmenuitem")]
    void AddMenuItem(MenuItem item)
    {
        items.RemoveAll(i => i.Id == item.Id);
        items.Add(item);
        Changed?.Invoke();
    }
}

/// <summary>
/// An entry of the main menu: its button shows <c>Text</c> (a text key such as <c>!SINGLE PLAYER</c> is translated, other
/// text is shown as it is) and emits <c>Emit</c> (a mode, an overlay or a handler) with <c>Params</c>
/// (<c>name=value&amp;name=value</c>); <c>Order</c> places it (the menu's own "Settings", "Mods" and "Quit" are 800, 900 and
/// 1000).
/// </summary>
public sealed record MenuItem(string Id, string Text, string Emit, string? Params = null, int Order = 100);

[Mode("core.mainmenu.main")]
public sealed class MainMenuMode : Mode
{
    /// <summary>
    /// The menu's font, in the language folder (the player's language when it has the font, else the installation's).
    /// </summary>
    public const string Font = "fonts/Chapter_Garamond.fnt";

    readonly MainMenuMod mod;
    readonly AssetCache? assets;
    readonly Sadk.Engine.Text.TextService? text;
    MainMenuView? view;

    public MainMenuMode(MainMenuMod mod, ModContext ctx)
    {
        this.mod = mod;
        assets = ctx.Assets;
        text = ctx.Text;
    }

    public override object? Enter(Intent intent)
    {
        view = new MainMenuView
        {
            Menu = mod,
            Intents = Intents,
            Font = text is null ? null : Load<FontFile>(text.LanguageFile(Font), AssetKinds.Font),
        };
        mod.Changed += view.Rebuild;
        return view;
    }

    public override void Exit()
    {
        if (view is not null) mod.Changed -= view.Rebuild;
        view = null;
    }

    T? Load<T>(string path, AssetKind kind) where T : class
    {
        try { return assets?.Load<T>(path, kind); }
        catch (AssetLoadException e)
        {
            GD.PrintErr($"[core.mainmenu] {e.Message}");
            return null;
        }
    }
}

/// <summary>
/// The menu's view: a node type of the mod's own (mods may define node types, decision 2026-10-15). It builds its
/// buttons when it enters the tree and again when the entries change.
/// </summary>
public partial class MainMenuView : Control
{
    public MainMenuMod Menu { get; set; } = null!;
    public IntentEmitter Intents { get; set; } = null!;
    public FontFile? Font { get; set; }

    VBoxContainer entries = null!;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        if (Font is not null)
            Theme = new Theme { DefaultFont = Font, DefaultFontSize = Font.FixedSize > 0 ? Font.FixedSize : 22 };
        var back = new ColorRect { Color = new Color(0.16f, 0.12f, 0.08f), MouseFilter = MouseFilterEnum.Ignore };
        back.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(back);

        var column = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(360, 0) };
        column.AddThemeConstantOverride("separation", 14);
        // text keys: the labels translate themselves and follow a language switch
        var title = new Label { Text = "!SplashText", HorizontalAlignment = HorizontalAlignment.Center };
        if (Font is not null) title.AddThemeFontSizeOverride("font_size", 2 * (Font.FixedSize > 0 ? Font.FixedSize : 22));
        column.AddChild(title);
        column.AddChild(new Control { CustomMinimumSize = new Vector2(0, 24) });
        entries = new VBoxContainer();
        entries.AddThemeConstantOverride("separation", 10);
        column.AddChild(entries);
        var center = new CenterContainer();
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        center.AddChild(column);
        AddChild(center);

        var build = new Label { Text = "!core.mainmenu.build", Modulate = new Color(1, 1, 1, 0.7f) };
        build.SetAnchorsPreset(LayoutPreset.BottomLeft);
        build.Position = new Vector2(16, -40);
        AddChild(build);
        Rebuild();
    }

    public void Rebuild()
    {
        if (entries is null) return;
        foreach (var c in entries.GetChildren()) { entries.RemoveChild(c); c.QueueFree(); }
        foreach (var item in Menu.Items)
        {
            var b = new Button { Text = item.Text, CustomMinimumSize = new Vector2(320, 44) };
            var intent = Intent.Parse(item.Params is { Length: > 0 } p ? $"{item.Emit}?{p}" : item.Emit);
            b.Pressed += () => Intents.Emit(intent);
            entries.AddChild(b);
        }
    }
}
