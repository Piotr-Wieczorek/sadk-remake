namespace Sadk.Formats.Lua;

/// <summary>
/// Lua 5.0.2's recursive-descent parser (<c>lparser.c</c>) over the code tokens, without code generation. It accepts
/// exactly the 5.0 grammar, so a file the original could not compile fails here too, and it records the rewrites that
/// need the grammar (docs/remake/lua.md §3.2): the generic <c>for</c> over one non-call expression, <c>^</c>, the <c>arg</c> table of
/// vararg functions, and the leading <c>;</c> that 5.0's table constructor tolerates.
/// <para>
/// Differences from 5.2 that it enforces as errors: no <c>%</c>, <c>#</c> or <c>...</c> as an expression (each reported and then
/// parsed as 5.2 would, to find further errors); <c>return</c> and <c>break</c> only as the last statement of a block; a
/// call whose <c>(</c> starts a new line ("ambiguous syntax"); more than 200 nested blocks or sub-expressions
/// (<c>LUA_MAXPARSERLEVEL</c>, which also keeps this parser's recursion bounded). The other compile-time limits of 5.0
/// (200 locals, 32 upvalues, 100 parameters per function, the register and constant limits) are not checked.
/// </para>
/// </summary>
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

    /// <summary>
    /// <c>code</c>: the tokens without comments, ending with <c>Eof</c>.
    /// </summary>
    public Lua50Parser(List<LuaToken> code, string chunkName, SourceEdits edits)
    {
        t = code;
        chunk = chunkName;
        this.edits = edits;
    }

    /// <summary>
    /// Parses the chunk; returns the compile errors (empty when 5.0 would compile it).
    /// </summary>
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

    /// <summary>
    /// 5.0's <c>ls-&gt;linenumber</c>: the line where the lexer stands, after the furthest token it has read.
    /// </summary>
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

    /// <summary>
    /// A name read as a variable. <c>arg</c> there means the <c>arg</c> local of the nearest enclosing vararg function (5.0's
    /// lexical scoping makes it an upvalue in functions between); a local that shadows it is not tracked, the
    /// prologue is then merely unused, as 5.0's own <c>arg</c> would be.
    /// </summary>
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

    /// <summary>
    /// 5.0's <c>enterlevel</c> in <c>chunk</c> and <c>subexpr</c>; an error ends the parse, so there is no unwinding to balance.
    /// </summary>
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

    /// <summary>
    /// Returns true for <c>return</c> and <c>break</c>, which must end their block.
    /// </summary>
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

    /// <summary>
    /// The generic <c>for</c> over a single expression that is not a call: 5.0's <c>OP_TFORPREP</c> replaces a table there by
    /// the global <c>next</c> and the table at run time; MoonSharp 2.0 calls it ("attempt to call a table value"). A
    /// single non-call expression is taken to be a table and gets <c>next, </c> in front; a call keeps its results (it
    /// may return an iterator triple), as does a list of two or more expressions.
    /// </summary>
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

    /// <summary>
    /// <c>body</c>: parameters, block, <c>end</c>. A vararg function whose body (or a nested non-vararg function) reads <c>arg</c>
    /// gets 5.0's <c>arg</c> table built on its first line, right after the <c>)</c>.
    /// </summary>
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

    /// <summary>
    /// 5.0's binary priorities {left, right} (<c>priority[]</c>); <c>%</c> is not a 5.0 operator and is parsed with 5.2's
    /// priority only to go on after reporting it.
    /// </summary>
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

    /// <summary>
    /// <c>subexpr</c>. <c>a ^ b</c> becomes <c>__pow(a, b)</c>, the global 5.0's VM calls for <c>^</c> (<c>luaV_arith</c>, <c>TM_POW</c>): the
    /// left operand is everything this level read before the operator, the right one what the call with the right
    /// priority 9 read, which gives right associativity and makes <c>-a ^ b</c> the negation of the call.
    /// </summary>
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

    /// <summary>
    /// <c>constructor</c>. 5.0 skips one <c>;</c> before every field "for compatibility" (<c>{;}</c>, <c>{1,;2}</c>), which 5.2 rejects:
    /// that <c>;</c> becomes a space.
    /// </summary>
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
