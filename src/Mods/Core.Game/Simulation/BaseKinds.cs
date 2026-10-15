using Core.Game.Defs;
using Sadk.Engine.Registry;

namespace Core.Game;

/// The registry kinds core.game registers (mods.md §6.4): one per table of the original's `PropertiesDb`
/// (properties-data.md §2.1), plus `config` for its three singleton blocks and the sign table. Professions and soldier
/// ranks are goods (type `Settler`) in the original's one goods table, so there is no separate `job` kind.
public static class BaseKinds
{
    public static string Tribe => "tribe";
    public static string Good => "good";
    public static string Building => "building";
    public static string Deposit => "deposit";
    public static string Pattern => "pattern";
    public static string Doodad => "doodad";
    public static string Remains => "remains";
    public static string Animal => "animal";
    public static string SpawnPointType => "spawnPointType";
    public static string Sacrifice => "sacrifice";
    public static string AiProfile => "aiProfile";
    public static string Harbour => "harbour";
    public static string Sound => "sound";

    /// The singleton blocks, one entry each: `game` (`GameConfig`), `military` (`MilitaryConfig`), `ship`
    /// (`ShipConfig`), `signs` (the sign table).
    public static string Config => "config";
    public static string GameConfigKey => "game";
    public static string MilitaryConfigKey => "military";
    public static string ShipConfigKey => "ship";
    public static string SignTableKey => "signs";

    /// Registers the kinds. Every record table of the original is a `std::map<int, T>` ordered by signed id
    /// (properties-data.md §2.1), so each keeps the signed-id order at the freeze.
    public static void Register(Registry registry, string owner)
    {
        registry.DefineKind<TribeDef>(Tribe, owner, orderedByOriginalId: true);
        registry.DefineKind<GoodDef>(Good, owner, orderedByOriginalId: true);
        registry.DefineKind<BuildingDef>(Building, owner, orderedByOriginalId: true);
        registry.DefineKind<DepositDef>(Deposit, owner, orderedByOriginalId: true);
        registry.DefineKind<PatternDef>(Pattern, owner, orderedByOriginalId: true);
        registry.DefineKind<DoodadDef>(Doodad, owner, orderedByOriginalId: true);
        registry.DefineKind<RemainsDef>(Remains, owner, orderedByOriginalId: true);
        registry.DefineKind<AnimalDef>(Animal, owner, orderedByOriginalId: true);
        registry.DefineKind<SpawnPointTypeDef>(SpawnPointType, owner, orderedByOriginalId: true);
        registry.DefineKind<SacrificeDef>(Sacrifice, owner, orderedByOriginalId: true);
        registry.DefineKind<AiProfileDef>(AiProfile, owner, orderedByOriginalId: true);
        registry.DefineKind<HarbourDef>(Harbour, owner, orderedByOriginalId: true);
        registry.DefineKind<SoundDef>(Sound, owner, orderedByOriginalId: true);
        registry.DefineKind<Def>(Config, owner);
    }

    /// The key of an entry no global names: `<kind>_<hex id>` (lua.md §3.3).
    public static string UnnamedKey(string kind, int id) => $"{kind}_{(uint)id:x8}";
}
