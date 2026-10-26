using Core.Game.Sacrifices;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

// The two sacrifice members of a building (village-buildings.md §2.3; quests-sacrifices-stats.md §2.2): the sacrifice
// component +0x128 and the research reference +0x12c. The rules are the sacrifice system's (SacrificeSystem.Building.cs).
public sealed partial class Building
{
    VillageSacrifice? sacrifice;

    /// <summary>
    /// +0x128: the sacrifice component (<see cref="VillageSacrifice"/>), used by buildings of working mode 9.
    /// </summary>
    public VillageSacrifice Sacrifice => sacrifice ??= new VillageSacrifice(this);

    /// <summary>
    /// +0x12c: the reference to a research running in this building; its id is the researching player's index (the research's
    /// <c>playerIndex</c>), −1 for none. It may stay set on a building whose research was moved elsewhere by command 0x20027
    /// (game-commands.md §3.4).
    /// </summary>
    public int SacrificeResearchRef { get; internal set; } = -1;

    /// <summary>
    /// The sacrifice part of <c>Building::StoreForChecksum</c> S 0055c690, for working mode 9 only, after the soldier training and
    /// before the outside mark: <c>VillageSacrifice::StoreForChecksum</c> S 00560c80 (state and the running sacrifice's
    /// reference, not the definition id), then the research reference.
    /// </summary>
    internal void WriteSacrificeChecksum(ChecksumWriter w)
    {
        var s = Sacrifice;
        w.Int32(s.State);
        w.Int64(s.Active.Value);
        w.Int32(SacrificeResearchRef);
    }

    /// <summary>
    /// The save-only part of the component (<c>VillageSacrifice::StoreSavegame</c> S 00560c30: the definition id) and the
    /// fields the original does not save (<c>freeTicket</c>, <c>targetPlayer</c>), for the state fence.
    /// </summary>
    internal void WriteSacrificeState(ChecksumWriter w)
    {
        var s = Sacrifice;
        w.Int32(s.SacrificeDefId);
        w.Bool(s.FreeTicket);
        w.Int32(s.TargetPlayer);
    }
}
