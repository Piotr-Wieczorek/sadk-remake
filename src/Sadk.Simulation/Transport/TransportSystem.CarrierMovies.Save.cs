using Core.Game.Settlers;

namespace Core.Game.Transport;

public sealed partial class TransportSystem
{
    /// <summary>
    /// The carrier's job movies when it has them (made at first use, <see cref="MoviesOf"/>), for the carrier's save record
    /// (<c>Carrier::Store</c> S 0065a840 writes them as the carrier's members).
    /// </summary>
    internal CarrierMovies? ExistingMoviesOf(Carrier c) => movies.GetValueOrDefault(c.Id);

    /// <summary>
    /// A loaded carrier's movies, read before its id was known (the id comes with the base record after them).
    /// </summary>
    internal void AdoptLoadedMovies(Carrier c, CarrierMovies m) => movies[c.Id] = m;
}
