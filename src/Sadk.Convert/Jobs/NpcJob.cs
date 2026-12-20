using Sadk.Engine.Assets;
using Sadk.Formats.Lobby;

namespace Sadk.Convert.Jobs;

/// <summary>
/// Avatar descriptions (<c>game/npc/*.npc</c>, <c>InGameAvatarData::LoadFromFile</c> S 0068b850) as <c>game/npc/&lt;Name&gt;.xml</c>
/// (<see cref="NpcFile.ToXml"/>, <see cref="NpcImporter"/>): the cinematic's speakers and the player rows' avatars. The reader is the self-check: every
/// file must parse to its last byte.
/// </summary>
sealed class NpcJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => p.StartsWith("game/npc/", StringComparison.OrdinalIgnoreCase) && PerFileFactory.HasExtension(p, ".npc"),
        (install, p) => new NpcJob(p) { Weight = install.Get(p)!.Size });

    NpcJob(string path) : base("npc:" + path, new[] { path }) { }

    public override string Kind => "npc";

    public override void Run(ConversionContext ctx) => ctx.Import(this, BaseImporters.Npc, Sources[0]);
}
