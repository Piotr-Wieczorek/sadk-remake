using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A surface added to a mesh with its Godot collections alive until the native call returns. Godot's C# binding of
/// <see cref="ArrayMesh.AddSurfaceFromArrays"/> (and of <see cref="RenderingServer.MeshAddSurfaceFromArrays"/>) passes the
/// native call only the collections' native values and keeps no reference to their wrappers: the caller's array when the
/// caller does not use it afterwards, and the empty blend-shape list and LOD dictionary the binding makes for a <c>null</c>
/// argument, can be collected during the call, and a wrapper's finalizer destroys its native collection while Godot copies it
/// (<c>Condition "!success" is true</c> at <c>core/variant/array.cpp</c> <c>_ref</c>, the surface built from an empty array).
/// Under the allocation rate of a fast match this happened about once in three minutes on the terrain's workers. Here the
/// three collections are referenced past the call.
/// </summary>
[ModApi]
public static class MeshSurfaces
{
    /// <summary>
    /// <see cref="ArrayMesh.AddSurfaceFromArrays"/> without blend shapes and LODs, <paramref name="arrays"/> kept alive through it.
    /// </summary>
    public static void Add(ArrayMesh mesh, Mesh.PrimitiveType primitive, Godot.Collections.Array arrays, Mesh.ArrayFormat flags = 0)
    {
        var blendShapes = new Godot.Collections.Array<Godot.Collections.Array>();
        using var lods = new Godot.Collections.Dictionary();
        mesh.AddSurfaceFromArrays(primitive, arrays, blendShapes, lods, flags);
        GC.KeepAlive(arrays);
        GC.KeepAlive(blendShapes);
    }

    /// <summary>
    /// <see cref="RenderingServer.MeshAddSurfaceFromArrays"/> without blend shapes and LODs, <paramref name="arrays"/> kept alive
    /// through it.
    /// </summary>
    public static void Add(Rid mesh, RenderingServer.PrimitiveType primitive, Godot.Collections.Array arrays,
        RenderingServer.ArrayFormat flags = 0)
    {
        using var blendShapes = new Godot.Collections.Array();
        using var lods = new Godot.Collections.Dictionary();
        RenderingServer.MeshAddSurfaceFromArrays(mesh, primitive, arrays, blendShapes, lods, flags);
        GC.KeepAlive(arrays);
    }
}
