using Sadk.Formats.Effects;
using Sadk.Formats.Install;
using Sadk.Formats.Text;

namespace Sadk.Tests.Convert;

public sealed class FormatsTests
{
    static readonly string[] Paths =
    {
        "game/buildings/PB_B_Bakery01/door_open.KEX",
        "game/buildings/PB_E_Bakery01/door_open.KEX",
        "game/maps/campaignMaps/C02_11bigBUILD.lua",
        "game/character/meshes/bavarian_colorindices_luminance.dds",
        "lobby/avatars/bavarian_colorindices_luminance.dds",
    };

    [Fact]
    public void OneCandidateWinsWhateverTheFolders() =>
        Assert.Equal("game/maps/campaignMaps/C02_11bigBUILD.lua",
            new BareNameIndex(Paths).Resolve(@"[data]\scripts\campaignMaps\C02_11bigBUILD.lua"));

    [Fact]
    public void DuplicatesAreDecidedByTheLastFolder()
    {
        var index = new BareNameIndex(Paths);
        Assert.Equal("game/buildings/PB_E_Bakery01/door_open.KEX", index.Resolve(@"[data]\buildings\pb_e_bakery01\door_open.kex", out int n));
        Assert.Equal(2, n);
        Assert.Equal("lobby/avatars/bavarian_colorindices_luminance.dds", index.Resolve(@"x\avatars\bavarian_colorindices_luminance.dds"));
    }

    [Fact]
    public void ABareDuplicateResolvesToNothing() =>
        Assert.Null(new BareNameIndex(Paths).Resolve("bavarian_colorindices_luminance.dds"));

    [Fact]
    public void TextTableFollowsTheOriginalsRules()
    {
        var t = TextTable.Parse("; comment\r\n#\tskipped\r\nkey\tvalue\r\ntwo\tx\ty\r\nnotab\r\n\r\nkey\tlater\\nline\r\n//x\ty\r\n");
        Assert.Equal("later\nline", t["key"]);
        Assert.Equal("y", t["two"]);
        Assert.Equal("notab", t["notab"]);
        Assert.False(t.ContainsKey("#"));
        Assert.False(t.ContainsKey("//x"));
    }

    [Fact]
    public void Cp1252HighBytes() => Assert.Equal("€„…–ä", Cp1252.Decode(new byte[] { 0x80, 0x84, 0x85, 0x96, 0xE4 }));

    [Fact]
    public void PfxJsonRoundTrip()
    {
        var f = new PfxFile
        {
            Version = "0002", MaxLoops = 2, Pos = new(1, 2, 3), Size = 0.1f, Ttl = 1.5f, TtlVar = 2f, Color = new(1, 0.5f, 0.25f, 1),
            Renderer = PfxRenderer.TexAnim, TexMin = new(0, 0.25f), TexMax = new(0.125f, 0.5f), NumFrames = 4, ParticleCount = 30,
            Curves = new[] { new PfxCurve(1, new[] { 0.1f, 0.2f }), new PfxCurve(5, new[] { 1f, 2f, 3f }, 7), new PfxCurve(0, new[] { 0.3f }), new PfxCurve(4, new[] { 1f, 2, 3, 4, 5, 6 }) },
            PassIndex = 3,
        };
        var back = PfxJson.Read(PfxJson.Write(f), applyLoadFixups: false);
        Assert.Equal(PfxJson.Write(f), PfxJson.Write(back));
        Assert.Equal(2f, back.TtlVar);                                               // kept as written
        Assert.Equal(1.4f, PfxJson.Read(PfxJson.Write(f)).TtlVar, 5);                // the original's fix-up on load
        Assert.Equal(7, back.Curves[1].Offset);
    }
}
