using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The tests that register edit kinds (<c>EditObjectKinds.Register</c>: the spawn points' kind, as core.mapeditor does when it
/// loads) into the process-wide registry. They run alone: a kind registered during another class's edit changes what that edit
/// keeps for its undo (a whole-map logic preset run while a cave kind came and went undid to other bytes).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EditKindsCollection
{
    public const string Name = "mapeditor.editkinds";
}
