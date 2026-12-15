using System.Globalization;
using System.Xml.Linq;
using Godot;
using Sadk.Engine;
using Sadk.Formats.Settings;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering;

/// <summary>
/// The players' colours by colour index (a player's <c>Player +4</c>, a slot's colour), each in the world and in the interface
/// (docs/remake/renderer.md §7.3, "Player colours"). The original has eight: in the world <c>g_PlayerColors</c> S 0087ead8 as
/// <c>scripts/menu.cfg</c> sets it (flags S 00682ca0, territory borders S 006d8d00, the settlers' clothes), in the interface the
/// table S 0087f8c8 as <c>ui/layout/iconconfig.xml &lt;PlayerColors&gt;</c> sets it (names, statistics curves S 0060ee20, the
/// soldiers' overlays S 0060ed40). After them come the colours of core.game's presentation document
/// <c>visuals/player-colours.xml</c> (<see cref="DocumentPath"/>), which a mod patches like any other: core.game adds four, so
/// twelve players can each have their own; an entry with an index below eight replaces the original's colour.
/// <para>
/// The palette runs from 0 to the highest index given; an index no one gives is white (the original's fallback,
/// <c>Render_GetPlayerColorOrWhite</c> S 006d8d00), and so is every index outside it. Every choice of a colour (the free game's
/// and the room's colour buttons, the map editor's start positions) offers the whole palette.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class PlayerPalette
{
    /// <summary>
    /// The presentation document with the colours after the original's.
    /// </summary>
    public const string DocumentPath = "visuals/player-colours.xml";

    /// <summary>
    /// The original's number of colour indices (<c>g_PlayerColors</c> S 0087ead8: eight entries).
    /// </summary>
    public const int OriginalCount = 8;

    PlayerPalette(Color[] world, Color[] ui, List<string> problems)
    {
        World = world;
        Interface = ui;
        Problems = problems;
    }

    /// <summary>
    /// The colours in the world, by colour index.
    /// </summary>
    public IReadOnlyList<Color> World { get; }

    /// <summary>
    /// The colours in the interface, by colour index (as many as <see cref="World"/>).
    /// </summary>
    public IReadOnlyList<Color> Interface { get; }

    /// <summary>
    /// The number of colours.
    /// </summary>
    public int Count => World.Count;

    /// <summary>
    /// What did not read in the document: an entry without a usable id or world colour, an index no one gives.
    /// </summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>
    /// A colour index's colour in the world; white outside the palette.
    /// </summary>
    public Color Of(int index) => index >= 0 && index < World.Count ? World[index] : Colors.White;

    /// <summary>
    /// A colour index's colour in the interface; white outside the palette.
    /// </summary>
    public Color InterfaceOf(int index) => index >= 0 && index < Interface.Count ? Interface[index] : Colors.White;

    /// <summary>
    /// The palette of a render context, read once: the original's tables from the installation, then the document.
    /// </summary>
    public static PlayerPalette Of(RenderContext rc) => rc.Shared(() =>
    {
        string? menu = rc.Vfs.Find("game/scripts/menu.cfg") is { } e ? System.Text.Encoding.Latin1.GetString(rc.Vfs.ReadAllBytes(e)) : null;
        var world = SettlerColours.PlayerColours(menu).Select(c => new Color(c[0], c[1], c[2])).ToArray();
        var ui = Panels.UiPlayerColours.Read(rc.Document(UiLayout.IconConfigFile));
        var palette = Build(world, ui, rc.Document(DocumentPath));
        foreach (var p in palette.Problems) GD.PushWarning($"{DocumentPath}: {p}");
        return palette;
    });

    /// <summary>
    /// The palette from the original's tables (the world's and the interface's, eight each) and the document (null: none).
    /// </summary>
    public static PlayerPalette Build(IReadOnlyList<Color> world, IReadOnlyList<Color> ui, XDocument? document)
    {
        var problems = new List<string>();
        var worldBy = new SortedDictionary<int, Color>();
        var uiBy = new Dictionary<int, Color>();
        for (int i = 0; i < world.Count; i++) worldBy[i] = world[i];
        for (int i = 0; i < ui.Count; i++) uiBy[i] = ui[i];
        foreach (var e in document?.Root?.Elements("Colour") ?? [])
        {
            string? id = (string?)e.Attribute("id");
            if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                problems.Add($"<Colour id=\"{id}\">: the id is no colour index");
                continue;
            }
            if (Panels.UiPlayerColours.ParseColour((string?)e.Attribute("world")) is not { } w)
            {
                problems.Add($"<Colour id=\"{index}\">: no world colour");
                continue;
            }
            worldBy[index] = w with { A = 1f };
            uiBy[index] = Panels.UiPlayerColours.ParseColour((string?)e.Attribute("interface")) ?? w with { A = 1f };
        }
        int count = worldBy.Count == 0 ? 0 : worldBy.Keys.Max() + 1;
        var worldColours = new Color[count];
        var uiColours = new Color[count];
        for (int i = 0; i < count; i++)
        {
            if (!worldBy.TryGetValue(i, out var w))
            {
                problems.Add($"colour index {i}: given by no one, white");
                w = Colors.White;
            }
            worldColours[i] = w;
            uiColours[i] = uiBy.TryGetValue(i, out var u) ? u : w;
        }
        return new PlayerPalette(worldColours, uiColours, problems);
    }
}
