using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// The registry kinds every game has (mods.md §6.4), defined by the engine before any mod (owner <c>engine</c>,
/// <c>ModSet.EngineOwner</c>), so a mod adds records of them without depending on core.game: one per table of the
/// original's <c>PropertiesDb</c> (properties-data.md §2.1), plus <c>config</c> for its three singleton blocks and the sign
/// table. Professions and soldier ranks are goods (type <c>Settler</c>) in the original's one goods table, so there is no
/// separate <c>job</c> kind.
/// </summary>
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

    /// <summary>
    /// The singleton blocks, one entry each: <c>game</c> (<c>GameConfig</c>), <c>military</c> (<c>MilitaryConfig</c>), <c>ship</c>
    /// (<c>ShipConfig</c>), <c>signs</c> (the sign table).
    /// </summary>
    public static string Config => "config";
    public static string GameConfigKey => "game";
    public static string MilitaryConfigKey => "military";
    public static string ShipConfigKey => "ship";
    public static string SignTableKey => "signs";

    /// <summary>
    /// Registers the kinds. Every record table of the original is a <c>std::map&lt;int, T&gt;</c> ordered by signed id
    /// (properties-data.md §2.1), so each keeps the signed-id order at the freeze.
    /// </summary>
    public static void Register(Registry.Registry registry, string owner)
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

    /// <summary>
    /// The key of an entry no global names: <c>&lt;kind&gt;_&lt;hex id&gt;</c> (lua.md §3.3).
    /// </summary>
    public static string UnnamedKey(string kind, int id) => $"{kind}_{(uint)id:x8}";
}
