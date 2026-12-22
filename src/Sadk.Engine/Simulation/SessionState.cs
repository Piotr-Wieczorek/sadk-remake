namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation may read of the session values of a world.
/// </summary>
[ModApi(Since = "0.3")]
[ReadModel.Streamed(typeof(SpeedChanged), typeof(NetTickLengthChanged))]
public interface ISessionView
{
    /// <summary>
    /// The game speed, 1 at the start of a match: logic ticks per 0.1 s of real time, and the factor of the net tick.
    /// </summary>
    int GameSpeed { get; }

    /// <summary>
    /// Base logic ticks per net tick.
    /// </summary>
    int NetTickLength { get; }

    /// <summary>
    /// Logic ticks per net tick: <c>NetTickLength × GameSpeed</c> (the original's <c>S</c>, manager +0x34).
    /// </summary>
    int TicksPerNetTick { get; }
}

/// <summary>
/// The values of the lockstep session that are simulation state (logic-core.md §3.1, §3.2): the game speed and the net
/// tick length. In the original they live in the network manager (+0x3c, +0x38) and the user profile; here they live
/// in the world, because only commands change them, at the same tick on every machine, and the tick driver derives the
/// number of logic ticks per net tick from them. Changing either emits its event.
/// </summary>
public sealed class SessionState : ISessionView
{
    readonly World world;

    internal SessionState(World world, MatchSetup setup)
    {
        this.world = world;
        NetTickLength = setup.NetTickLength;
    }

    /// <summary>
    /// The game speed: 1 at every match start (the network manager's reset S 0040a810, the game screen's
    /// <c>SetupHud</c> S 005ed700), set by the speed command (game-commands.md §3.4 <c>0x20023</c>).
    /// </summary>
    public int GameSpeed { get; private set; } = 1;

    public int NetTickLength { get; private set; }

    public int TicksPerNetTick => NetTickLength * GameSpeed;

    /// <summary>
    /// Sets the speed and emits <see cref="SpeedChanged"/>; below 1 is refused, since a net tick needs at least one logic
    /// tick (the original's receiver has no range check, game-commands.md §3.4).
    /// </summary>
    public void SetGameSpeed(int speed)
    {
        if (speed < 1) throw new ArgumentOutOfRangeException(nameof(speed), speed, "a game speed below 1");
        GameSpeed = speed;
        world.Emit(new SpeedChanged(speed));
    }

    /// <summary>
    /// Sets the net tick length and emits <see cref="NetTickLengthChanged"/>; below 1 is refused.
    /// </summary>
    public void SetNetTickLength(int length)
    {
        if (length < 1) throw new ArgumentOutOfRangeException(nameof(length), length, "a net tick length below 1");
        NetTickLength = length;
        world.Emit(new NetTickLengthChanged(length));
    }

    internal void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(GameSpeed);
        w.Int32(NetTickLength);
    }
}
