using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Logic;

/// <summary>
/// The rules the original ties to single goods by comparing a <b>literal good id</b> in the code (tribes-content.md, the
/// table of ids the code names). The remake has no such special cases: each rule is a flag on the good, an attached section the
/// data stage attaches, so a mod can give the rule to another good or take it away.
/// <list type="bullet">
/// <item><see cref="DoubledByCornSacrifice"/>: <c>corn</c> 0x17626a03 in <c>SacrificePlayerTableRef::GetEntryWithModifiers</c>
/// S 00661c50 (the compare at S 00661c6f) → S 00663450; read by core.game's rule <c>production.productAmount</c>
/// (<see cref="Core.Game.Rules.CoreGameProductAmount"/>, which doubles every farm's product as well).</item>
/// <item><see cref="TimedWhileWorked"/>: <c>wood</c> 0xcd6ec133 in <c>NMovie::Working::Start</c> S 0077eda0.</item>
/// <item><see cref="FreeDepositNeedsNoTimer"/>: <c>wood</c> 0xcd6ec133 and <c>stone</c> 0x55e952d3 in
/// <c>FreeResourceSearch::IsTarget</c> S 00542a30.</item>
/// <item><see cref="StreetCarrier"/>: <c>good_helper</c> 0x7bff15ce in <c>Street::Update</c> S 00668e10, S 00668be0 and
/// <c>SpawnCarrierWithPackage</c> S 0064d020.</item>
/// <item><see cref="GroundResourceOnWater"/>: <c>fish</c> 0x4012e5a3 in <c>CanHoldResourceAtCell</c> S 00674210.</item>
/// <item><see cref="FoundOnBuildableGround"/>: <c>water</c> 0xa9676263 in <c>GoDigging::PlaceResourceSignAndNotify</c>
/// S 0077b2f0.</item>
/// <item><see cref="DrawnAsDonkey"/>: <c>good_oxen</c> 0xd4157c5f in <c>CCharacterMgr::CreateCharacter</c> S 00695490,
/// <c>CharacterCarrier::IsDonkey</c> S 006c8d60 and <c>CharacterCarrier::GetTypeName</c> S 006c8db0 (the presentation's
/// rule).</item>
/// </list>
/// <para>
/// core.game's data stage attaches the section to those goods right after the original's property scripts have run
/// (<see cref="AttachOriginalRules"/>), so a converted installation behaves as the original; a mod's later stage can move a
/// rule to another good or take it away.
/// </para>
/// </summary>
public sealed class GoodRulesDef : AttachedSection
{
    bool doubledByCornSacrifice, timedWhileWorked, freeDepositNeedsNoTimer, streetCarrier, groundResourceOnWater, foundOnBuildableGround,
        drawnAsDonkey;

    /// <summary>
    /// A product slot holding this good yields twice its amount while the owner's sacrifice modifier flag 12
    /// (<c>Effect_CornDoubleProduction</c>) is above 0 (S 00661c50, S 00663450; village-buildings.md §3.7), by core.game's rule
    /// <c>production.productAmount</c> (<see cref="Core.Game.Rules.CoreGameProductAmount"/>, wherever it is made; a mod may replace the
    /// rule).
    /// </summary>
    public bool DoubledByCornSacrifice { get => doubledByCornSacrifice; set => Set(ref doubledByCornSacrifice, value); }

    /// <summary>
    /// A deposit of this good gets a time-to-live of <c>workDuration + 5</c> while a worker works it
    /// (<c>NMovie::Working::Start</c> S 0077eda0; map-resources.md §3.9).
    /// </summary>
    public bool TimedWhileWorked { get => timedWhileWorked; set => Set(ref timedWhileWorked, value); }

    /// <summary>
    /// The free-deposit search for this (mining) good skips deposits with a running time-to-live
    /// (<c>FreeResourceSearch::IsTarget</c> S 00542a30; map-resources.md §3.9).
    /// </summary>
    public bool FreeDepositNeedsNoTimer { get => freeDepositNeedsNoTimer; set => Set(ref freeDepositNeedsNoTimer, value); }

    /// <summary>
    /// The settler good a street orders for its first carrier and a building sends a ware out with (S 00668e10,
    /// S 00668be0, S 0064d020; streets-transport.md §3.7, §3.11).
    /// </summary>
    public bool StreetCarrier { get => streetCarrier; set => Set(ref streetCarrier, value); }

    /// <summary>
    /// As a ground resource this good lies on water cells next to the shore and never on land (<c>CanHoldResourceAtCell</c>
    /// S 00674210; map-resources.md §3.8); every other ground resource lies on mining ground only.
    /// </summary>
    public bool GroundResourceOnWater { get => groundResourceOnWater; set => Set(ref groundResourceOnWater, value); }

    /// <summary>
    /// A scholar digging on a cell with the buildable bit (0x200) finds this good, amount 1, whatever the cell holds
    /// (<c>GoDigging::PlaceResourceSignAndNotify</c> S 0077b2f0; map-resources.md §3.8 "Geologist"); the first such good in
    /// ascending id counts.
    /// </summary>
    public bool FoundOnBuildableGround { get => foundOnBuildableGround; set => Set(ref foundOnBuildableGround, value); }

    /// <summary>
    /// A carrier (settler type <c>Carrier</c>) of this settler good is drawn as the pack animal, the <c>&lt;Donkey&gt;</c> of
    /// <c>settler_config.xml</c> (the transport ox in the shipped data), instead of a settler of its tribe
    /// (<c>CCharacterMgr::CreateCharacter</c> S 00695490 → <c>CreateDonkeyCharacter</c> S 00694a70; its bounding radius × 0.66,
    /// <c>CCharacter::Init</c> S 00690760). The Bavarians' second carrier of an upgraded street (streets-transport.md §3.7).
    /// </summary>
    public bool DrawnAsDonkey { get => drawnAsDonkey; set => Set(ref drawnAsDonkey, value); }

    /// <summary>
    /// The rules of a good; null when the data stage attached none.
    /// </summary>
    public static GoodRulesDef? Of(GoodDef good) => good.TryGet<GoodRulesDef>(out var rules) ? rules : null;

    /// <summary>
    /// The rules of a good's registry entry; null when it has none or is not a good.
    /// </summary>
    public static GoodRulesDef? Of(RegistryEntry good) => good.Definition is GoodDef g ? Of(g) : null;

    /// <summary>
    /// The goods the original's code names by a literal id, with the rule each comparison stands for (the addresses in the
    /// class remarks). Executable constants, not data: the property scripts only create the goods.
    /// </summary>
    static readonly (int Id, Action<GoodRulesDef> Set)[] OriginalRules =
    {
        (0x17626a03, r => r.DoubledByCornSacrifice = true),  // corn, S 00661c6f
        (unchecked((int)0xcd6ec133), r => { r.TimedWhileWorked = true; r.FreeDepositNeedsNoTimer = true; }), // wood, S 0077eda0, S 00542a30
        (0x55e952d3, r => r.FreeDepositNeedsNoTimer = true), // stone, S 00542a30
        (0x7bff15ce, r => r.StreetCarrier = true),           // good_helper, S 00668e10, S 00668be0, S 0064d020
        (0x4012e5a3, r => r.GroundResourceOnWater = true),   // fish, S 00674210
        (unchecked((int)0xa9676263), r => r.FoundOnBuildableGround = true), // water, S 0077b2f0
        (unchecked((int)0xd4157c5f), r => r.DrawnAsDonkey = true),        // good_oxen, S 00695490, S 006c8d60, S 006c8db0
    };

    /// <summary>
    /// Attaches the original's rules to the goods its code names (<see cref="OriginalRules"/>), after its property scripts
    /// created them: one section per good, added to an existing one. A good the scripts did not create gets nothing; the
    /// names of the missing ids are returned for the log.
    /// </summary>
    public static List<int> AttachOriginalRules(Registry registry)
    {
        var missing = new List<int>();
        foreach (var (id, set) in OriginalRules)
        {
            if (!registry.TryGetById(BaseKinds.Good, id, out var entry) || entry.Definition is not GoodDef good)
            {
                missing.Add(id);
                continue;
            }
            var rules = Of(good);
            if (rules is null) good.Add(rules = new GoodRulesDef());
            set(rules);
        }
        return missing;
    }
}
