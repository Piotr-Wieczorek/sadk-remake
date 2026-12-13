using Sadk.Formats.Container;
using Xunit;

namespace Sadk.Tests.Formats;

/// <summary>
/// The container's second game (<see cref="ContainerGame.Dng"/>, docs/remake/map-editor.md §6.5): a DnG container written and
/// read back, told apart from AdK's by its tag, and AdK's path unchanged to the byte.
/// </summary>
public sealed class DngContainerTests
{
    static byte[] Plain()
    {
        var plain = new byte[6000];
        new Random(11).NextBytes(plain.AsSpan(0, 2500));
        for (int i = 2500; i < plain.Length; i++) plain[i] = (byte)(i % 5 == 0 ? 0 : i / 400);
        return plain;
    }

    /// <summary>
    /// A DnG container carries the tag <c>rc00</c>, reads back to its bytes under its name, a <c>.s2m</c> and a <c>.sav</c> under
    /// any name of their extension (they keep the base key), another extension only under its own name; AdK's reader does not
    /// take it, nor DnG's AdK's.
    /// </summary>
    [Fact]
    public void ADngContainerReadsBackAndIsToldApartFromAdks()
    {
        var plain = Plain();
        foreach (var name in new[] { "Island.s2m", "Save1.sav", "settings.cfg" })
        {
            var blob = SadkContainer.Encrypt(plain, name, ContainerGame.Dng);
            Assert.Equal("rc00"u8.ToArray(), blob[4..8]);
            Assert.Same(ContainerGame.Dng, SadkContainer.GameOf(blob));
            Assert.False(SadkContainer.IsEncrypted(blob));
            Assert.Equal(plain, SadkContainer.Decrypt(blob, name, ContainerGame.Dng));
            Assert.Throws<InvalidDataException>(() => SadkContainer.Decrypt(blob, name));
        }
        Assert.Equal(plain, SadkContainer.Decrypt(SadkContainer.Encrypt(plain, "a.s2m", ContainerGame.Dng), "b.s2m", ContainerGame.Dng));
        Assert.Equal(plain, SadkContainer.Decrypt(SadkContainer.Encrypt(plain, "a.sav", ContainerGame.Dng), "b.sav", ContainerGame.Dng));
        Assert.Throws<InvalidDataException>(() =>
            SadkContainer.Decrypt(SadkContainer.Encrypt(plain, "a.cfg", ContainerGame.Dng), "b.cfg", ContainerGame.Dng));
        var adk = SadkContainer.Encrypt(plain, "Island.s2m");
        Assert.Same(ContainerGame.Adk, SadkContainer.GameOf(adk));
        Assert.Throws<InvalidDataException>(() => SadkContainer.Decrypt(adk, "Island.s2m", ContainerGame.Dng));
        Assert.Null(SadkContainer.GameOf(plain));
        // the same plaintext under the two games' keys: only the tag, the key's CRC and the scrambled payload differ
        var dng = SadkContainer.Encrypt(plain, "Island.s2m", ContainerGame.Dng);
        Assert.Equal(adk.Length, dng.Length);
        Assert.Equal(adk[8..12], dng[8..12]);
        Assert.Equal(adk[16..20], dng[16..20]);
    }

    /// <summary>
    /// The methods without a game are AdK's to the byte, and AdK's base key, read in the binary (<c>FileCrypt_DeriveFileKey</c>
    /// S 006eeac0), is the bytes of a UUID in the order the decrypter takes DnG's from (<c>Guid.ToByteArray(bigEndian: true)</c>):
    /// the evidence that DnG's key is derived the same way.
    /// </summary>
    [Fact]
    public void AdksPathIsUnchanged()
    {
        var plain = Plain();
        foreach (var name in new[] { "x.s2m", "Autosave.aav", "C02.sav", "settings.cfg" })
        {
            var blob = SadkContainer.Encrypt(plain, name);
            Assert.Equal(blob, SadkContainer.Encrypt(plain, name, ContainerGame.Adk));
            Assert.Equal("sadk"u8.ToArray(), blob[4..8]);
            Assert.True(SadkContainer.IsEncrypted(blob));
            Assert.Equal(plain, SadkContainer.Decrypt(blob, name));
        }
        Assert.Equal(Guid.Parse("bd8cc2bd-3067-4bf8-b49b-1bf9f6822ef4").ToByteArray(true), ContainerGame.Adk.BaseKey.ToArray());
        Assert.Equal(16, ContainerGame.Dng.BaseKey.Length);
        Assert.Equal(["sadk", "rc00"], ContainerGame.All.Select(g => g.Tag));
    }

    /// <summary>
    /// Every shipped map's container is AdK's and writes back to the same plaintext through the game-less and the AdK methods.
    /// </summary>
    [Fact]
    public void TheShippedMapsAreAdkContainers()
    {
        var folder = Path.Combine(TestPaths.Install, "data", "game", "maps");
        if (!Directory.Exists(folder)) return;
        int n = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*.s2m", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Take(6))
        {
            var blob = File.ReadAllBytes(file);
            if (SadkContainer.GameOf(blob) is null) continue;
            Assert.Same(ContainerGame.Adk, SadkContainer.GameOf(blob));
            var name = Path.GetFileName(file);
            var plain = SadkContainer.Decrypt(blob, name);
            Assert.Equal(plain, SadkContainer.Decrypt(blob, name, ContainerGame.Adk));
            Assert.Equal(plain, SadkContainer.Decrypt(SadkContainer.Encrypt(plain, name), name));
            n++;
        }
        Assert.True(n > 0 || !Directory.EnumerateFiles(folder, "*.s2m", SearchOption.AllDirectories).Any());
    }
}
