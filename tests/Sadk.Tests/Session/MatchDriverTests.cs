using Core.Game.Rendering;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Session;

/// <summary>
/// The match's driver service (<see cref="IMatchDriver"/>, docs/remake/mod-api.md §5.2) over a tick driver, as the base game's
/// session part offers it (<see cref="SessionDriver"/>): a save through it is the host's own save byte for byte (the path the
/// save handler took before, <see cref="SimHost.RequestSave"/> with <see cref="SaveGame.FileExtensionFor(World)"/>), with and
/// without the simulation's thread; the local time scale and the command log are the host's.
/// </summary>
public class MatchDriverTests
{
    static string Folder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sadk-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "host"));
        Directory.CreateDirectory(Path.Combine(folder, "service"));
        return folder;
    }

    [Fact]
    public void ASaveThroughTheServiceIsTheHostsOwnByteForByte()
    {
        var (world, host, _) = SimKit.Offline();
        string folder = Folder();
        try
        {
            host.Step(40);
            IMatchDriver driver = new SessionDriver(host, () => Path.Combine(folder, "log.sadkreplay"));
            Assert.Equal(SaveGame.FileExtensionFor(world), driver.SaveExtension);
            // the same file name in two folders: the container is keyed by the file's name
            string before = Path.Combine(folder, "host", "match" + SaveGame.FileExtensionFor(world));
            string through = Path.Combine(folder, "service", "match" + driver.SaveExtension);
            SaveTicket? hostTold = null, serviceTold = null;
            var old = host.RequestSave(before, null, t => hostTold = t);
            var made = driver.Save(through, null, t => serviceTold = t);
            Assert.Same(old, hostTold);
            Assert.Same(made, serviceTold);
            Assert.Null(old.Error);
            Assert.Null(made.Error);
            Assert.Equal(old.Tick, made.Tick);
            Assert.Equal(old.Bytes, made.Bytes);
            Assert.Equal(File.ReadAllBytes(before), File.ReadAllBytes(through));
        }
        finally
        {
            host.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AThreadedSaveThroughTheServiceIsTheHostsOwnByteForByte()
    {
        var (world, host, clock) = SimKit.Clocked();
        string folder = Folder();
        try
        {
            host.StartThread();
            SimKit.Frame(host, clock, SimKit.Interval * 10);
            IMatchDriver driver = new SessionDriver(host, () => Path.Combine(folder, "log.sadkreplay"));
            string before = Path.Combine(folder, "host", "match" + driver.SaveExtension);
            string through = Path.Combine(folder, "service", "match" + driver.SaveExtension);
            SaveTicket? hostTold = null, serviceTold = null;
            // asked in the same frame: served in order at one service point, between the same two ticks
            var old = host.RequestSave(before, null, t => hostTold = t);
            var made = driver.Save(through, null, t => serviceTold = t);
            host.AwaitIdle();
            // both captured; their files are written on workers: once both are written, the next frame tells
            Assert.True(SpinWait.SpinUntil(() => old.IsDone && made.IsDone, TimeSpan.FromSeconds(60)), "the saves were not written within a minute");
            host.Advance(0, 0);
            Assert.Same(old, hostTold);
            Assert.Same(made, serviceTold);
            Assert.Null(made.Error);
            Assert.Equal(old.Tick, made.Tick);
            Assert.Equal(old.Bytes, made.Bytes);
            Assert.Equal(File.ReadAllBytes(before), File.ReadAllBytes(through));
            Assert.Equal(SaveGame.FileExtensionFor(world), driver.SaveExtension);
        }
        finally
        {
            host.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheLocalTimeScaleAndTheLogAreTheHosts()
    {
        var (_, host, _) = SimKit.Offline();
        string folder = Folder();
        try
        {
            IMatchDriver driver = new SessionDriver(host, () => Path.Combine(folder, "default.sadkreplay"));
            Assert.Null(driver.LocalTimeScale);
            driver.SetLocalTimeScale(2.5f);
            Assert.Equal(2.5f, driver.LocalTimeScale);
            Assert.Equal(2.5f, ((IMatchHost)host).Clock.TimeScale);
            driver.ClearLocalTimeScale();
            Assert.Null(driver.LocalTimeScale);
            host.Step(6);
            Assert.Equal(0, driver.Owed);
            Assert.True(driver.WriteLog(null));
            var log = CommandLog.Read(Path.Combine(folder, "default.sadkreplay"), host.Commands);
            Assert.Equal(host.FinishLog().EndStateHash, log.EndStateHash);
            Assert.Null(driver.SaveDue);
        }
        finally
        {
            host.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }
}
