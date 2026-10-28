using Sadk.Tests.Simulation;

namespace Sadk.Tests.Repository;

/// <summary>
/// The SDK guide names the base game's systems in their tick order, so a mod author knows what to anchor a system on
/// (<c>src/Sdk/README.md</c>, the list after <c>&lt;!-- base systems: kept by BaseSystemListTests --&gt;</c>): one line per
/// system, <c>- `id` (`Type`)</c>, the engine's and core.game's as the catalog orders them.
/// </summary>
public sealed class BaseSystemListTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    [Fact]
    public void TheGuideListsTheBaseSystemsInTheirOrder()
    {
        var expected = SimKit.Catalog(SimKit.CoreGame).Systems.Where(s => s.Base).Select(s => $"- `{s.Id}` (`{s.Type.Name}`)").ToList();
        var guide = File.ReadAllLines(Path.Combine(Repo(), "src", "Sdk", "README.md"));
        int start = Array.IndexOf(guide, "<!-- base systems: kept by BaseSystemListTests -->");
        Assert.True(start >= 0, "src/Sdk/README.md has no base systems marker");
        var listed = guide.Skip(start + 1).SkipWhile(l => l.Length == 0).TakeWhile(l => l.StartsWith("- `", StringComparison.Ordinal)).ToList();
        Assert.True(listed.SequenceEqual(expected), "the guide's base systems should read:\n" + string.Join("\n", expected));
    }
}
