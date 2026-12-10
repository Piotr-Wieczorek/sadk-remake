namespace Sadk.Session;

/// <summary>
/// The lockstep build: which code this game runs in lockstep. <see cref="Id"/> is a SHA-256 over the sources of every
/// assembly that runs in lockstep or on the wire (the engine, the original's readers, the Lua host, the transport, the
/// session and the base game's simulation), stamped at build by <c>LockstepBuild.targets</c>.
/// <para>
/// Two games join only when their ids are equal (<see cref="Net.NetSession.ContentHash(Engine.Simulation.MatchIdentity)"/>):
/// the version (<c>SadkVersion</c>) names a release, but two builds of one version may compute different results, and
/// a match between them would fall out of sync. The id depends on the sources alone, so the same sources give the same id
/// on Windows and on Linux, with or without git, and a change outside these assemblies (the renderer, the UI) keeps
/// it. It is not recorded in saves, replays or the match identity: a save stays loadable by a later build.
/// </para>
/// </summary>
public static partial class LockstepBuild
{
    /// <summary>
    /// The id: 64 lower-case hex digits.
    /// </summary>
    public static string Id => Hash;

    /// <summary>
    /// The id's first 12 digits, for logs and messages.
    /// </summary>
    public static string Short => Hash[..12];
}
