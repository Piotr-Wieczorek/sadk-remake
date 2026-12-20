using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Navy;

/// <summary>
/// A ship type of the match (docs/remake/mods.md §14.6): its values (<see cref="ShipConfigDef"/>: the speed per tribe, the cargo
/// it holds, the wait at a harbour, the sinking time, the construction time, the expedition's building) and its place among the
/// match's types (<see cref="NavySystem.Types"/>). The base game has one, the original's ship configuration (<c>ShipConfig</c>,
/// <c>PropertiesDb+0x68</c>, the <c>config</c> entry <c>ship</c> the conversion fills from <c>sh_*</c>); a mod's type is a
/// <see cref="ShipTypeDef"/> entry. Every rule that read the configuration for a ship reads the ship's type
/// (<see cref="Ship.Type"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ShipType
{
    internal ShipType(string name, int number, ShipConfigDef values)
    {
        Name = name;
        Number = number;
        Values = values;
    }

    /// <summary>
    /// The key of the type's configuration entry: <see cref="BaseKinds.ShipConfigKey"/> for the base type, the mod's key for its
    /// own.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The type's place in <see cref="NavySystem.Types"/>: 0 for the base type, then the mods' types by their keys (ordinal).
    /// </summary>
    public int Number { get; }

    /// <summary>
    /// The type's values (for the base type the configuration itself).
    /// </summary>
    public ShipConfigDef Values { get; }

    /// <summary>
    /// Whether this is the base game's type (the original's one ship), which a save and the state hash do not name.
    /// </summary>
    public bool IsBase => Number == 0;

    /// <summary>
    /// The match's types: the base type from <paramref name="config"/>, then every <see cref="ShipTypeDef"/> of the registry's
    /// <c>config</c> kind by key; and per shipyard building type the type it builds (a shipyard no type names builds the base
    /// type). Two types naming one shipyard are refused.
    /// </summary>
    internal static (ShipType[] Types, Dictionary<int, ShipType> ByShipyard) Resolve(ShipConfigDef config, Registry? registry)
    {
        var types = new List<ShipType> { new(BaseKinds.ShipConfigKey, 0, config) };
        var byShipyard = new Dictionary<int, ShipType>();
        if (registry is not null && registry.TryGetKind(BaseKinds.Config, out _))
            foreach (var e in registry.Entries(BaseKinds.Config).Where(e => e.Definition is ShipTypeDef).OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                var type = new ShipType(e.Key, types.Count, (ShipTypeDef)e.Definition);
                types.Add(type);
                foreach (var yard in ((ShipTypeDef)e.Definition).Shipyards)
                    if (yard.Entry is { } b && !byShipyard.TryAdd(b.Id, type))
                        throw new InvalidOperationException(
                            $"the ship types '{byShipyard[b.Id].Name}' and '{type.Name}' both name the shipyard '{b.Key}': a shipyard builds one type");
            }
        return (types.ToArray(), byShipyard);
    }
}
