
namespace Core.Game.Settlers;

public sealed partial class WorkerMovies
{
    /// <summary>
    /// The gatherers' movies (<see cref="GathererMovies"/>); null in a world without a transport system.
    /// </summary>
    public GathererMovies? Gatherers { get; }
}
