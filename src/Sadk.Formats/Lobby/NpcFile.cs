using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Sadk.Formats.Lobby;

/// <summary>
/// One part of an avatar: a skinned mesh, its colour-index texture and its palette.
/// </summary>
/// <param name="Mesh">the mesh model (<c>[data]/avatars/Kostas.KEX</c>)</param>
/// <param name="ColorIndex">the colour-index texture (<c>[data]/avatars/Kostas_colorindices_luminance.dds</c>)</param>
/// <param name="Palette">the palette: 256 entries of 4 bytes as the file stores them (1024 bytes)</param>
public sealed record NpcPart(string Mesh, string ColorIndex, byte[] Palette);

/// <summary>
/// An avatar description <c>game/npc/&lt;Name&gt;.npc</c> (<c>InGameAvatarData::LoadFromFile</c> S 0068b850): the avatar a
/// cinematic's speaker <c>[Name:N]</c> and a player row's avatar show (<c>InGameAvatar::LoadAvatar</c> S 0068bf30 opens
/// <c>"%s.npc"</c>, S 007e6380, by the name alone). Strings are <c>NBase::File::ReadString</c> S 006e6960 (u32 length, the bytes,
/// the value ending at the first zero).
/// <code><![CDATA[
/// string   kind       "male", "female", "MacDoyleJr", "MacGabhan" (the skeleton's family)
/// string   skeleton   [data]/avatars/model.KEX
/// u32      parts
/// parts ×  string mesh, string colour-index texture, 256 × 4 bytes palette
/// string   idle       [data]/avatars/male_idle01.KEX (the one clip the avatar plays)
/// ]]></code>
/// The converter writes it as <c>game/npc/&lt;Name&gt;.xml</c> (<see cref="ToXml"/>), the palette as hex.
/// </summary>
public sealed class NpcFile
{
    /// <summary>
    /// The size of one part's palette.
    /// </summary>
    public const int PaletteBytes = 0x400;

    /// <summary>
    /// The first string (<c>male</c>): the skeleton's family.
    /// </summary>
    public string Kind { get; init; } = "";

    /// <summary>
    /// The skeleton model.
    /// </summary>
    public string Skeleton { get; init; } = "";

    /// <summary>
    /// The parts, in file order (drawn in this order).
    /// </summary>
    public IReadOnlyList<NpcPart> Parts { get; init; } = Array.Empty<NpcPart>();

    /// <summary>
    /// The idle clip, empty when the file ends before it.
    /// </summary>
    public string Idle { get; init; } = "";

    /// <summary>
    /// Reads a binary <c>.npc</c>; throws <see cref="InvalidDataException"/> on a malformed file or one with bytes after the idle clip.
    /// </summary>
    public static NpcFile Parse(byte[] data)
    {
        int at = 0;
        int I32()
        {
            if (at + 4 > data.Length) throw new InvalidDataException("file ends inside a number");
            int v = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at, 4));
            at += 4;
            return v;
        }
        string Str()
        {
            int n = I32();
            if (n < 0 || n >= 260 || at + n > data.Length) throw new InvalidDataException($"string of {n} bytes");
            var b = data.AsSpan(at, n);
            at += n;
            int z = b.IndexOf((byte)0);
            return Encoding.Latin1.GetString(z < 0 ? b : b[..z]);
        }
        string kind = Str(), skeleton = Str();
        int count = I32();
        if (count < 0 || count > 64) throw new InvalidDataException($"{count} parts");
        var parts = new List<NpcPart>();
        for (int i = 0; i < count; i++)
        {
            string mesh = Str(), index = Str();
            if (at + PaletteBytes > data.Length) throw new InvalidDataException("file ends inside a palette");
            parts.Add(new NpcPart(mesh, index, data.AsSpan(at, PaletteBytes).ToArray()));
            at += PaletteBytes;
        }
        string idle = at < data.Length ? Str() : "";
        if (at != data.Length) throw new InvalidDataException($"{data.Length - at} bytes after the idle clip");
        return new NpcFile { Kind = kind, Skeleton = skeleton, Parts = parts, Idle = idle };
    }

    /// <summary>
    /// The converted form: <c>&lt;npc kind skeleton idle&gt;&lt;part mesh colorIndex palette="hex"/&gt;…&lt;/npc&gt;</c>.
    /// </summary>
    public XDocument ToXml() => new(new XElement("npc",
        new XAttribute("kind", Kind), new XAttribute("skeleton", Skeleton), new XAttribute("idle", Idle),
        Parts.Select(p => new XElement("part", new XAttribute("mesh", p.Mesh), new XAttribute("colorIndex", p.ColorIndex),
            new XAttribute("palette", Convert.ToHexString(p.Palette))))));

    /// <summary>
    /// Reads the converted form (<see cref="ToXml"/>); a part whose palette is not 1024 bytes of hex gets a black one.
    /// </summary>
    public static NpcFile FromXml(XElement root) => new()
    {
        Kind = (string?)root.Attribute("kind") ?? "",
        Skeleton = (string?)root.Attribute("skeleton") ?? "",
        Idle = (string?)root.Attribute("idle") ?? "",
        Parts = root.Elements("part").Select(p => new NpcPart((string?)p.Attribute("mesh") ?? "", (string?)p.Attribute("colorIndex") ?? "",
            Hex((string?)p.Attribute("palette")))).ToList(),
    };

    static byte[] Hex(string? hex)
    {
        try
        {
            var b = Convert.FromHexString(hex ?? "");
            return b.Length == PaletteBytes ? b : new byte[PaletteBytes];
        }
        catch (FormatException) { return new byte[PaletteBytes]; }
    }

    /// <summary>
    /// The logical path of an avatar's converted description.
    /// </summary>
    public static string ConvertedPath(string name) => $"game/npc/{name}.xml";

    /// <summary>
    /// The bare file name of a reference (<c>[data]/avatars/model.KEX</c> → <c>model</c>), how the remake finds the converted
    /// model: the original resolves a reference by scanning for its file name (<c>FileScanHolder::ResolvePath</c> in
    /// <c>NBase::File::Open</c> S 006e6a30) [inferred].
    /// </summary>
    public static string Stem(string reference)
    {
        var name = reference.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        int dot = name.LastIndexOf('.');
        return (dot > 0 ? name[..dot] : name).ToString(CultureInfo.InvariantCulture);
    }
}
