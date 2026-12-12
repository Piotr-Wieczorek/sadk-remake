using System.Globalization;
using System.Xml.Linq;
using Core.Game.Rendering.Selection;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Assets;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// What a map gives each tribe (docs/remake/map-editor.md §3.8): the goods its headquarters starts with and the sacrifices its
/// temples offer, the two per-tribe lists of the map info (<c>MapInfo +0x1f8</c>, <c>+0x204</c>, map-format.md §4.2). This says
/// which goods and sacrifices a tribe can be given and what a new map gives it. The defaults are the tribes' own lists
/// (<see cref="TribeDef.StartResources"/>, <see cref="TribeDef.AllowedSacrifices"/>: <c>ResetInitialGoodsFromTribes</c>
/// S 0052b550, <c>ResetSacrificesFromTribes</c> S 0052bb40) with the amounts of <see cref="File"/>, an asset of core.mapeditor
/// that every mod's file of that path adds to (a later amount of the same good counts):
/// <code><![CDATA[
/// <NewMap>
///   <StartGood tribe="egyptians" good="wood" amount="12"/>
/// </NewMap>
/// ]]></code>
/// They are the editor's defaults only: no map that exists and no rule of the game changes with them. Godot-free.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class TribeSetup
{
    /// <summary>The logical path of the new maps' data.</summary>
    public const string File = "mapeditor/newmap.xml";

    /// <summary>
    /// How many sacrifices the temple's box shows in each of its two rows, without and with research; it drops the rest
    /// (<c>nMenu::InfoBoxSacrificeSelect::Update</c> S 00637340).
    /// </summary>
    public const int ShownPerRow = InfoBoxSacrifice.PerRow;

    readonly Dictionary<(string Tribe, string Good), int> amounts = new();

    /// <summary>
    /// Reads every mod's <see cref="File"/>, in load order; one that is not readable is reported and skipped.
    /// </summary>
    public static TribeSetup Read(VirtualFileSystem vfs, Action<string> warn)
    {
        var setup = new TribeSetup();
        foreach (var entry in vfs.FindAll(File))
            try
            {
                using var s = vfs.Open(entry);
                setup.Add(XDocument.Load(s).Root, warn);
            }
            catch (Exception e) when (e is IOException or System.Xml.XmlException)
            {
                warn($"core.mapeditor: {File}: {e.Message}");
            }
        return setup;
    }

    /// <summary>
    /// Adds a file's content.
    /// </summary>
    public void Add(XElement? root, Action<string> warn)
    {
        foreach (var e in root?.Elements("StartGood") ?? [])
            if ((string?)e.Attribute("tribe") is { Length: > 0 } tribe && (string?)e.Attribute("good") is { Length: > 0 } good
                && int.TryParse((string?)e.Attribute("amount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int amount) && amount >= 0)
                amounts[(tribe, good)] = amount;
            else warn($"core.mapeditor: {File}: {e}: a StartGood names a tribe, a good and an amount of 0 or more");
    }

    /// <summary>
    /// The tribes of the registry, by key.
    /// </summary>
    public static IReadOnlyList<RegistryEntry> Tribes(Registry registry) =>
        registry.Entries(BaseKinds.Tribe).Where(e => e.Definition is TribeDef { Name.Length: > 0 }).ToList();

    /// <summary>
    /// The goods a new map gives a tribe, in the order of the tribe's list.
    /// </summary>
    public List<(int Good, int Amount)> DefaultGoods(Registry registry, RegistryEntry tribe)
    {
        var goods = tribe.As<TribeDef>().StartResources.Where(g => g.Good?.Entry is not null).Select(g => (Good: g.Good!.Entry!.Id, g.Amount)).ToList();
        foreach (var ((of, key), amount) in amounts.OrderBy(a => a.Key.Good, StringComparer.Ordinal))
        {
            if (of != tribe.Key || !registry.TryGet(BaseKinds.Good, key, out var good)) continue;
            int at = goods.FindIndex(g => g.Good == good.Id);
            if (at >= 0) goods[at] = (good.Id, amount);
            else goods.Add((good.Id, amount));
        }
        return goods;
    }

    /// <summary>
    /// The sacrifices a new map gives a tribe.
    /// </summary>
    public static List<int> DefaultSacrifices(RegistryEntry tribe) =>
        tribe.As<TribeDef>().AllowedSacrifices.Where(s => s.Entry is not null).Select(s => s.Entry!.Id).ToList();

    /// <summary>
    /// Gives a new map's info the defaults of every tribe.
    /// </summary>
    public void Apply(MapInfo info, Registry registry)
    {
        foreach (var tribe in Tribes(registry)) info.InitialGoods[tribe.Id] = DefaultGoods(registry, tribe);
    }

    /// <summary>
    /// The goods a tribe can be given: its wares and settlers (<see cref="TribeDef.Goods"/>, <see cref="TribeDef.Jobs"/>), then
    /// what its list on the map and its default hold besides; no groups of goods, which nothing can be of.
    /// </summary>
    public IReadOnlyList<RegistryEntry> Goods(Registry registry, RegistryEntry tribe, IEnumerable<int> onMap)
    {
        var def = tribe.As<TribeDef>();
        return def.Goods.Concat(def.Jobs).Select(g => g.Entry)
            .Concat(DefaultGoods(registry, tribe).Select(g => g.Good).Concat(onMap).Select(id => registry.TryGetById(BaseKinds.Good, id, out var e) ? e : null))
            .OfType<RegistryEntry>().Where(e => e.Definition is GoodDef { Type: GoodType.Ware or GoodType.Settler })
            .DistinctBy(e => e.Id).ToList();
    }

    /// <summary>
    /// The sacrifices a tribe can be given: all of its own (<see cref="TribeDef.Sacrifices"/>), then what its default and its
    /// list on the map hold besides (a campaign map's own).
    /// </summary>
    public static IReadOnlyList<RegistryEntry> Sacrifices(Registry registry, RegistryEntry tribe, IEnumerable<int> onMap) =>
        tribe.As<TribeDef>().Sacrifices.Select(s => s.Entry)
            .Concat(DefaultSacrifices(tribe).Concat(onMap).Select(id => registry.TryGetById(BaseKinds.Sacrifice, id, out var e) ? e : null))
            .OfType<RegistryEntry>().Where(e => e.Definition is SacrificeDef)
            .DistinctBy(e => e.Id).ToList();

    /// <summary>
    /// A tribe's starting goods with one amount changed: the good keeps its place, a new one comes last; an amount of 0 takes a
    /// good away that the list did not hold with 0 already (the campaign's maps write some so).
    /// </summary>
    public static List<(int Good, int Amount)> With(IReadOnlyList<(int Good, int Amount)> goods, int good, int amount)
    {
        var list = goods.ToList();
        int at = list.FindIndex(g => g.Good == good);
        if (at < 0)
        {
            if (amount > 0) list.Add((good, amount));
        }
        else if (amount > 0) list[at] = (good, amount);
        else if (list[at].Amount != 0) list.RemoveAt(at);
        return list;
    }

    /// <summary>
    /// How many of a tribe's sacrifices fall into each of the box's rows, without and with research (<see cref="ShownPerRow"/>).
    /// </summary>
    public static (int AtOnce, int Researched) Rows(Registry registry, IEnumerable<int> sacrifices)
    {
        var defs = sacrifices.Select(id => registry.TryGetById(BaseKinds.Sacrifice, id, out var e) ? e.Definition as SacrificeDef : null)
            .OfType<SacrificeDef>().ToList();
        int researched = defs.Count(d => d.ResearchDuration > 0);
        return (defs.Count - researched, researched);
    }
}
