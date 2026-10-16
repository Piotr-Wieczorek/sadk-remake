namespace Core.Game.Village.Kernels;

public sealed partial class ConstructWork
{
    /// <summary>
    /// The three fields of the builder's <c>Construct</c> movie as a save holds them (<c>Construct::Store</c> S 0077ffd0).
    /// </summary>
    public void Restore(int phase, int strokesLeft, float workPerStroke)
    {
        Phase = phase;
        StrokesLeft = strokesLeft;
        WorkPerStroke = workPerStroke;
    }
}
