using Sadk.Engine.Simulation;

namespace Core.Game.Debug;

/// <summary>
/// The god flags as an extension section of the remake (the original has no god mode): a save keeps who is a god now, which
/// may differ from the setup's <see cref="MatchSetup.GodPlayers"/> after <see cref="DebugGodMode"/>. A save without the section
/// (written before the mode existed) keeps the gods of its setup.
/// </summary>
[SaveSection(SavePart.Extension)]
public sealed partial class GodModeSystem : ISaveSection
{
    /// <summary>
    /// The remake's own record (tag <c>God Mode</c> v0, not a name of the original): the flag of each slot 0..7.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("God Mode", 0);
        foreach (var g in gods) w.Bool(g);
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("God Mode", 0);
        for (int i = 0; i < gods.Length; i++) gods[i] = r.Bool() && !load.World.Setup.Network;
    }

    /// <summary>
    /// The god flags, while any player is a god (a session without gods hashes as before the mode existed).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        if (Array.IndexOf(gods, true) < 0) return;
        foreach (var g in gods) w.Bool(g);
    }
}
