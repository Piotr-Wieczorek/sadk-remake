using Core.Game.MapScript;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's system that stands still while a cinematic's screen is open (PlayerRuleTests): it counts the cinematics it saw.
/// </summary>
[SimSystem("test.cinematicListener", After = "core.game.chests")]
public sealed class CinematicListener : SimSystem, ICinematicPause
{
    [Saved] public int Began;
    [Saved] public int Ended;
    [Saved] public bool Paused;

    public void BeginCinematic()
    {
        Began++;
        Paused = true;
    }

    public void EndCinematic()
    {
        Ended++;
        Paused = false;
    }
}

/// <summary>
/// A mod's system with map objects of its own section (PlayerRuleTests): in the editor's world it takes an id when placing
/// (which must be of the set-up range) and takes a mark off the exported grid bits (the first cell's logic-object bit).
/// </summary>
[SimSystem("test.editorObjects", After = "core.game.chests")]
public sealed class EditorObjects : SimSystem, Core.Game.Editing.IEditorSetUp
{
    public int Placed;
    public ulong PlacedId;
    public int TookOff;

    public void PlaceForEditing()
    {
        Placed++;
        PlacedId = World.Ids.Assign();
    }

    public void TakeOffMarks(uint[] gridStates, Core.Game.Map.MapSystem map)
    {
        TookOff++;
        gridStates[0] &= ~Sadk.Engine.Simulation.GridBits.LogicObject;
    }
}
