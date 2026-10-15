namespace Sadk.Formats.Lua;

/// Lua 5.0.2's recursive-descent parser (`lparser.c`) over the code tokens, without code generation. It accepts
/// exactly the 5.0 grammar, so a file the original could not compile fails here too, and it records the rewrites that
/// need the grammar (docs/remake/lua.md §3.2): the generic `for` over one non-call expression, `^`, the `arg` table of
/// vararg functions, and the leading `;` that 5.0's table constructor tolerates.
///
/// Differences from 5.2 that it enforces as errors: no `%`, `#` or `...` as an expression (each reported and then
/// parsed as 5.2 would, to find further errors); `return` and `break` only as the last statement of a block; a
/// call whose `(` starts a new line ("ambiguous syntax"); more than 200 nested blocks or sub-expressions
/// (`LUA_MAXPARSERLEVEL`, which also keeps this parser's recursion bounded). The other compile-time limits of 5.0
/// (200 locals, 32 upvalues, 100 parameters per function, the register and constant limits) are not checked.
internal sealed class Lua50Parser
{
    const int UnaryPriority = 8;
    const int MaxParserLevel = 200;

    readonly List<LuaToken> t;
    readonly string chunk;
    readonly SourceEdits edits;
    readonly List<LuaError> errors = new();
    readonly List<FuncState> funcs = new();
    int pos;
    int furthest;
    int lastLine = 1;
    int nestLevel;

    sealed class FuncState
    {
        public bool Vararg;
        public bool UsesArg;
        public int Loops;
    }

    readonly record struct Expr(int First, int Last, bool IsCall, bool IsVar);

    sealed class SyntaxError(LuaError error) : Exception(error.ToString())
    {
        public LuaError Error { get; } = error;
    }

    /// `code`: the tokens without comments, ending with `Eof`.
    public Lua50Parser(List<LuaToken> code, string chunkName, SourceEdits edits)
    {
        t = code;
        chunk = chunkName;
        this.edits = edits;
    }

    /// Parses the chunk; returns the compile errors (empty when 5.0 would compile it).
    public List<LuaError> Parse()
    {
        funcs.Add(new FuncState());
        try
        {
            Chunk();
            if (Cur.Kind != LuaTokenKind.Eof) throw Fatal("'<eof>' expected");
        }
        catch (SyntaxError e)
        {
            errors.Add(e.Error);
        }
        return errors;
    }

    // ---- token access, modelled on 5.0's `next`/`lookahead`, `linenumber` and `lastline` ----

    LuaToken Cur => t[pos];

    /// 5.0's `ls->linenumber`: the line where the lexer stands, after the furthest token it has read.
    int LineNumber => t[furthest].EndLine;

    void Next()
    {
        lastLine = LineNumber;
        if (pos < t.Count - 1) pos++;
        if (pos > furthest) furthest = pos;
    }

    LuaToken Lookahead()
    {
        if (furthest < pos + 1) furthest = pos + 1;
        return t[pos + 1];
    }

    int LastConsumed => pos - 1;

    static string Near(LuaToken tok) => tok.Kind == LuaTokenKind.Eof ? "<eof>" : tok.Text;

    SyntaxError Fatal(string message) => new(new LuaError(chunk, LineNumber, $"{message} near '{Near(Cur)}'"));

    void Recoverable(string message) => errors.Add(new LuaError(chunk, LineNumber, $"{message} near '{Near(Cur)}'"));

    bool TestNext(string text)
    {
        if (!Cur.Is(text)) return false;
        Next();
        return true;
    }

    void CheckNext(string text)
    {
        if (!Cur.Is(text)) throw Fatal($"'{text}' expected");
        Next();
    }

    void CheckMatch(string what, string who, int line)
    {
        if (TestNext(what)) return;
        throw Fatal(line == LineNumber ? $"'{what}' expected" : $"'{what}' expected (to close '{who}' at line {line})");
    }

    LuaToken CheckName()
    {
        if (Cur.Kind != LuaTokenKind.Name) throw Fatal("<name> expected");
        var tok = Cur;
        Next();
        return tok;
    }

    static bool BlockFollow(LuaToken tok) =>
        tok.Kind == LuaTokenKind.Eof || tok.Is("else") || tok.Is("elseif") || tok.Is("end") || tok.Is("until");

    FuncState Fs => funcs[^1];

    /// A name read as a variable. `arg` there means the `arg` local of the nearest enclosing vararg function (5.0's
    /// lexical scoping makes it an upvalue in functions between); a local that shadows it is not tracked, the
    /// prologue is then merely unused, as 5.0's own `arg` would be.
    void SingleVar(LuaToken name)
    {
        if (name.Text != "arg") return;
        for (int k = funcs.Count - 1; k >= 0; k--)
            if (funcs[k].Vararg)
            {
                funcs[k].UsesArg = true;
                return;
            }
    }

    // ---- statements ----

    /// 5.0's `enterlevel` in `chunk` and `subexpr`; an error ends the parse, so there is no unwinding to balance.
    void EnterLevel()
    {
        if (++nestLevel > MaxParserLevel) throw Fatal("too many syntax levels");
    }

    void Chunk()
    {
        EnterLevel();
        bool last = false;
        while (!last && !BlockFollow(Cur))
        {
            last = Statement();
            TestNext(";");
        }
        nestLevel--;
    }

    void Block() => Chunk();

    void LoopBlock()
    {
        Fs.Loops++;
        Block();
        Fs.Loops--;
    }

    /// Returns true for `return` and `break`, which must end their block.
    bool Statement()
    {
        int line = LineNumber;
        var tok = Cur;
        if (tok.Kind == LuaTokenKind.Keyword)
            switch (tok.Text)
            {
                case "if": IfStat(line); return false;
                case "while": WhileStat(line); return false;
                case "do":
                    Next();
                    Block();
                    CheckMatch("end", "do", line);
                    return false;
                case "for": ForStat(line); return false;
                case "repeat": RepeatStat(line); return false;
                case "function": FuncStat(line); return false;
                case "local":
                {
                    int first = pos;
                    Next();
                    if (TestNext("function"))
                    {
                        CheckName();
                        Body(first, LineNumber);
                    }
                    else
                    {
                        do CheckName(); while (TestNext(","));
                        if (TestNext("=")) ExpList1();
                    }
                    return false;
                }
                case "return":
                    Next();
                    if (!BlockFollow(Cur) && !Cur.Is(";")) ExpList1();
                    return true;
                case "break":
                    Next();
                    if (Fs.Loops == 0) throw Fatal("no loop to break");
                    return true;
            }
        ExprStat();
        return false;
    }

    void IfStat(int line)
    {
        TestThenBlock();
        while (Cur.Is("elseif")) TestThenBlock();
        if (TestNext("else")) Block();
        CheckMatch("end", "if", line);
    }

    void TestThenBlock()
    {
        Next();
        Expression();
        CheckNext("then");
        Block();
    }

    void WhileStat(int line)
    {
        Next();
        Expression();
        CheckNext("do");
        LoopBlock();
        CheckMatch("end", "while", line);
    }

    void RepeatStat(int line)
    {
        Next();
        LoopBlock();
        CheckMatch("until", "repeat", line);
        Expression();
    }

    /// The generic `for` over a single expression that is not a call: 5.0's `OP_TFORPREP` replaces a table there by
    /// the global `next` and the table at run time; MoonSharp 2.0 calls it ("attempt to call a table value"). A
    /// single non-call expression is taken to be a table and gets `next, ` in front; a call keeps its results (it
    /// may return an iterator triple), as does a list of two or more expressions.
    void ForStat(int line)
    {
        int forTok = pos;
        Next();
        CheckName();
        if (Cur.Is("="))
        {
            Next();
            Expression();
            CheckNext(",");
            Expression();
            if (TestNext(",")) Expression();
            CheckNext("do");
            LoopBlock();
        }
        else if (Cur.Is(",") || Cur.Is("in"))
        {
            while (TestNext(",")) CheckName();
            CheckNext("in");
            var (count, first, _) = ExpList1();
            if (count == 1 && !first.IsCall)
            {
                var head = t[forTok];
                var end = Cur.Is("do") ? Cur : t[first.Last];
                edits.Begin(LuaRewriteKind.ForInTable, head.Line, head.Start, end.End)
                    .InsertBefore(t[first.First].Start, "next, ");
            }
            CheckNext("do");
            LoopBlock();
        }
        else throw Fatal("'=' or 'in' expected");
        CheckMatch("end", "for", line);
    }

    void FuncStat(int line)
    {
        int first = pos;
        Next();
        SingleVar(CheckName());
        while (TestNext(".")) CheckName();
        if (TestNext(":")) CheckName();
        Body(first, line);
    }

    /// `body`: parameters, block, `end`. A vararg function whose body (or a nested non-vararg function) reads `arg`
    /// gets 5.0's `arg` table built on its first line, right after the `)`.
    void Body(int first, int line)
    {
        var fs = new FuncState();
        CheckNext("(");
        if (!Cur.Is(")"))
            do
            {
                if (Cur.Is("..."))
                {
                    fs.Vararg = true;
                    Next();
                }
                else if (Cur.Kind == LuaTokenKind.Name) Next();
                else throw Fatal("<name> or '...' expected");
            } while (!fs.Vararg && TestNext(","));
        var close = Cur;
        CheckNext(")");
        funcs.Add(fs);
        Chunk();
        CheckMatch("end", "function", line);
        funcs.RemoveAt(funcs.Count - 1);
        if (fs.Vararg && fs.UsesArg)
        {
            var head = t[first];
            edits.Begin(LuaRewriteKind.VarargArg, close.Line, head.Start, close.End).InsertAfter(close.End, Lua50Converter.ArgPrologue);
        }
    }

    void ExprStat()
    {
        var e = PrimaryExp();
        if (!e.IsCall) Assignment(e);
    }

    void Assignment(Expr target)
    {
        if (!target.IsVar) throw Fatal("syntax error");
        if (TestNext(",")) Assignment(PrimaryExp());
        else
        {
            CheckNext("=");
            ExpList1();
        }
    }

    // ---- expressions ----

    (int Count, Expr First, Expr Last) ExpList1()
    {
        var first = Expression();
        var last = first;
        int n = 1;
        while (TestNext(","))
        {
            last = Expression();
            n++;
        }
        return (n, first, last);
    }

    Expr Expression() => SubExpr(0).Value;

    /// 5.0's binary priorities {left, right} (`priority[]`); `%` is not a 5.0 operator and is parsed with 5.2's
    /// priority only to go on after reporting it.
    static (int Left, int Right)? BinaryPriority(LuaToken tok)
    {
        if (tok.Kind is not (LuaTokenKind.Symbol or LuaTokenKind.Keyword)) return null;
        return tok.Text switch
        {
            "+" or "-" => (6, 6),
            "*" or "/" or "%" => (7, 7),
            "^" => (10, 9),
            ".." => (5, 4),
            "==" or "~=" or "<" or "<=" or ">" or ">=" => (3, 3),
            "and" => (2, 2),
            "or" => (1, 1),
            _ => null,
        };
    }

    /// `subexpr`. `a ^ b` becomes `__pow(a, b)`, the global 5.0's VM calls for `^` (`luaV_arith`, `TM_POW`): the
    /// left operand is everything this level read before the operator, the right one what the call with the right
    /// priority 9 read, which gives right associativity and makes `-a ^ b` the negation of the call.
    (Expr Value, (int Left, int Right)? Untreated) SubExpr(int limit)
    {
        EnterLevel();
        int start = pos;
        Expr v;
        if (Cur.Is("not") || Cur.Is("-") || Cur.Is("#"))
        {
            if (Cur.Is("#")) Recoverable("unexpected symbol (no length operator '#' in Lua 5.0)");
            Next();
            SubExpr(UnaryPriority);
            v = new Expr(start, LastConsumed, false, false);
        }
        else v = SimpleExp();
        var op = BinaryPriority(Cur);
        while (op is { } o && o.Left > limit)
        {
            var opTok = Cur;
            if (opTok.Is("%")) Recoverable("unexpected symbol (no modulo operator '%' in Lua 5.0)");
            Next();
            var (right, nextOp) = SubExpr(o.Right);
            if (opTok.Is("^"))
            {
                var a = t[v.First];
                var b = t[right.Last];
                edits.Begin(LuaRewriteKind.Power, opTok.Line, a.Start, b.End)
                    .InsertBefore(a.Start, "__pow(")
                    .Replace(opTok, ",")
                    .InsertAfter(b.End, ")");
            }
            v = new Expr(v.First, right.Last, false, false);
            op = nextOp;
        }
        nestLevel--;
        return (v, op);
    }

    Expr SimpleExp()
    {
        int start = pos;
        var c = Cur;
        if (c.Kind is LuaTokenKind.Number or LuaTokenKind.String or LuaTokenKind.LongString
            || c.Is("nil") || c.Is("true") || c.Is("false"))
        {
            Next();
            return new Expr(start, start, false, false);
        }
        if (c.Is("{"))
        {
            Constructor();
            return new Expr(start, LastConsumed, false, false);
        }
        if (c.Is("function"))
        {
            Next();
            Body(start, LineNumber);
            return new Expr(start, LastConsumed, false, false);
        }
        if (c.Is("..."))
        {
            Recoverable("unexpected symbol ('...' is not an expression in Lua 5.0; use 'arg')");
            Next();
            return new Expr(start, start, false, false);
        }
        return PrimaryExp();
    }

    Expr PrimaryExp()
    {
        int start = pos;
        bool isCall = false, isVar;
        if (Cur.Is("("))
        {
            int line = LineNumber;
            Next();
            Expression();
            CheckMatch(")", "(", line);
            isVar = false;
        }
        else if (Cur.Kind == LuaTokenKind.Name)
        {
            SingleVar(Cur);
            Next();
            isVar = true;
        }
        else throw Fatal("unexpected symbol");
        for (;;)
        {
            if (TestNext("."))
            {
                CheckName();
                (isVar, isCall) = (true, false);
            }
            else if (TestNext("["))
            {
                Expression();
                CheckNext("]");
                (isVar, isCall) = (true, false);
            }
            else if (TestNext(":"))
            {
                CheckName();
                FuncArgs();
                (isVar, isCall) = (false, true);
            }
            else if (Cur.Is("(") || Cur.Is("{") || Cur.IsStringLiteral)
            {
                FuncArgs();
                (isVar, isCall) = (false, true);
            }
            else return new Expr(start, LastConsumed, isCall, isVar);
        }
    }

    void FuncArgs()
    {
        int line = LineNumber;
        if (Cur.Is("("))
        {
            if (line != lastLine) Recoverable("ambiguous syntax (function call x new statement)");
            Next();
            if (!Cur.Is(")")) ExpList1();
            CheckMatch(")", "(", line);
        }
        else if (Cur.Is("{")) Constructor();
        else if (Cur.IsStringLiteral) Next();
        else throw Fatal("function arguments expected");
    }

    /// `constructor`. 5.0 skips one `;` before every field "for compatibility" (`{;}`, `{1,;2}`), which 5.2 rejects:
    /// that `;` becomes a space.
    void Constructor()
    {
        int line = LineNumber;
        CheckNext("{");
        do
        {
            if (Cur.Is(";"))
            {
                edits.Begin(LuaRewriteKind.ConstructorSemicolon, Cur.Line, Cur.Start, Cur.End).Replace(Cur, " ");
                Next();
            }
            if (Cur.Is("}")) break;
            if (Cur.Kind == LuaTokenKind.Name)
            {
                if (Lookahead().Is("=")) RecField();
                else Expression();
            }
            else if (Cur.Is("[")) RecField();
            else Expression();
        } while (TestNext(",") || TestNext(";"));
        CheckMatch("}", "{", line);
    }

    void RecField()
    {
        if (Cur.Kind == LuaTokenKind.Name) Next();
        else
        {
            Next();
            Expression();
            CheckNext("]");
        }
        CheckNext("=");
        Expression();
    }
}
