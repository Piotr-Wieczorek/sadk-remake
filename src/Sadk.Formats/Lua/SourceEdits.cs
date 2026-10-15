using System.Text;

namespace Sadk.Formats.Lua;

/// <summary>
/// Token-level edits of a source text and the rewrites they belong to. Every edit keeps the number of line feeds
/// (an insertion holds none, a replacement as many as the text it replaces), so every token stays on its line and
/// error reports map 1:1 (docs/remake/lua.md §3.2).
/// <para>
/// Several insertions at one offset: those that close something (attached to the token before: <c>)</c>, the <c>arg</c>
/// prologue, a separating space) come first in creation order; those that open something (attached to the token
/// after: <c>__pow(</c>, <c>next, </c>) follow in reverse creation order, so the construct parsed last, which is the outer
/// one, opens first; a replacement starting there comes last.
/// </para>
/// </summary>
internal sealed class SourceEdits(string source)
{
    internal enum EditKind { Closer, Opener, Replace }

    internal sealed class Edit(int start, int end, string text, EditKind kind, int seq)
    {
        public int Start { get; } = start;
        public int End { get; } = end;
        public string Text { get; } = text;
        public EditKind Kind { get; } = kind;
        public int Seq { get; } = seq;
        public int OutStart { get; set; }
        public int OutEnd { get; set; }
    }

    internal sealed class Pending(LuaRewriteKind kind, int line, int start, int end)
    {
        public LuaRewriteKind Kind { get; } = kind;
        public int Line { get; } = line;
        public int Start { get; } = start;
        public int End { get; } = end;
        public List<Edit> Edits { get; } = new();
    }

    readonly List<Edit> edits = new();
    readonly List<Pending> rewrites = new();

    public string Source => source;

    /// <summary>
    /// Starts a rewrite of the source span [start, end); the edits added through it are its own.
    /// </summary>
    public RewriteBuilder Begin(LuaRewriteKind kind, int line, int start, int end)
    {
        var p = new Pending(kind, line, start, end);
        rewrites.Add(p);
        return new RewriteBuilder(this, p);
    }

    internal readonly struct RewriteBuilder
    {
        readonly SourceEdits owner;
        readonly Pending pending;

        internal RewriteBuilder(SourceEdits owner, Pending pending)
        {
            this.owner = owner;
            this.pending = pending;
        }

        public RewriteBuilder Replace(int start, int end, string text) => Add(start, end, text, EditKind.Replace);
        public RewriteBuilder Replace(LuaToken t, string text) => Add(t.Start, t.End, text, EditKind.Replace);
        public RewriteBuilder InsertAfter(int at, string text) => Add(at, at, text, EditKind.Closer);
        public RewriteBuilder InsertBefore(int at, string text) => Add(at, at, text, EditKind.Opener);

        RewriteBuilder Add(int start, int end, string text, EditKind kind)
        {
            var source = owner.Source;
            int before = 0;
            for (int i = start; i < end; i++) if (source[i] == '\n') before++;
            if (before != text.Count(c => c == '\n'))
                throw new InvalidOperationException($"edit at {start} would change the line count: {text}");
            var e = new Edit(start, end, text, kind, owner.edits.Count);
            owner.edits.Add(e);
            pending.Edits.Add(e);
            return this;
        }
    }

    /// <summary>
    /// The edited text, and every rewrite with its source text and its edited text.
    /// </summary>
    public string Apply(out List<LuaRewrite> applied)
    {
        var order = edits.OrderBy(e => e.Start)
            .ThenBy(e => (int)e.Kind)
            .ThenBy(e => e.Kind == EditKind.Opener ? -e.Seq : e.Seq)
            .ToList();
        int len = source.Length;
        var beforeInserts = new int[len + 1];
        var afterInserts = new int[len + 1];
        var o = new StringBuilder(len + 64 * order.Count);
        int p = 0, k = 0;
        for (;;)
        {
            beforeInserts[p] = o.Length;
            while (k < order.Count && order[k].Start == p && order[k].Kind != EditKind.Replace)
            {
                var e = order[k++];
                e.OutStart = o.Length;
                o.Append(e.Text);
                e.OutEnd = o.Length;
            }
            afterInserts[p] = o.Length;
            if (k < order.Count && order[k].Start == p)
            {
                var e = order[k++];
                e.OutStart = o.Length;
                o.Append(e.Text);
                e.OutEnd = o.Length;
                for (int q = p + 1; q < e.End; q++) beforeInserts[q] = afterInserts[q] = e.OutStart;
                if (k < order.Count && order[k].Start < e.End)
                    throw new InvalidOperationException($"overlapping edits at {order[k].Start}");
                p = e.End;
                continue;
            }
            if (p == len) break;
            if (k < order.Count && order[k].Start < p) throw new InvalidOperationException($"edit at {order[k].Start} skipped");
            o.Append(source[p]);
            p++;
        }
        var output = o.ToString();
        applied = rewrites
            .OrderBy(r => r.Start).ThenBy(r => r.Kind)
            .Select(r =>
            {
                int a = Math.Min(afterInserts[r.Start], r.Edits.Min(e => e.OutStart));
                int b = Math.Max(beforeInserts[r.End], r.Edits.Max(e => e.OutEnd));
                return new LuaRewrite(r.Kind, r.Line, source[r.Start..r.End], output[a..b]);
            })
            .ToList();
        return output;
    }
}
