using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Sadk.Analyzers;

namespace Sadk.Tests.Repository;

/// <summary>
/// The hot-path analyzer (<see cref="HotPathAnalyzer"/>, docs/development.md "Code", "Hot paths") on small sources through
/// Roslyn's analyzer driver: in a member marked <c>[HotPath]</c> and in Godot's per-frame overrides each allocating shape is
/// its rule's warning (SADK1004 to SADK1011), the shapes that allocate nothing are not, a throw path, debug code and a
/// <c>[Conditional]</c> call are left out, and a suppression without a reason is SADK1012. A line of a probe that expects
/// warnings names them in a trailing <c>//!</c> comment (<c>//!^</c> on a line of its own: the line above, for a pragma,
/// whose own comment would be its reason); every other line expects none.
/// </summary>
public sealed class HotPathAnalyzerTests
{
    static readonly ImmutableArray<MetadataReference> Platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Where(p => Path.GetFileName(p).StartsWith("System", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToImmutableArray();

    // the engine, for the real [HotPath]
    static readonly MetadataReference Engine = MetadataReference.CreateFromFile(typeof(Sadk.Engine.HotPathAttribute).Assembly.Location);

    // a stand-in for Godot's assembly: its per-frame virtuals, the name types and their conversions
    static readonly MetadataReference Godot = CSharpCompilation.Create("GodotSharp", new[] { CSharpSyntaxTree.ParseText("""
        namespace Godot;
        public sealed class StringName
        {
            public StringName() { }
            public StringName(string name) { }
            public static implicit operator StringName(string name) => new(name);
            public static implicit operator string(StringName name) => "";
        }
        public sealed class NodePath
        {
            public NodePath() { }
            public NodePath(string path) { }
            public static implicit operator NodePath(string path) => new(path);
        }
        public class InputEvent { public bool IsActionPressed(StringName action) => false; }
        public class GodotObject { }
        public class Node : GodotObject
        {
            public virtual void _Process(double delta) { }
            public virtual void _PhysicsProcess(double delta) { }
            public virtual void _Input(InputEvent e) { }
            public virtual void _UnhandledInput(InputEvent e) { }
            public virtual void _UnhandledKeyInput(InputEvent e) { }
            public virtual void _ShortcutInput(InputEvent e) { }
            public virtual void _Ready() { }
            public Node GetNode(NodePath path) => this;
            public T GetNode<T>(NodePath path) where T : class => null!;
            public Node? GetNodeOrNull(NodePath path) => null;
        }
        public class CanvasItem : Node { public virtual void _Draw() { } }
        public class Control : CanvasItem { public virtual void _GuiInput(InputEvent e) { } }
        """) }, Platform, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).ToMetadataReference();

    static readonly Regex Expected = new(@"//!(?<above>\^?)\s*(?<ids>.*)$", RegexOptions.CultureInvariant);

    // the probe's expected and reported warnings, each "line: id", in order
    static (string[] Expected, string[] Reported) Run(string source, bool godot = true)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest).WithPreprocessorSymbols("DEBUG"));
        var references = Platform.Add(Engine);
        if (godot) references = references.Add(Godot);
        var compilation = CSharpCompilation.Create("Probe", new[] { tree }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var reported = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new HotPathAnalyzer()))
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult()
            .Select(d => $"{d.Location.GetLineSpan().StartLinePosition.Line + 1}: {d.Id}");
        var expected = source.Split('\n').SelectMany((line, i) => Expected.Match(line) is { Success: true } m
            ? m.Groups["ids"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(id => $"{(m.Groups["above"].Length > 0 ? i : i + 1)}: {id}")
            : Enumerable.Empty<string>());
        static string[] Sorted(IEnumerable<string> lines) => lines.OrderBy(s => int.Parse(s[..s.IndexOf(':')])).ThenBy(s => s, StringComparer.Ordinal).ToArray();
        return (Sorted(expected), Sorted(reported));
    }

    static void Check(string source, bool godot = true)
    {
        var (expected, reported) = Run(source, godot);
        // every probe expects warnings: an empty list would mean the markers were not read
        Assert.NotEmpty(expected);
        Assert.Equal(expected, reported);
    }

    [Fact]
    public void EachAllocatingShapeIsItsRule() => Check("""
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using Godot;

        public struct Pair { public int A, B; public Pair(int a, int b) { A = a; B = b; } }
        public sealed record Row(int Count);

        public partial class Panel : Control
        {
            readonly List<int> list = new();
            readonly IReadOnlyList<int> view = new List<int>();
            readonly Dictionary<int, int> map = new();
            readonly int[] array = new int[4];
            readonly Row row = new(1);
            int count;
            string text = "";
            void Handle(int i) { }
            static void StaticHandle(int i) { }

            public override void _Process(double delta)
            {
                GetNode("Rows/Header");                          //! SADK1004
                GetNode<Node>(nameof(Panel));                    //! SADK1004
                GetNodeOrNull(text);                             //! SADK1004
                GetNode(new NodePath("Rows"));                   //! SADK1004
                StringName assigned = "assigned";                //! SADK1004
                string back = assigned;                          //! SADK1009
                var sum = list.Sum();                            //! SADK1005
                var first = list.Where(i => i > 0);              //! SADK1005
                foreach (var i in list) count += i;
                foreach (var pair in map) count += pair.Key;
                foreach (var i in array) count += i;
                foreach (var i in view) count += i;              //! SADK1010
                Action captures = () => count++;                 //! SADK1006
                Action plain = static () => { };
                Func<int, int> cached = x => x + 1;
                int local = 3;
                Func<int> closure = () => local;                 //! SADK1006
                Action<int> group = Handle;                      //! SADK1006
                Action<int> staticGroup = StaticHandle;
                Action viaLocal = Local;                         //! SADK1006
                void Local() => local++;
                Direct(1);
                void Direct(int x) => count += x;
                var made = new object();                         //! SADK1007
                var pair2 = new Pair(1, 2);
                var numbers = new int[3];                        //! SADK1007
                int[] collected = [1, 2];                        //! SADK1007
                ReadOnlySpan<int> span = [1, 2];
                Span<int> stack = stackalloc int[4];
                var copy = row with { Count = 2 };               //! SADK1007
                var anonymous = new { A = 1 };                   //! SADK1007
                object boxed = count;                            //! SADK1008
                IComparable comparable = count;                  //! SADK1008
                text = "count " + count;                         //! SADK1009
                text = "a" + text + "b";                         //! SADK1009
                text += "x";                                     //! SADK1009
                text = $"{count}";                               //! SADK1009
                text = count.ToString();                         //! SADK1009
                text = string.Format("{0}", count);              //! SADK1009 SADK1008
                text = "folded " + "constant";
                var method = typeof(Panel).GetMethod("Handle");  //! SADK1011
                var instance = Activator.CreateInstance(typeof(Panel)); //! SADK1011
                var values = Enum.GetValues(typeof(DayOfWeek));  //! SADK1011
            }
        }
        """);

    [Fact]
    public void ThrowPathsDebugCodeAndConditionalCallsAreLeftOut() => Check("""
        using System;
        using Godot;

        public partial class Panel : Control
        {
            int count;

            public override void _Process(double delta)
            {
                if (count < 0) throw new InvalidOperationException($"bad count {count}");
                if (count < -1)
                {
                    var message = "bad count " + count;
                    throw new InvalidOperationException(message);
                }
                var name = count > 0 ? "ok" : throw new ArgumentException("bad " + count);
        #if DEBUG
                var debugOnly = new object();
        #endif
                System.Diagnostics.Debug.Assert(count >= 0, "count " + count);
                var made = new object();                         //! SADK1007
            }
        }
        """);

    [Fact]
    public void GodotsPerFrameOverridesAndTheMarkAreTheRoots() => Check("""
        using System;
        using Godot;
        using Sadk.Engine;

        public partial class Panel : Control
        {
            public override void _Process(double delta) => GetNode("a");                //! SADK1004
            public override void _PhysicsProcess(double delta) => GetNode("a");         //! SADK1004
            public override void _Draw() => GetNode("a");                               //! SADK1004
            public override void _Input(InputEvent e) => e.IsActionPressed("a");        //! SADK1004
            public override void _UnhandledInput(InputEvent e) => e.IsActionPressed("a"); //! SADK1004
            public override void _UnhandledKeyInput(InputEvent e) => e.IsActionPressed("a"); //! SADK1004
            public override void _ShortcutInput(InputEvent e) => e.IsActionPressed("a"); //! SADK1004
            public override void _GuiInput(InputEvent e) => e.IsActionPressed("a");     //! SADK1004
            // not per frame
            public override void _Ready() => GetNode("a");
            // called from a hot path, but not marked: not checked
            void Helper() => GetNode("a");

            [HotPath]
            void Marked() => GetNode("a");                                              //! SADK1004

            [HotPath]
            Node? Label => GetNodeOrNull("Text");                                       //! SADK1004

            Node? Shape
            {
                [HotPath] get => GetNodeOrNull("Shape");                                //! SADK1004
            }

            [HotPath]
            void WithLambda()
            {
                Action inner = () => GetNode("a");                                      //! SADK1006 SADK1004
            }
        }

        public partial class Deeper : Panel
        {
            public override void _Process(double delta) => GetNode("b");                //! SADK1004
        }

        // a _Process that is no override of Godot's is no root
        public class NotGodot
        {
            public virtual void _Process(double delta) => Console.WriteLine("x" + delta);
        }

        public class NotGodotEither : NotGodot
        {
            public override void _Process(double delta) => Console.WriteLine("x" + delta);
        }
        """);

    [Fact]
    public void TheMarkWorksWithoutGodot() => Check("""
        using System.Collections.Generic;
        using System.Linq;
        using Sadk.Engine;

        public sealed class TickSystem
        {
            readonly List<int> values = new();

            [HotPath]
            public int Step() => values.Count(v => v > 0);                              //! SADK1005

            public int Cold() => values.Count(v => v > 0);
        }
        """, godot: false);

    [Fact]
    public void ASuppressionNeedsItsReason() => Check("""
        using System.Diagnostics.CodeAnalysis;
        using Godot;
        using Sadk.Engine;

        public partial class Panel : Control
        {
            int count;
            string text = "";

            [HotPath]
            [SuppressMessage("Sadk.HotPath", "SADK1004", Justification = "one call per opened panel")]
            void WithReason() => GetNode("a");

            [HotPath]
            [SuppressMessage("Sadk.HotPath", "SADK1004")]                               //! SADK1012
            void WithoutReason() => GetNode("a");

            [HotPath]
            [SuppressMessage("Sadk.HotPath", "SADK1004:A Godot name", Justification = " ")] //! SADK1012
            void WithBlankReason() => GetNode("a");

            [HotPath]
            void Pragmas()
            {
        #pragma warning disable SADK1009 // the count is formatted only when it changes
                text = count.ToString();
        #pragma warning restore SADK1009
        #pragma warning disable SADK1009
                //!^ SADK1012
                text = count.ToString();
        #pragma warning restore SADK1009
            }

            // another rule's suppression is not this analyzer's business
            [SuppressMessage("Performance", "CA1822")]
            void Other() { }
        }
        """);
}
