using System.Globalization;
using System.Xml.Linq;
using Sadk.Engine;

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// One symbol type of <c>mapSymbols.xml</c> (<c>MapSymbolData</c>, S 005f55a0; hud-panels.md §2.7): type, name, texture,
/// source rectangle, centre and lifetime in menu updates (−1 permanent).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record MapSymbolDef(int Type, string Name, string Texture, float X, float Y, float W, float H, float CenterX, float CenterY, int Lifetime);

/// <summary>
/// The minimap's symbol list (<c>nMenu::System +0x48</c>, <c>MinimapSymbol</c> 0x14 bytes; hud-panels.md §2.7, §3.7): a symbol
/// of a type at a cell with its remaining lifetime. <see cref="Add(int, float, float)"/> ignores a negative cell
/// (<c>MinimapSymbolList_Add</c> S 005f5af0); <see cref="TickExpire"/> counts the lifetimes down once per menu update and
/// removes a symbol at 0, a negative lifetime is permanent (<c>MinimapSymbolList_TickExpire</c> S 005f2690).
/// <para>
/// The types are the definitions of <see cref="File"/>, a layout document a mod patches (docs/remake/mods.md §6.6): a mod
/// adds a symbol of its own by a <c>&lt;symbol&gt;</c> with its own name and no <c>type</c>, and the list gives it the next
/// free number after the document's (in the document's order, so the same mods give the same numbers); its code finds the
/// number by the name (<see cref="TypeOf"/>, <see cref="Add(string, float, float)"/>). The numbers of the original's six
/// stay the original's: the map scripts and the message kinds name them so.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MinimapSymbols
{
    /// <summary>
    /// The definitions' file.
    /// </summary>
    public const string File = "game/ui/layout/mapSymbols.xml";

    readonly Dictionary<int, MapSymbolDef> defs = new();
    readonly Dictionary<string, int> byName = new(StringComparer.Ordinal);
    readonly List<(int Type, float X, float Y, int Remaining)> symbols = new();

    public IReadOnlyDictionary<int, MapSymbolDef> Definitions => defs;

    public IReadOnlyList<(int Type, float X, float Y, int Remaining)> Symbols => symbols;

    /// <summary>
    /// Reads the definitions (<c>&lt;symbol type name texture mapping center lifetime&gt;</c>); a symbol without a
    /// <c>type</c> but with a name takes the next number after the largest of the document, in the document's order.
    /// </summary>
    public static MinimapSymbols Read(XDocument? doc)
    {
        var s = new MinimapSymbols();
        var unnumbered = new List<XElement>();
        foreach (var e in doc?.Root?.Elements("symbol") ?? Enumerable.Empty<XElement>())
        {
            if (int.TryParse((string?)e.Attribute("type"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int type)) s.Define(e, type);
            else if (!string.IsNullOrEmpty((string?)e.Attribute("name"))) unnumbered.Add(e);
        }
        int next = s.defs.Count == 0 ? 0 : s.defs.Keys.Max() + 1;
        foreach (var e in unnumbered)
            if (s.Define(e, next)) next++;
        return s;
    }

    bool Define(XElement e, int type)
    {
        var m = UiLayout.Numbers((string?)e.Attribute("mapping"));
        var c = UiLayout.Numbers((string?)e.Attribute("center"));
        if (m.Length != 4) return false;
        int.TryParse((string?)e.Attribute("lifetime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int life);
        var d = new MapSymbolDef(type, (string?)e.Attribute("name") ?? "", (string?)e.Attribute("texture") ?? "", m[0], m[1], m[2], m[3],
            c.Length == 2 ? c[0] : 0, c.Length == 2 ? c[1] : 0, life);
        defs[type] = d;
        if (d.Name.Length > 0) byName[d.Name] = type;
        return true;
    }

    /// <summary>
    /// The type of the symbol of a name (the original's: <c>Message</c>, <c>Military</c>, <c>Quest</c>, <c>Ship</c>,
    /// <c>Fight</c>, <c>Chest</c>), or −1 when none has it.
    /// </summary>
    public int TypeOf(string name) => byName.TryGetValue(name, out int type) ? type : -1;

    /// <summary>
    /// A symbol of the named type at the cell (<see cref="Add(int, float, float)"/>); nothing when no symbol has the name.
    /// </summary>
    public void Add(string name, float x, float y)
    {
        if (TypeOf(name) is var type and >= 0) Add(type, x, y);
    }

    /// <summary>
    /// The symbols of the named type at the cell go (<see cref="Remove(int, float, float)"/>).
    /// </summary>
    public void Remove(string name, float x, float y)
    {
        if (TypeOf(name) is var type and >= 0) Remove(type, x, y);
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
}
