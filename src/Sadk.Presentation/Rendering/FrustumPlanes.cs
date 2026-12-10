using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A camera's frustum planes (<c>Camera3D.GetFrustum()</c>: Godot's planes, facing out) read into an array the reader keeps,
/// so a per-frame visibility test reads plain planes: no array per read, and no marshalling of Godot's array per tested box.
/// The kept array grows to the plane count asked for when that is larger (<see cref="Reserve"/>); it never limits it.
/// </summary>
public sealed class FrustumPlanes
{
    Plane[] planes = [];
    int count;

    /// <summary>
    /// The planes of the last <see cref="Read"/> or <see cref="Reserve"/> (empty before the first), valid until the next one.
    /// </summary>
    public ReadOnlySpan<Plane> Planes => planes.AsSpan(0, count);

    /// <summary>
    /// Reads the camera's frustum now and returns its planes (<see cref="Planes"/>).
    /// </summary>
    public ReadOnlySpan<Plane> Read(Camera3D camera)
    {
        var read = camera.GetFrustum();
        // the typed array wraps an untyped one with a finalizer: released here, not left to the collector
        using var native = (Godot.Collections.Array)read;
        var into = Reserve(read.Count);
        for (int i = 0; i < into.Length; i++) into[i] = read[i];
        return into;
    }

    /// <summary>
    /// The first <paramref name="planeCount"/> planes of the kept array, for the caller to fill: the array is made longer
    /// when it is shorter, and never shorter.
    /// </summary>
    public Span<Plane> Reserve(int planeCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(planeCount);
        if (planes.Length < planeCount) planes = new Plane[planeCount];
        count = planeCount;
        return planes.AsSpan(0, planeCount);
    }
}
