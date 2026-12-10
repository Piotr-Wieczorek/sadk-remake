using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The records of the movies that a settler makes only at first use (a worker's <see cref="WorkerMovies"/>, a soldier's
/// walks, a specialist's <see cref="SpecialistMovies"/>), as fresh movies write them, kept per world. A settler that has
/// not made its movies yet writes them as never started (<c>Worker.Store.cs</c>). Such a record holds only the movies' tags
/// and initial values (steps 0, states 0, cells <see cref="MapPos.None"/>), nothing of the settler, so it is the same for
/// every settler of the world: it is written once by fresh movies and then copied. The checksum writes these records at
/// every net tick for every settler that has not worked yet, and building the movies for each of them was most of its
/// garbage.
/// <para>
/// <c>Simulation/FreshMovieRecordTests</c> compares the kept records with fresh movies' records for every settler of a
/// played match.
/// </para>
/// </summary>
internal sealed class FreshMovieRecords
{
    /// <summary>
    /// A worker's movies before <c>lastWorkTick</c>: <c>GoMining</c> to <c>GoHunting</c>.
    /// </summary>
    public FreshRecord WorkerHead { get; } = new();

    /// <summary>
    /// A worker's movies after <c>lastWorkTick</c>: <c>IdleOutside</c> to <c>GoDigging</c>.
    /// </summary>
    public FreshRecord WorkerTail { get; } = new();

    /// <summary>
    /// A soldier's <c>GoToWorkingPlace</c>.
    /// </summary>
    public FreshRecord SoldierGoToWorkingPlace { get; } = new();

    /// <summary>
    /// A soldier's <c>MoveToAttackBuilding</c>.
    /// </summary>
    public FreshRecord SoldierMoveToAttackBuilding { get; } = new();

    /// <summary>
    /// A soldier's <c>ReturnToMilitaryBuilding</c>.
    /// </summary>
    public FreshRecord SoldierReturnToMilitaryBuilding { get; } = new();

    /// <summary>
    /// A specialist's <c>GoDigging</c>.
    /// </summary>
    public FreshRecord SpecialistGoDigging { get; } = new();
}

/// <summary>
/// One fresh record of <see cref="FreshMovieRecords"/>, in the save's form and in the checksum's
/// (<see cref="Sadk.Formats.Binary.TaggedWriter.Untagged"/>).
/// </summary>
internal sealed class FreshRecord
{
    byte[]? tagged, untagged;

    /// <summary>
    /// Writes the record into <paramref name="w"/>; the first time in each form, <paramref name="writeFresh"/> writes it with
    /// fresh movies of <paramref name="owner"/> (a lambda that captures nothing allocates nothing).
    /// </summary>
    public void Write<TOwner>(SaveWriter w, TOwner owner, Action<SaveWriter, TOwner> writeFresh)
    {
        ref var bytes = ref w.Untagged ? ref untagged : ref tagged;
        if (bytes is null)
        {
            var fresh = new SaveWriter(0x100) { Untagged = w.Untagged };
            writeFresh(fresh, owner);
            bytes = fresh.ToArray();
        }
        w.Bytes(bytes);
    }
}
