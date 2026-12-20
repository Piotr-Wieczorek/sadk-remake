using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A class derived from the base game's worker for SettlerClassTests.

/// <summary>
/// <c>settler.worker</c> replaced: every worker is a <see cref="CountingWorker"/>.
/// </summary>
[SlotImplementation(SettlerClassNames.Worker)]
public sealed class CountingWorkerClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new CountingWorker(init);
}

/// <summary>
/// The base game's worker, counting its active updates in a saved member and the ticks since its last arrival in bytes of its
/// own; both through a save, the count in the checksum.
/// </summary>
public sealed class CountingWorker(SettlerInit init) : Worker(init)
{
    [Saved] public int Updates;

    public int SinceArrival { get; private set; }

    protected override void UpdateClass()
    {
        if (SettlerStates.IsActive(State)) Updates++;
        SinceArrival = State == SettlerStates.GoToWorkingPlace ? 0 : SinceArrival + 1;
        base.UpdateClass();
    }

    protected override void SaveOwn(SaveWriter w) => w.Int32(SinceArrival);

    protected override void LoadOwn(SaveReader r, SaveLoad load) => SinceArrival = r.Int32();

    protected override void WriteOwnChecksum(ChecksumWriter w) => w.Int32(SinceArrival);
}
