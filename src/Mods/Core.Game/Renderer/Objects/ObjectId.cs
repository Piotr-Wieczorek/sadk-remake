namespace Core.Game.Rendering.Objects;

/// <summary>
/// The lists of a map that hold map objects, in the order the original hands them to the renderer
/// (NLogic::System::PostLoad S 005273d0).
/// </summary>
public enum MapObjectList
{
    Route,
    Harbor,
    Deposit,
    Doodad,
    Spawn,
    Flag,

    /// <summary>
    /// A flag that serves a harbour (<c>Scene::OnFlagCreated</c> S 00682ca0 draws it with its own element).
    /// </summary>
    HarborFlag,
}

/// <summary>
/// The identity of a map object's render object (docs/remake/renderer.md §4.1): the simulation entity it draws, and a
/// sub index for the parts of one entity drawn as objects of their own (each end buoy of a sea route is one).
/// <para>
/// Until the simulation publishes entities, the entity is the logic object id the map stores for the object (its
/// UID, the same number the simulation will use); an object the map stores without one gets a negative id made from
/// its list and index, so it is still stable for that map.
/// </para>
/// </summary>
public readonly record struct ObjectId(long Entity, int Sub = 0)
{
    /// <summary>
    /// The id of an object of a map list: its stored UID, or a negative id from list and index.
    /// </summary>
    public static ObjectId FromMap(long? uid, MapObjectList list, int index, int sub = 0) =>
        new(uid ?? -((((long)list + 1) << 32) | (uint)index), sub);

    public override string ToString() => Sub == 0 ? Entity.ToString() : $"{Entity}.{Sub}";
}
