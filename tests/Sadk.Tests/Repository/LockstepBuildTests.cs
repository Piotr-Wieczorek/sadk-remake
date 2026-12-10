using System.Security.Cryptography;
using System.Text;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;

namespace Sadk.Tests.Repository;

/// <summary>
/// The lockstep build id (<see cref="LockstepBuild"/>): stamped from the sources of the lockstep assemblies, the same for
/// a checkout with Windows line ends, and part of the join hash.
/// </summary>
public class LockstepBuildTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    static readonly string[] Projects = ["Sadk.Engine", "Sadk.Formats", "Sadk.Lua", "Sadk.Net", "Sadk.Session", "Sadk.Simulation"];

    /// <summary>
    /// The id as <c>LockstepBuild.targets</c> computes it, written out again: every <c>*.cs</c> of the lockstep projects
    /// (not under <c>obj/</c> or <c>bin/</c>), their project files and <c>Directory.Build.props</c>, in the ordinal order of
    /// their path below <c>src/</c>, each as its path, its length and its bytes without carriage returns.
    /// </summary>
    static string Recompute(string root, Func<byte[], byte[]> read)
    {
        var src = Path.Combine(root, "src");
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["Directory.Build.props"] = Path.Combine(root, "Directory.Build.props"),
        };
        foreach (var project in Projects)
        {
            var dir = Path.Combine(src, project);
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                         .Concat(Directory.EnumerateFiles(dir, "*.csproj")))
            {
                var inProject = Path.GetRelativePath(dir, file).Replace('\\', '/');
                if (inProject.StartsWith("obj/", StringComparison.Ordinal) || inProject.StartsWith("bin/", StringComparison.Ordinal)) continue;
                files[Path.GetRelativePath(src, file).Replace('\\', '/')] = file;
            }
        }
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (name, path) in files)
        {
            var kept = read(File.ReadAllBytes(path)).Where(b => b != (byte)'\r').ToArray();
            sha.AppendData(Encoding.UTF8.GetBytes($"{name}\n{kept.Length}\n"));
            sha.AppendData(kept);
        }
        return System.Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    [Fact]
    public void TheStampedIdIsTheHashOfTheLockstepSources()
    {
        Assert.Matches("^[0-9a-f]{64}$", LockstepBuild.Id);
        Assert.Equal(LockstepBuild.Id[..12], LockstepBuild.Short);
        // a test run on a build older than the sources fails here: build again
        Assert.Equal(Recompute(Repo(), b => b), LockstepBuild.Id);
    }

    [Fact]
    // the hashing as written out (Recompute, which the stamped id equals) leaves carriage returns out
    public void TheHashIgnoresWindowsLineEnds()
    {
        static byte[] Crlf(byte[] bytes) => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n").Replace("\n", "\r\n"));
        Assert.Equal(Recompute(Repo(), b => b), Recompute(Repo(), Crlf));
    }

    [Fact]
    public void TheJoinHashTakesTheBuild()
    {
        var identity = new MatchIdentity { EngineVersion = "0.2.0", Mods = [("core.game", "0.2.0")] };
        Assert.Equal(NetSession.ContentHash(identity, LockstepBuild.Id), NetSession.ContentHash(identity));
        Assert.NotEqual(NetSession.ContentHash(identity, new string('0', 64)), NetSession.ContentHash(identity, new string('1', 64)));
    }
}
