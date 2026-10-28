namespace Sadk.Audit;

/// <summary>
/// The audit's categories: each a way the base game does something a mod could not.
/// </summary>
public enum Category
{
    /// <summary>
    /// Code in one system calls a non-public member declared in another system: an operation the game needs between its
    /// parts, so a mod needs it too.
    /// </summary>
    CrossSystemCall = 1,

    /// <summary>
    /// A switch, an if/else-if chain or a comparison over a data identity (a content enum, a key, an id, a content type):
    /// a mod's new kind falls through it.
    /// </summary>
    ClosedDispatch = 2,

    /// <summary>
    /// Sealed UI or behaviour classes, static rule classes other systems call, private decisions ported from the original.
    /// </summary>
    ExtensionPoint = 3,

    /// <summary>
    /// Entity state with a non-public setter, non-public fields and constructors of entities.
    /// </summary>
    EntityState = 4,

    /// <summary>
    /// Numeric literals and fixed-size arrays in game logic.
    /// </summary>
    FixedLimit = 5,

    /// <summary>
    /// Public members the repository's mods use that carry no <c>[ModApi]</c>.
    /// </summary>
    UnmarkedSurface = 6,

    /// <summary>
    /// The simulation's events, where they are emitted and who handles them.
    /// </summary>
    Events = 7,
}

/// <summary>
/// One finding.
/// </summary>
/// <param name="Category">its category</param>
/// <param name="Rule">the rule that found it, for filtering heuristics (e.g. <c>limit</c>, <c>value</c>, <c>sealed-ui</c>)</param>
/// <param name="Area">the system or area of the place (<c>Simulation/Navy</c>, <c>Client/Hud</c>, the mod's name)</param>
/// <param name="File">the file, relative to the repository</param>
/// <param name="Line">the line (1-based)</param>
/// <param name="Container">the type and member that hold the place</param>
/// <param name="Subject">what the finding is about, its grouping key (the callee member, the enum, the class, the event)</param>
/// <param name="SubjectArea">the subject's own system or area, where it has one</param>
/// <param name="Reason">a short reason</param>
/// <param name="Need">what a mod would need</param>
public sealed record Finding(
    Category Category,
    string Rule,
    string Area,
    string File,
    int Line,
    string Container,
    string Subject,
    string SubjectArea,
    string Reason,
    string Need);
