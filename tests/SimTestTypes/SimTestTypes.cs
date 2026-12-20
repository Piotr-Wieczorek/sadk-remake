using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// Notes its value and the tick and sender it ran with in the recorder's journal.
/// </summary>
[GameCommand("test.note")]
public sealed record Note(int Value) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Value >= 0 ? CommandResult.Ok : CommandResult.Refused("negative");

    public void Execute(CommandContext ctx)
    {
        ctx.World.System<Recorder>().Journal.Add($"note {Value} at {ctx.Tick} from {ctx.Sender}");
        ctx.Emit(new Noted(Value));
    }
}

public sealed record Noted(int Value) : SimEvent;

/// <summary>
/// Journals every update; draws one random number per tick; hashes the journal's length and the sum of the notes.
/// </summary>
[SimSystem("test.recorder", After = "core.game.mapscript")]
public sealed class Recorder : SimSystem
{
    public List<string> Journal { get; } = new();
    public uint LastDraw { get; private set; }

    public override void Update()
    {
        LastDraw = World.Random.Next(1000);
        Journal.Add($"update {World.Tick}");
    }

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Journal.Count);
        foreach (var line in Journal) w.String(line);
    }
}

public enum Colour : byte { Red = 1, Blue = 2 }

public readonly record struct Cell(int X, int Y);

/// <summary>
/// Every field type of the binary form once.
/// </summary>
[GameCommand("test.wide")]
public sealed record Wide(bool B, sbyte I8, byte U8, short I16, ushort U16, int I32, uint U32, long I64, ulong U64, float F32, double F64,
                          string? S, byte[] Bytes, Colour Colour, Cell At, int? Maybe, Cell[] Path, IReadOnlyList<string> Tags) : IGameCommand
{
    public void Execute(CommandContext ctx) { }
}

/// <summary>
/// Version 2 of a command that gained a field with a default at its end.
/// </summary>
[GameCommand("test.later", Version = 2)]
public sealed record Later(int First, int Second = 7) : IGameCommand
{
    public void Execute(CommandContext ctx) { }
}

// records with original ids and fields of every kind (CommandCodecTests: an original id takes any fields)
[GameCommand("x.attack", Original = 0x2000D)]
public sealed record Attack(ulong Target, float Fraction) : IGameCommand { public void Execute(CommandContext ctx) { } }

[GameCommand("x.place", Original = 0x20002)]
public sealed record Place(int Type, Cell At) : IGameCommand { public void Execute(CommandContext ctx) { } }

[GameCommand("x.rename", Original = 0x20030)]
public sealed record Rename(string Name) : IGameCommand { public void Execute(CommandContext ctx) { } }

[GameCommand("x.wrongorder", Original = 0x20031)]
public sealed record WrongOrder(int A, ulong Id) : IGameCommand { public void Execute(CommandContext ctx) { } }

// systems and commands whose order and ids the catalog checks (SimulationCatalogTests)
[SimSystem("a.first")] public sealed class First : SimSystem { }
[SimSystem("a.second", After = "a.first")] public sealed class Second : SimSystem { }
[SimSystem("a.third", After = "a.second")] public sealed class Third : SimSystem { }
[SimSystem("b.between", After = "a.first", Before = "a.second")] public sealed class Between : SimSystem { }
[SimSystem("b.open", After = "a.first")] public sealed class Open : SimSystem { }
[SimSystem("b.beforethird", Before = "a.third")] public sealed class BeforeThird : SimSystem { }
[SimSystem("b.anywhere")] public sealed class Anywhere : SimSystem { }
[SimSystem("b.early", After = "c.late")] public sealed class Early : SimSystem { }
[SimSystem("c.alsoopen", After = "a.first")] public sealed class AlsoOpen : SimSystem { }
[SimSystem("c.late")] public sealed class Late : SimSystem { }
[SimSystem("b.circle", After = "a.third", Before = "a.first")] public sealed class Circle : SimSystem { }
[SimSystem("b.nowhere", After = "a.missing")] public sealed class Nowhere : SimSystem { }
[SimSystem("a.foreign")] public sealed class Foreign : SimSystem { }
[GameCommand("b.twice")] public sealed record Once(int A) : IGameCommand { public void Execute(CommandContext ctx) { } }
[GameCommand("b.twice")] public sealed record Twice(int A) : IGameCommand { public void Execute(CommandContext ctx) { } }
[GameCommand("b.speed", Original = 0x20023)] public sealed record MySpeed(int A) : IGameCommand { public void Execute(CommandContext ctx) { } }
[GameCommand("b.object")] public sealed record Loose(object Anything) : IGameCommand { public void Execute(CommandContext ctx) { } }
[GameCommand("b.plain")] public sealed record NoCommand(int A);
