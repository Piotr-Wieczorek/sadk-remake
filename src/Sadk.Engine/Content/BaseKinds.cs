using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// The registry kinds every game has (mods.md §6.4), defined by the engine before any mod (owner <c>engine</c>,
/// <c>ModSet.EngineOwner</c>), so a mod adds records of them without depending on core.game: one per table of the
/// original's <c>PropertiesDb</c> (properties-data.md §2.1), plus <c>config</c> for its three singleton blocks and the sign
/// table. Professions and soldier ranks are goods (type <c>Settler</c>) in the original's one goods table, so there is no
/// separate <c>job</c> kind. Beside them the remake's <c>componentSection</c> (<see cref="Simulation.ComponentSectionDef"/>).
/// </summary>
[ModApi]
public static class BaseKinds
{
    public const string Tribe = "tribe";
    public const string Good = "good";
    public const string Building = "building";
    public const string Deposit = "deposit";
    public const string Pattern = "pattern";
    public const string Doodad = "doodad";
    public const string Remains = "remains";
    public const string Animal = "animal";
    public const string SpawnPointType = "spawnPointType";
    public const string Sacrifice = "sacrifice";
    public const string AiProfile = "aiProfile";
    public const string Harbour = "harbour";
    public const string Sound = "sound";

    /// <summary>
    /// The singleton blocks, one entry each: <c>game</c> (<c>GameConfig</c>), <c>military</c> (<c>MilitaryConfig</c>), <c>ship</c>
    /// (<c>ShipConfig</c>), <c>signs</c> (the sign table).
    /// </summary>
    public const string Config = "config";
    public const string GameConfigKey = "game";
    public const string MilitaryConfigKey = "military";
    public const string ShipConfigKey = "ship";
    public const string SignTableKey = "signs";

    /// <summary>
    /// A configuration record of <paramref name="registry"/> (kind <see cref="Config"/>, e.g. <see cref="GameConfigKey"/>) as
    /// <typeparamref name="T"/>; null without a registry, without the entry or when the entry is of another type. Callers
    /// choose their fallback (the record's constructor defaults, usually). <c>World.Config</c> reads its registry with it.
    /// </summary>
    public static T? ConfigOf<T>(Registry.Registry? registry, string key) where T : Def =>
        registry is { } r && r.TryGet(Config, key, out var e) && e.Definition is T c ? c : null;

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
        // a remake addition: the components' panel sections written as data (mods.md §14.4)
        registry.DefineKind<Simulation.ComponentSectionDef>(Simulation.ComponentSections.Kind, owner);
    }

    /// <summary>
    /// The key of an entry no global names: <c>&lt;kind&gt;_&lt;hex id&gt;</c> (lua.md §3.3).
    /// </summary>
    public static string UnnamedKey(string kind, int id) => $"{kind}_{(uint)id:x8}";
}
