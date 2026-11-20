using System.Text;
using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// A player's lasting identity in a session (the original's <c>NetGUID</c>, network-session.md §2.2): made once per process
/// (<c>CoCreateGuid</c> in the manager's constructor S 0040a530), it survives reconnects and identifies a player across them;
/// a slot is found by it, never by the net id.
/// </summary>
public readonly record struct NetGuid(Guid Value)
{
    /// <summary>
    /// A new identity.
    /// </summary>
    public static NetGuid New() => new(Guid.NewGuid());

    /// <summary>
    /// No identity: all bytes zero.
    /// </summary>
    public static NetGuid Empty => new(Guid.Empty);

    /// <summary>
    /// <c>NetGUID::IsValid</c> S 004162c0: true only when all four of its 32-bit words are non-zero.
    /// </summary>
    public bool IsValid
    {
        get
        {
            Span<byte> b = stackalloc byte[16];
            Value.TryWriteBytes(b);
            for (int i = 0; i < 16; i += 4)
                if (BitConverter.ToUInt32(b[i..(i + 4)]) == 0) return false;
            return true;
        }
    }

    public override string ToString() => Value.ToString("N")[..8];
}

/// <summary>
/// The original's wire primitives (network-session.md §3.2): little-endian raw values, strings as a 16-bit length and the
/// bytes, GUIDs as the 0x14 raw bytes of the object (its vftable pointer and the 16 GUID bytes).
/// </summary>
public static class NetWire
{
    /// <summary>
    /// The vftable pointer the original writes as the first four bytes of a raw <c>NetGUID</c> (S 007d42b4); a reader ignores
    /// them (§9: whether another value is harmless to the original is open, §10).
    /// </summary>
    public const uint GuidVftable = 0x007d42b4;

    /// <summary>
    /// The 8-bit code page of the original's strings. [inferred] the game's ANSI code page; Latin-1 here, which keeps the
    /// bytes of Western European names.
    /// </summary>
    public static readonly Encoding Text = Encoding.Latin1;

    /// <summary>
    /// <c>MemoryStream::WriteString</c> S 004123a0: a 16-bit length and the bytes, no terminator.
    /// </summary>
    public static void String(SimBinaryWriter w, string? s)
    {
        var bytes = Text.GetBytes(s ?? "");
        if (bytes.Length > short.MaxValue) throw new ArgumentException("a string on the wire holds at most 32767 bytes", nameof(s));
        w.UInt16((ushort)bytes.Length);
        w.Bytes(bytes);
    }

    /// <summary>
    /// <c>MemoryStream::ReadString</c> S 00412400: the length as a signed 16-bit value, 0 when fewer than two bytes remain. The
    /// original does not check the length against the data; the remake refuses a string that overruns it (§9 hardening).
    /// </summary>
    public static string String(SimBinaryReader r)
    {
        if (r.Remaining < 2) return "";
        int length = r.Int16();
        if (length <= 0) return "";
        if (length > r.Remaining) r.Fail($"a string of {length} bytes overruns the message");
        return Text.GetString(r.Bytes(length));
    }

    /// <summary>
    /// A raw <c>NetGUID</c> (writers S 00408640 and others): the vftable pointer, then the 16 GUID bytes.
    /// </summary>
    public static void Guid(SimBinaryWriter w, NetGuid guid)
    {
        w.UInt32(GuidVftable);
        Span<byte> b = stackalloc byte[16];
        guid.Value.TryWriteBytes(b);
        w.Bytes(b);
    }

    /// <summary>
    /// A raw <c>NetGUID</c>; the vftable pointer is skipped.
    /// </summary>
    public static NetGuid Guid(SimBinaryReader r)
    {
        r.Skip(4);
        return new NetGuid(new Guid(r.Bytes(16)));
    }
}
