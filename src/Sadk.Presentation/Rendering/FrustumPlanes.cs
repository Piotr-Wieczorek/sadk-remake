using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A camera's frustum planes (<c>Camera3D.GetFrustum()</c>: Godot's planes, facing out) read into an array the reader keeps,
/// so a per-frame visibility test reads plain planes: no array per read, and no marshalling of Godot's array per tested box.
/// The kept array grows to the plane count asked for when that is larger (<see cref="Reserve"/>); it never limits it.
/// <para>
/// Godot's frustum is a function of the camera's projection and camera transform alone (<c>Camera3D::get_frustum</c> in Godot
/// 4.7.2's <c>scene/3d/camera_3d.cpp</c>: <c>_get_camera_projection(_near).get_projection_planes(get_camera_transform())</c>;
/// the projection holds the viewport's aspect, the mode, the field of view or size, the frustum offset, near, far and the kept
/// axis, the camera transform the global or interpolated transform with the offsets). A read of a camera in the tree reads
/// those two and computes the planes from them as Godot does (<see cref="ProjectionPlanes"/>), so a moving camera makes no
/// Godot array per frame (a tracked object whose bookkeeping outlives a young collection); one whose two are those of the
/// last read returns the kept planes. Only a camera outside the tree is asked through <c>GetFrustum</c>.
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
    [Sadk.Engine.HotPath]
    public ReadOnlySpan<Plane> Read(Camera3D camera)
    {
        // outside the tree the projection and the transform cannot be read without Godot's errors: asked as it is
        if (!camera.IsInsideTree()) return ReadFromGodot(camera);
        var projection = camera.GetCameraProjection();
        var transform = camera.GetCameraTransform();
        if (ReferenceEquals(camera, readCamera) && projection == readProjection && transform == readTransform) return Planes;
        var read = Reserve(6);
        ProjectionPlanes(projection, transform, read);
        (readCamera, readProjection, readTransform) = (camera, projection, transform);
        return read;
    }

    /// <summary>
    /// The six planes of a frustum, facing out, from a camera's projection and camera transform, as Godot computes them
    /// (<c>Projection::get_projection_planes</c> in Godot 4.7.2's <c>core/math/projection.cpp</c>, the planes extracted from
    /// the matrix's rows after Gribb and Hartmann, each negated, normalized and moved by <c>Transform3D::xform(Plane)</c>):
    /// near, far, left, top, right, bottom.
    /// </summary>
    [Sadk.Engine.HotPath]
    public static void ProjectionPlanes(in Projection projection, in Transform3D transform, Span<Plane> into)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(into.Length, 6);
        var p = projection;
        // Transform3D::xform(Plane): the basis's inverse transposed moves the normal
        var normals = transform.Basis.Inverse().Transposed();
        into[0] = Moved(p.X.W + p.X.Z, p.Y.W + p.Y.Z, p.Z.W + p.Z.Z, p.W.W + p.W.Z, transform, normals);
        into[1] = Moved(p.X.W - p.X.Z, p.Y.W - p.Y.Z, p.Z.W - p.Z.Z, p.W.W - p.W.Z, transform, normals);
        into[2] = Moved(p.X.W + p.X.X, p.Y.W + p.Y.X, p.Z.W + p.Z.X, p.W.W + p.W.X, transform, normals);
        into[3] = Moved(p.X.W - p.X.Y, p.Y.W - p.Y.Y, p.Z.W - p.Z.Y, p.W.W - p.W.Y, transform, normals);
        into[4] = Moved(p.X.W - p.X.X, p.Y.W - p.Y.X, p.Z.W - p.Z.X, p.W.W - p.W.X, transform, normals);
        into[5] = Moved(p.X.W + p.X.Y, p.Y.W + p.Y.Y, p.Z.W + p.Z.Y, p.W.W + p.W.Y, transform, normals);
    }

    // one extracted plane (a, b, c, d) negated and normalized (Plane::normalize: a zero normal makes the zero plane), then moved
    // by the transform (Transform3D::xform_fast: a point of the plane moved, the normal by the inverse transpose, normalized)
    [Sadk.Engine.HotPath]
    static Plane Moved(float a, float b, float c, float d, in Transform3D transform, in Basis normals)
    {
        var normal = -new Vector3(a, b, c);
        float length = normal.Length();
        if (length == 0)
        {
            normal = Vector3.Zero;
            d = 0;
        }
        else
        {
            normal /= length;
            d /= length;
        }
        var point = transform * (normal * d);
        var moved = (normals * normal).Normalized();
        return new Plane(moved, moved.Dot(point));
    }

    // Godot's planes into the kept array, kept for no camera
    ReadOnlySpan<Plane> ReadFromGodot(Camera3D camera)
    {
        var read = camera.GetFrustum();
        // the typed array wraps an untyped one with a finalizer: released here, not left to the collector
        using var native = (Godot.Collections.Array)read;
        var into = Reserve(read.Count);
        // (Reserve keeps the planes for no camera)
        for (int i = 0; i < into.Length; i++) into[i] = read[i];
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
