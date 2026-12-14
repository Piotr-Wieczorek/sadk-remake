using System.Xml.Linq;
using Core.Game.Editing;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.MapEditor;

/// <summary>
/// The presets of Edit, Sacrifices and starting goods (docs/remake/map-editor.md §3.8): the sacrifices of every tribe at once. A
/// preset names tribes and for each its sacrifices in the order the map lists them; a tribe it names gets exactly that list
/// (none: no sacrifices), one it does not name keeps its own. Tribes and sacrifices go by the registry's keys:
/// <code><![CDATA[
/// <Preset id="core.mapeditor.sacrifices.dng.standard" name="!core.mapeditor.tribes.preset.standard">
///   <Tribe key="bavarians">
///     <Sacrifice key="sacrifice_GE_fishBav"/>
///     <Sacrifice key="sacrifice_prodSpeed"/>
///   </Tribe>
///   <Tribe key="scots"/>
/// </Preset>
/// ]]></code>
/// core.mapeditor ships DnG-AdK-Mapedit's five sacrifice presets so (<c>mapeditor/presets/sacrifices/dng.xml</c>). Godot-free.
/// </summary>
[ModApi(Since = "0.3")]
public static class SacrificePresets
{
    /// <summary>
    /// The presets' kind (<see cref="Dialogs.EditorPresets"/>).
    /// </summary>
    public const string Kind = "sacrifices";

    /// <summary>
    /// A preset's body with each tribe's list, by the registry's keys (a sacrifice the registry does not know is left out).
    /// </summary>
    public static XElement Write(Registry registry, IEnumerable<(RegistryEntry Tribe, IReadOnlyList<int> Sacrifices)> tribes) =>
        new("Preset", tribes.Select(t => new XElement("Tribe", new XAttribute("key", t.Tribe.Key),
            t.Sacrifices.Select(id => registry.TryGetById(BaseKinds.Sacrifice, id, out var e) ? e : null).OfType<RegistryEntry>()
                .Select(e => new XElement("Sacrifice", new XAttribute("key", e.Key))))));

    /// <summary>
    /// The tribes a preset names, each with its list of sacrifice ids in the preset's order. A tribe or a sacrifice the registry
    /// does not know is reported to <paramref name="warn"/> and left out (a mod's preset without that mod); a sacrifice named twice
    /// counts once.
    /// </summary>
    public static List<(RegistryEntry Tribe, List<int> Sacrifices)> Read(Registry registry, XElement body, Action<string> warn)
    {
        var tribes = new List<(RegistryEntry, List<int>)>();
        foreach (var t in body.Elements("Tribe"))
        {
            var key = (string?)t.Attribute("key") ?? "";
            if (!registry.TryGet(BaseKinds.Tribe, key, out var tribe) || tribe.Definition is not TribeDef)
            {
                warn($"core.mapeditor: a sacrifice preset names the tribe '{key}', which is not there");
                continue;
            }
            var list = new List<int>();
            foreach (var s in t.Elements("Sacrifice"))
            {
                var name = (string?)s.Attribute("key") ?? "";
                if (registry.TryGet(BaseKinds.Sacrifice, name, out var sacrifice) && sacrifice.Definition is SacrificeDef)
                {
                    if (!list.Contains(sacrifice.Id)) list.Add(sacrifice.Id);
                }
                else warn($"core.mapeditor: a sacrifice preset names the sacrifice '{name}' for {key}, which is not there");
            }
            if (tribes.FindIndex(x => x.Item1.Id == tribe.Id) is var at and >= 0) tribes[at] = (tribe, list);
            else tribes.Add((tribe, list));
        }
        return tribes;
    }

    /// <summary>
    /// Gives the tribes a preset names their lists on the open map, within the edit that is open (one undo step with it); true when
    /// a list changed.
    /// </summary>
    public static bool Apply(MapEditing edit, Registry registry, XElement body, Action<string> warn)
    {
        bool changed = false;
        foreach (var (tribe, list) in Read(registry, body, warn))
            changed |= edit.SetSacrifices(tribe.Id, list);
        return changed;
    }
}
