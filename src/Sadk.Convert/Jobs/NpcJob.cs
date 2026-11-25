using System.Text;
using System.Xml.Linq;
using Sadk.Formats.Lobby;

namespace Sadk.Convert.Jobs;

/// <summary>
/// Avatar descriptions (<c>game/npc/*.npc</c>, <c>InGameAvatarData::LoadFromFile</c> S 0068b850) as <c>game/npc/&lt;Name&gt;.xml</c>
/// (<see cref="NpcFile.ToXml"/>): the cinematic's speakers and the player rows' avatars. The reader is the self-check: every
/// file must parse to its last byte.
/// </summary>
sealed class NpcJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => p.StartsWith("game/npc/", StringComparison.OrdinalIgnoreCase) && PerFileFactory.HasExtension(p, ".npc"),
        (install, p) => new NpcJob(p) { Weight = install.Get(p)!.Size });

    NpcJob(string path) : base("npc:" + path, new[] { path }) { }

    public override string Kind => "npc";

    public override void Run(ConversionContext ctx)
    {
        var npc = NpcFile.Parse(ctx.Read(Sources[0]));
        var xml = npc.ToXml();
        xml.Declaration = new XDeclaration("1.0", "utf-8", null);
        ctx.Write(this, Path.ChangeExtension(Sources[0], ".xml"), new UTF8Encoding(false).GetBytes(xml.Declaration + "\n" + xml.Root));
    }
}
