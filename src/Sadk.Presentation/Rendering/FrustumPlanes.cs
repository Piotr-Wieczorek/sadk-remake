using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A camera's frustum planes (<c>Camera3D.GetFrustum()</c>: Godot's planes, facing out) read into an array the reader keeps,
/// so a per-frame visibility test reads plain planes: no array per read, and no marshalling of Godot's array per tested box.
/// The kept array grows to the plane count asked for when that is larger (<see cref="Reserve"/>); it never limits it.
/// <para>
/// A read of a camera in the tree whose projection and camera transform are those of the last read returns the kept planes
/// without asking Godot again: Godot's frustum is a function of exactly these two (<c>Camera3D::get_frustum</c> in Godot
/// 4.7.2's <c>scene/3d/camera_3d.cpp</c>: <c>_get_camera_projection(_near).get_projection_planes(get_camera_transform())</c>;
/// the projection holds the viewport's aspect, the mode, the field of view or size, the frustum offset, near, far and the kept
/// axis, the camera transform the global or interpolated transform with the offsets), and each read made a Godot array, a
/// tracked object whose bookkeeping outlives a young collection. A camera that stands still is asked once.
/// </para>
/// </summary>
public sealed class FrustumPlanes
{
    Plane[] planes = [];
    int count;
    // what the kept planes were read from (no camera: nothing kept)
    Camera3D? readCamera;
    Projection readProjection;
    Transform3D readTransform;

    /// <summary>
    /// The planes of the last <see cref="Read"/> or <see cref="Reserve"/> (empty before the first), valid until the next one.
    /// </summary>
    public ReadOnlySpan<Plane> Planes => planes.AsSpan(0, count);

    /// <summary>
    /// Reads the camera's frustum now and returns its planes (<see cref="Planes"/>).
    /// </summary>
    public ReadOnlySpan<Plane> Read(Camera3D camera)
    {
        // outside the tree the projection and the transform cannot be read without Godot's errors: asked as it is
        if (!camera.IsInsideTree()) return ReadFromGodot(camera, null);
        var projection = camera.GetCameraProjection();
        var transform = camera.GetCameraTransform();
        if (ReferenceEquals(camera, readCamera) && projection == readProjection && transform == readTransform) return Planes;
        var read = ReadFromGodot(camera, camera);
        (readProjection, readTransform) = (projection, transform);
        return read;
    }

    // Godot's planes into the kept array; `keyed` the camera they are kept for (null: kept for none)
    ReadOnlySpan<Plane> ReadFromGodot(Camera3D camera, Camera3D? keyed)
    {
        var read = camera.GetFrustum();
        // the typed array wraps an untyped one with a finalizer: released here, not left to the collector
        using var native = (Godot.Collections.Array)read;
        var into = Reserve(read.Count);
        for (int i = 0; i < into.Length; i++) into[i] = read[i];
        readCamera = keyed;
        return into;
    }

    /// <summary>
    /// The first <paramref name="planeCount"/> planes of the kept array, for the caller to fill: the array is made longer
    /// when it is shorter, and never shorter. The kept planes then belong to no camera (the next <see cref="Read"/> asks Godot).
    /// </summary>
    public Span<Plane> Reserve(int planeCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(planeCount);
        if (planes.Length < planeCount) planes = new Plane[planeCount];
        count = planeCount;
        readCamera = null;
        return planes.AsSpan(0, planeCount);
    }
}
