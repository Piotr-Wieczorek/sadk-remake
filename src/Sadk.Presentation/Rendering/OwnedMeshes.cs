using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A mesh or multimesh a layer made in code, put on its node in place of the one the node had, the old one freed at once.
/// <para>
/// A Godot resource made in C# is held by its wrapper. When a layer only drops the wrapper, the resource (its buffers in video
/// memory and Godot's copy of its arrays) stays until the collector finalizes the wrapper, and a wrapper that lived long enough
/// to be promoted (a region's mesh, a street's) is finalized only by a full collection, which the small managed heap seldom
/// needs: a layer that rebuilds its meshes as the camera moves or the map changes piles the replaced ones up, unseen by the
/// collector. Freeing them as they are replaced keeps the memory flat.
/// </para>
/// <para>
/// Only for a resource the caller made and shares with no one: disposing a shared resource's wrapper (a model library's mesh)
/// breaks the other users of that wrapper. A multimesh's own mesh is not touched.
/// </para>
/// </summary>
public static class OwnedMeshes
{
    /// <summary>
    /// <paramref name="node"/>'s mesh set to <paramref name="mesh"/> (none for null); the mesh it had freed, unless it is the same.
    /// </summary>
    public static void Replace(MeshInstance3D node, Mesh? mesh)
    {
        var old = node.Mesh;
        node.Mesh = mesh;
        if (old is not null && old != mesh) old.Dispose();
    }

    /// <summary>
    /// <paramref name="node"/>'s multimesh set to <paramref name="multimesh"/> (none for null); the multimesh it had freed, unless
    /// it is the same.
    /// </summary>
    public static void Replace(MultiMeshInstance3D node, MultiMesh? multimesh)
    {
        var old = node.Multimesh;
        node.Multimesh = multimesh;
        if (old is not null && old != multimesh) old.Dispose();
    }

    /// <summary>
    /// <paramref name="node"/> taken out of the tree and freed, and the mesh it had with it.
    /// </summary>
    public static void Free(MeshInstance3D node)
    {
        var old = node.Mesh;
        node.QueueFree();
        old?.Dispose();
    }
}
