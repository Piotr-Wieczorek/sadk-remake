using System.Text;

namespace Sadk.Formats.Container;

/// <summary>
/// A game whose files the container of <see cref="SadkContainer"/> holds (sadk-resurrected docs/asset-formats.md §1): the four
/// letters after the container's version (its tag), the base key every file's key is made from, and the extensions whose files
/// keep the base key whatever their name (so such a file decrypts under any name). The packing (LZSS) and the scrambling are the
/// same for every game.
/// </summary>
public sealed class ContainerGame
{
    readonly byte[] baseKey;

    ContainerGame(string tag, byte[] baseKey, params string[] baseKeyExtensions)
    {
        Tag = tag;
        TagBytes = Encoding.ASCII.GetBytes(tag);
        this.baseKey = baseKey;
        BaseKeyExtensions = baseKeyExtensions;
    }

    /// <summary>
    /// The tag after the container's version: <c>sadk</c>, <c>rc00</c>.
    /// </summary>
    public string Tag { get; }

    internal byte[] TagBytes { get; }

    /// <summary>
    /// The extensions (lower case, with the dot) whose files keep the base key.
    /// </summary>
    public IReadOnlyList<string> BaseKeyExtensions { get; }

    /// <summary>
    /// The base key (16 bytes).
    /// </summary>
    public ReadOnlySpan<byte> BaseKey => baseKey;

    internal byte[] BaseKeyCopy() => (byte[])baseKey.Clone();

    /// <summary>
    /// <i>Die Siedler: Aufbruch der Kulturen</i>: the tag <c>sadk</c>, the base key of <c>FileCrypt_DeriveFileKey</c> S 006eeac0
    /// (read in the binary; the bytes of the UUID <c>bd8cc2bd-3067-4bf8-b49b-1bf9f6822ef4</c>), <c>.s2m</c> and <c>.aav</c> keeping
    /// it.
    /// </summary>
    public static ContainerGame Adk { get; } =
        new("sadk", SadkContainer.Le(0xBDC28CBD, 0xF84B6730, 0xF91B9BB4, 0xF42E82F6), ".s2m", ".aav");

    /// <summary>
    /// <i>The Settlers II: 10th Anniversary</i> (DnG, <i>Die Siedler II: Die nächste Generation</i>), the same engine's older
    /// build: the tag <c>rc00</c> and the bytes of the UUID <c>c95946ca-d9f0-4f0a-a100-aab8cbe8db6b</c> as its base key, <c>.s2m</c>
    /// and <c>.sav</c> keeping it. [inferred] from the S2-modders decrypter (<c>S2-10th-Anniversary-decrypter</c>,
    /// <c>decryptor_s2/src/lib.rs</c>, MIT, whose program DnG-AdK-Mapedit runs on DnG maps): DnG's own executable was not read.
    /// </summary>
    public static ContainerGame Dng { get; } = new("rc00", Guid.Parse("c95946ca-d9f0-4f0a-a100-aab8cbe8db6b").ToByteArray(true), ".s2m", ".sav");

    /// <summary>
    /// The games a container is told apart by (<see cref="SadkContainer.GameOf"/>).
    /// </summary>
    public static IReadOnlyList<ContainerGame> All { get; } = [Adk, Dng];

    public override string ToString() => Tag;
}
