using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The script of a map, in C# (docs/remake/map-editor.md §6.2; the SDK guide, "A map's script"): a map has one class that derives
/// from this one, in the <c>.cs</c> files under its <c>script/</c>. The game makes one object of it for each match and calls its
/// <c>On…</c> methods; what the script wants later it asks for by a method's name (<see cref="After(float, Action)"/>,
/// <see cref="Every(float, Action)"/>, <see cref="When"/>, <see cref="On{T}"/>).
/// <code><![CDATA[
/// public sealed class Steinfjord : MapScript
/// {
///     [Saved] int waves;
///
///     protected override void OnStarted()
///     {
///         AddQuest("Hold the bridge", Place("bridge"));
///         After(300, SendWave);
///     }
///
///     void SendWave()
///     {
///         waves++;
///         TellAll("They are coming!", Place("bridge"));
///         if (waves < 3) After(300, SendWave);
///         else { GetQuest("Hold the bridge").Finish(); Win(0); }
///     }
/// }
/// ]]></code>
/// <para>
/// <b>What the script keeps</b> is in members marked <see cref="SavedAttribute"/>: they are saved with the match and loaded again, as
/// are the running triggers, the quests and the locks. A loaded match makes a new object, gives it what was saved and calls
/// <see cref="OnLoaded"/>; <see cref="OnStarted"/> does not run again.
/// </para>
/// <para>
/// <b>It runs in every machine of the match</b> and must do the same in each: no clock, no <c>System.Random</c>, no files, no
/// threads, nothing of the player in front of this machine. The game's compiler warns about the common mistakes.
/// </para>
/// <para>
/// <b>Players</b> are their slots, 0 to 7, as the map's start positions are numbered. A question about a slot without a player is
/// answered with nothing (0, false, an empty list), a change of one does nothing; both as the original's functions do.
/// <b>Types</b> (buildings, goods, settlers, sacrifices) are named by their keys in the game's data, <c>"woodCutter"</c>; a name that
/// is wrong says so and which one comes close.
/// </para>
/// </summary>
/// <remarks>
/// <para>
/// The original's map scripts are Lua (docs/sim/lua-runtime.md §4 in sadk-resurrected; docs/remake/lua.md §5.4 names each of their functions and its way here). This is
/// the remake's own host for the same places of the tick: the constructor where the original runs the script's top-level chunk,
/// <see cref="OnStarted"/>, <see cref="OnLoaded"/> and <see cref="OnTick"/> for <c>onStarted</c>, <c>onLoaded</c> and
/// <c>onLogicTick</c> (S 005b2220, S 005b2180, S 005b20d0).
/// </para>
/// </remarks>
[ModApi(Since = "0.3")]
public abstract partial class MapScript : IMapScript
{
    MapScriptSystem? system;

    /// <summary>
    /// A map's script is made by the game. In a constructor there is no match yet: begin in <see cref="OnStarted"/>.
    /// </summary>
    protected MapScript() { }

    // ── What the game calls ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The match begins: the players have their castles, the first tick has not run. Not called again when the match is loaded.
    /// </summary>
    protected internal virtual void OnStarted() { }

    /// <summary>
    /// The match is ready to run: after <see cref="OnStarted"/> in a new one, and after each load of a saved one, with the
    /// <c>[Saved]</c> members and the triggers as they were. For what a save does not keep: minimap symbols.
    /// </summary>
    protected internal virtual void OnLoaded() { }

    /// <summary>
    /// After every tick of the match, ten times a second at normal speed. Most scripts do without it: <see cref="Every(float, Action)"/> and
    /// <see cref="When"/> say more clearly what they wait for.
    /// </summary>
    protected internal virtual void OnTick() { }

    /// <summary>
    /// A cinematic ended (<see cref="PlayCinematic"/>): its pages were shown or skipped.
    /// </summary>
    protected internal virtual void OnCinematicDone() { }

    /// <summary>
    /// A sacrifice whose effect the map's script decides takes effect (the original's effect 1006, <c>sacrifice_execute</c>,
    /// S 005b2410): the campaign's sacrifices and those a mod defines so.
    /// </summary>
    protected internal virtual void OnSacrifice(SacrificeDef sacrifice) { }

    /// <summary>
    /// A button of the interface that names a script function was used, or the quest panel opened or closed: the original's names,
    /// <c>createQuestUi</c>, <c>destroyQuestUi</c>, <c>&lt;button&gt;_isClicked</c>, <c>&lt;button&gt;_isPressed</c>.
    /// </summary>
    protected internal virtual void OnInterface(string callback) { }

    // ── The match ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The match's world, with everything a mod's simulation code reaches through it (the SDK guide, "The supported surface").
    /// </summary>
    public World World => Script.World;

    /// <summary>
    /// The system that runs the script.
    /// </summary>
    internal MapScriptSystem Script => system ?? throw new InvalidOperationException(
        "there is no match yet in a constructor or a field's first value: begin in OnStarted");

    internal void Attach(MapScriptSystem owner) => system = owner;

    /// <summary>
    /// The ticks the match has run; 0 in <see cref="OnStarted"/>.
    /// </summary>
    public int Tick => World.Tick + 1;

    /// <summary>
    /// The match's time in seconds at normal speed; 0 in <see cref="OnStarted"/>.
    /// </summary>
    public float Seconds => Tick * TickSeconds;

    /// <summary>
    /// The game speed the match runs at, 1 for normal: the same on every machine.
    /// </summary>
    public float GameSpeed => World.Session.GameSpeed;

    // the seconds of one tick: the game config's
    float TickSeconds => (World.Config<GameConfigDef>(BaseKinds.GameConfigKey) ?? new GameConfigDef()).GameSpeed;

    int TicksOf(float seconds) => Math.Max(1, (int)MathF.Round(seconds / TickSeconds));

    /// <summary>
    /// A whole number between the two, both included, by the match's own random generator: the same on every machine.
    /// </summary>
    public int RandomNumber(int from, int to) =>
        to < from ? throw new ArgumentException($"RandomNumber({from}, {to}): the second number is smaller than the first")
                  : from + (int)World.Random.Next((uint)(to - from) + 1);

    /// <summary>
    /// True in <paramref name="percent"/> of a hundred cases.
    /// </summary>
    public bool Chance(int percent) => RandomNumber(1, 100) <= percent;

    /// <summary>
    /// Writes a line to the game's log, for the script's author.
    /// </summary>
    public void Log(string text) => Script.Log(text);

    // ── Names ───────────────────────────────────────────────────────────────────────────────────────────────────────

    T? System<T>() where T : SimSystem => World.TryGetSystem<T>(out var s) ? s : null;

    /// <summary>
    /// The entry of a kind by its key; a name the data does not have is the script's mistake, said with the nearest one it has.
    /// </summary>
    Sadk.Engine.Registry.RegistryEntry Entry(string kind, string what, string key)
    {
        var registry = World.Registry ?? throw new InvalidOperationException("the match has no data");
        if (registry.TryGet(kind, key, out var entry)) return entry;
        throw new ArgumentException($"there is no {what} \"{key}\"{Nearest(key, registry.Entries(kind).Select(e => e.Key))}");
    }

    internal Sadk.Engine.Registry.RegistryEntry BuildingEntry(string key) => Entry(BaseKinds.Building, "building", key);

    internal Sadk.Engine.Registry.RegistryEntry GoodEntry(string key) => Entry(BaseKinds.Good, "good", key);

    /// <summary>
    /// ", did you mean …" for the name nearest to a wrong one, empty when none comes close.
    /// </summary>
    internal static string Nearest(string wrong, IEnumerable<string> names)
    {
        var best = names.Select(n => (Name: n, Steps: Steps(wrong.ToLowerInvariant(), n.ToLowerInvariant())))
            .OrderBy(n => n.Steps).ThenBy(n => n.Name, StringComparer.Ordinal).FirstOrDefault();
        return best.Name is not null && best.Steps <= Math.Max(2, wrong.Length / 3) ? $", did you mean \"{best.Name}\"?" : "";

        // the letters to change, add or take away from one to the other
        static int Steps(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int corner = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int above = row[j];
                    row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                    corner = above;
                }
            }
            return row[b.Length];
        }
    }
}
