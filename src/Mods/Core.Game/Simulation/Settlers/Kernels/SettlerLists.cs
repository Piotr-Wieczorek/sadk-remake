namespace Core.Game.Settlers.Kernels;

/// <summary>
/// <c>ESettlerType</c> (<c>GoodProperty +0x7c</c>, <c>properties.gp_setSettlerType</c>; settlers-jobs.md §2.1): the index of
/// a settler's list in <c>NSettlers::System</c>.
/// </summary>
public static class SettlerTypes
{
    /// <summary>
    /// <c>settlerType_Worker</c>, <c>NSettlers::Worker</c>, list <c>+0x04</c>.
    /// </summary>
    public const int Worker = 0;
    /// <summary>
    /// <c>settlerType_Constructor</c>, <c>NSettlers::Constructor</c>, list <c>+0x14</c>.
    /// </summary>
    public const int Constructor = 1;
    /// <summary>
    /// <c>settlerType_Carrier</c>, <c>NSettlers::Carrier</c>, list <c>+0x24</c>.
    /// </summary>
    public const int Carrier = 2;
    /// <summary>
    /// <c>settlerType_Soldier</c>, <c>NSettlers::Soldier</c>, list <c>+0x34</c>.
    /// </summary>
    public const int Soldier = 3;
    /// <summary>
    /// <c>settlerType_Specialist</c>, <c>NSettlers::Specialist</c>, list <c>+0x44</c>.
    /// </summary>
    public const int Specialist = 4;
    /// <summary>
    /// <c>settlerType_NPC</c>, <c>NSettlers::NPC</c>, list <c>+0x54</c>.
    /// </summary>
    public const int Npc = 5;

    /// <summary>
    /// The number of lists.
    /// </summary>
    public const int Count = 6;

    /// <summary>
    /// The order in which <c>NSettlers::System::Update</c> S 00654ce0 processes the lists: Soldier, Constructor, Worker,
    /// Specialist, Carrier, NPC.
    /// </summary>
    public static ReadOnlySpan<int> UpdateOrder => new[] { Soldier, Constructor, Worker, Specialist, Carrier, Npc };
}

/// <summary>
/// What the list loop reads of a settler: its state number (<c>Settler +0x54</c>) and its per-tick update.
/// </summary>
public interface IListedSettler
{
    /// <summary>
    /// The state number; 2 = entered a building, 6 = dead: both are removed by the loop.
    /// </summary>
    int State { get; }

    /// <summary>
    /// <c>Settler::Update</c> (the class's virtual slot 7).
    /// </summary>
    void Update();
}

/// <summary>
/// The six lists of <c>NSettlers::System</c> and their per-tick loop (<c>UpdateSettlerVector</c> S 00654a10;
/// settlers-jobs.md §2.2, §3.3, §4). Each list holds its settlers in creation order (<c>push_back</c>), an erase keeps the
/// order of the rest.
/// <para>
/// For each list in <see cref="SettlerTypes.UpdateOrder"/>, front to back: state 2 → <c>onEntered</c> (the integration
/// finds the owner's nearest building and calls <c>OnSettlerEntered</c>), erase, do not advance; state 6 → erase, do not
/// advance; otherwise <c>Update</c> and advance. The element count is read <b>once</b> before the loop and lowered on every
/// erase, so a settler appended to a list during that list's loop is first updated in the next tick, while one appended to
/// a list whose loop has not started yet in this tick, or created in an earlier tick step (the <c>NVillage</c> order
/// system), is updated in this tick. A carrier of <c>SpawnCarrierWithPackage</c> (the <c>NTransport</c> step, after the
/// settlers) is first updated in the next tick.
/// </para>
/// </summary>
public sealed class SettlerLists<T> where T : class, IListedSettler
{
    readonly List<T>[] lists = Enumerable.Range(0, SettlerTypes.Count).Select(_ => new List<T>()).ToArray();

    /// <summary>
    /// The list of a settler type.
    /// </summary>
    public IReadOnlyList<T> this[int settlerType] => lists[settlerType];

    /// <summary>
    /// Appends a new settler to its type's list (the creators S 006560d0..006563a0).
    /// </summary>
    public void Add(int settlerType, T settler) => lists[settlerType].Add(settler);

    /// <summary>
    /// Removes a settler at once (<c>System::RemoveSettler</c> S 00654c20); keeps the order of the rest.
    /// </summary>
    public bool Remove(int settlerType, T settler) => lists[settlerType].Remove(settler);

    /// <summary>
    /// One tick of <c>NSettlers::System::Update</c>. <paramref name="onEntered"/> runs for a settler in state 2 before it is
    /// erased; <paramref name="onRemoved"/> for every erased settler (the destructor's unlinking).
    /// </summary>
    public void Update(Action<T>? onEntered = null, Action<T>? onRemoved = null)
    {
        foreach (int type in SettlerTypes.UpdateOrder)
        {
            var list = lists[type];
            int count = list.Count;
            int i = 0;
            while (i < count)
            {
                var s = list[i];
                int state = s.State;
                if (state == 2) onEntered?.Invoke(s);
                if (state is 2 or 6)
                {
                    list.RemoveAt(i);
                    count--;
                    onRemoved?.Invoke(s);
                    continue;
                }
                s.Update();
                i++;
            }
        }
    }
}
