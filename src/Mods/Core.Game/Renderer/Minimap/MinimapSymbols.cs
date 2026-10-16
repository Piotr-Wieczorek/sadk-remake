using System.Globalization;
using System.Xml.Linq;

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// One symbol type of <c>mapSymbols.xml</c> (<c>MapSymbolData</c>, S 005f55a0; hud-panels.md §2.7): type, name, texture,
/// source rectangle, centre and lifetime in menu updates (−1 permanent).
/// </summary>
public sealed record MapSymbolDef(int Type, string Name, string Texture, float X, float Y, float W, float H, float CenterX, float CenterY, int Lifetime);

/// <summary>
/// The minimap's symbol list (<c>nMenu::System +0x48</c>, <c>MinimapSymbol</c> 0x14 bytes; hud-panels.md §2.7, §3.7): a symbol
/// of a type at a cell with its remaining lifetime. <see cref="Add"/> ignores a negative cell (<c>MinimapSymbolList_Add</c>
/// S 005f5af0); <see cref="TickExpire"/> counts the lifetimes down once per menu update and removes a symbol at 0, a negative
/// lifetime is permanent (<c>MinimapSymbolList_TickExpire</c> S 005f2690).
/// </summary>
public sealed class MinimapSymbols
{
    /// <summary>
    /// The definitions' file.
    /// </summary>
    public const string File = "game/ui/layout/mapSymbols.xml";

    readonly Dictionary<int, MapSymbolDef> defs = new();
    readonly List<(int Type, float X, float Y, int Remaining)> symbols = new();

    public IReadOnlyDictionary<int, MapSymbolDef> Definitions => defs;

    public IReadOnlyList<(int Type, float X, float Y, int Remaining)> Symbols => symbols;

    /// <summary>
    /// Reads the definitions (<c>&lt;symbol type name texture mapping center lifetime&gt;</c>).
    /// </summary>
    public static MinimapSymbols Read(XDocument? doc)
    {
        var s = new MinimapSymbols();
        foreach (var e in doc?.Root?.Elements("symbol") ?? Enumerable.Empty<XElement>())
        {
            var m = Numbers((string?)e.Attribute("mapping"));
            var c = Numbers((string?)e.Attribute("center"));
            if (!int.TryParse((string?)e.Attribute("type"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int type) || m.Length != 4) continue;
            int.TryParse((string?)e.Attribute("lifetime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int life);
            s.defs[type] = new MapSymbolDef(type, (string?)e.Attribute("name") ?? "", (string?)e.Attribute("texture") ?? "", m[0], m[1], m[2], m[3],
                c.Length == 2 ? c[0] : 0, c.Length == 2 ? c[1] : 0, life);
        }
        return s;
    }

    /// <summary>
    /// <c>menu.addMinimapSymbol</c> / a new message: a symbol of the type at the cell, with the type's lifetime.
    /// </summary>
    public void Add(int type, float x, float y)
    {
        if (x < 0 || y < 0) return;
        int life = defs.TryGetValue(type, out var d) ? d.Lifetime : -1;
        symbols.Add((type, x, y, life));
    }

    /// <summary>
    /// <c>menu.removeMinimapSymbol</c>: the symbols of the type at the cell.
    /// </summary>
    public void Remove(int type, float x, float y) => symbols.RemoveAll(s => s.Type == type && s.X == x && s.Y == y);

    /// <summary>
    /// One menu update: positive lifetimes fall by one; a symbol whose lifetime reaches 0 goes.
    /// </summary>
    public void TickExpire()
    {
        for (int i = symbols.Count - 1; i >= 0; i--)
        {
            var s = symbols[i];
            if (s.Remaining <= 0) continue;
            s.Remaining--;
            if (s.Remaining == 0) symbols.RemoveAt(i);
            else symbols[i] = s;
        }
    }

    public void Clear() => symbols.Clear();

    static float[] Numbers(string? text) =>
        (text ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN)
            .Where(v => !float.IsNaN(v)).ToArray();
}
