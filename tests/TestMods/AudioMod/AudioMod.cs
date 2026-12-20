using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;

namespace AudioMod;

/// <summary>
/// The playlist plays only the lowest tribe's first melody and its first percussion: a replacement of <c>audio.pickTrack</c>
/// (no constructor taking the contract), which draws nothing.
/// </summary>
[SlotImplementation]
public sealed class LowestTribeFirst : ITrackPickRule
{
    public TrackPick Pick(in TrackPickQuery query)
    {
        if (query.Melody)
        {
            if (query.Melodies.Count == 0) return TrackPick.None;
            int tribe = query.Melodies.Keys.Min();
            return new TrackPick(query.Melodies[tribe][0], tribe);
        }
        return query.Percussion.TryGetValue(query.Group, out var beat) && beat.Count > 0 ? new TrackPick(beat[0], query.Group) : TrackPick.None;
    }
}

/// <summary>
/// No effect whose record's name starts with <c>smith</c>, over whatever decides below: a layer of <c>audio.audible</c>.
/// </summary>
[SlotImplementation]
public sealed class NoSmiths(IAudibleRule below) : AudibleLayer(below)
{
    public override bool Audible(in AudibleQuery query) =>
        !query.Record.Name.StartsWith("smith", StringComparison.Ordinal) && base.Audible(query);
}

/// <summary>
/// Hears every sound started (<see cref="SoundEvents.Started"/>), in a list a test reads by reflection.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public static readonly List<string> Heard = new();

    public void OnLoad(ModContext ctx) =>
        ctx.Register(SoundEvents.Started, "audiomod.log", e => Heard.Add($"{e.Player} {e.Name}"));

    public void OnUnload(ModContext ctx) => Heard.Clear();
}
