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
/// caller's arrays are referenced past the call, and the empty blend-shape lists and LOD dictionary are made once and shared
/// (Godot only reads them, from any thread), so a surface makes none of these tracked objects either.
/// </summary>
[ModApi]
public static class MeshSurfaces
{
    static readonly Godot.Collections.Array<Godot.Collections.Array> NoBlendShapes = new();
    static readonly Godot.Collections.Array NoBlendShapesUntyped = new();
    static readonly Godot.Collections.Dictionary NoLods = new();

    /// <summary>
    /// <see cref="ArrayMesh.AddSurfaceFromArrays"/> without blend shapes and LODs, <paramref name="arrays"/> kept alive through it.
    /// </summary>
    public static void Add(ArrayMesh mesh, Mesh.PrimitiveType primitive, Godot.Collections.Array arrays, Mesh.ArrayFormat flags = 0)
    {
        mesh.AddSurfaceFromArrays(primitive, arrays, NoBlendShapes, NoLods, flags);
        GC.KeepAlive(arrays);
    }

    /// <summary>
    /// <see cref="RenderingServer.MeshAddSurfaceFromArrays"/> without blend shapes and LODs, <paramref name="arrays"/> kept alive
    /// through it.
    /// </summary>
    public static void Add(Rid mesh, RenderingServer.PrimitiveType primitive, Godot.Collections.Array arrays,
        RenderingServer.ArrayFormat flags = 0)
    {
        RenderingServer.MeshAddSurfaceFromArrays(mesh, primitive, arrays, NoBlendShapesUntyped, NoLods, flags);
        GC.KeepAlive(arrays);
    }
}
