namespace NewEazyDB.Sql.Parsing;

using NewEazyDB.Sql.Metadata;

/// <summary>
/// Recursive descent parser for the SQL subset:
///   CREATE TABLE name (col TYPE, ...)
///   INSERT INTO name VALUES (v1, ...)
///   SELECT * FROM name [WHERE col op value]
/// </summary>
public sealed class Parser
{
    private readonly List<Token> _tokens;
    private int _pos;

    public Parser(List<Token> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        if (tokens.Count == 0 || tokens[^1].Type != TokenType.Eof)
            throw new ArgumentException("Token list must end with EOF.", nameof(tokens));
        _tokens = tokens;
    }

    public static Statement Parse(string sql)
    {
        var tokens = new Lexer(sql).Tokenize();
        return new Parser(tokens).ParseStatement();
    }

    // ---------- Entry point ----------

    public Statement ParseStatement()
    {
        if (Check(TokenType.Eof))
            throw Error("Empty statement");

        Statement stmt = Current.Type switch
        {
            TokenType.Create => ParseCreateTable(),
            TokenType.Insert => ParseInsert(),
            TokenType.Select => ParseSelect(),
            TokenType.Update => ParseUpdate(),   // NEW
            TokenType.Delete => ParseDelete(),   // NEW
            _ => throw Error($"Expected CREATE, INSERT, SELECT, UPDATE, or DELETE; got {Current.Type}"),
        };

        Match(TokenType.Semicolon);
        Expect(TokenType.Eof, "end of statement");
        return stmt;
    }

    // ---------- CREATE TABLE ----------

    private CreateTableStatement ParseCreateTable()
    {
        Expect(TokenType.Create, "CREATE");
        Expect(TokenType.Table, "TABLE");

        var name = ExpectIdentifier("table name");
        Expect(TokenType.ParenL, "(");

        var columns = new List<ColumnDef>();
        while (true)
        {
            var colName = ExpectIdentifier("column name");
            var type = ParseType();
            columns.Add(new ColumnDef(colName, type));

            if (!Match(TokenType.Comma)) break;
        }

        Expect(TokenType.ParenR, ")");
        return new CreateTableStatement(name, columns);
    }

    private SqlType ParseType() => Current.Type switch
    {
        TokenType.IntType    => AdvanceAndReturn(SqlType.Int),
        TokenType.LongType   => AdvanceAndReturn(SqlType.Long),
        TokenType.BoolType   => AdvanceAndReturn(SqlType.Bool),
        TokenType.StringType => AdvanceAndReturn(SqlType.String),
        _ => throw Error($"Expected type (INT, LONG, BOOL, STRING); got {Current.Type}"),
    };

    private SqlType AdvanceAndReturn(SqlType t) { Advance(); return t; }

    // ---------- INSERT ----------

    private InsertStatement ParseInsert()
    {
        Expect(TokenType.Insert, "INSERT");
        Expect(TokenType.Into, "INTO");

        var name = ExpectIdentifier("table name");
        Expect(TokenType.Values, "VALUES");
        Expect(TokenType.ParenL, "(");

        var values = new List<Literal>();
        while (true)
        {
            values.Add(ParseLiteral());
            if (!Match(TokenType.Comma)) break;
        }

        Expect(TokenType.ParenR, ")");
        return new InsertStatement(name, values);
    }

    private Literal ParseLiteral()
    {
        // Handle true/false before the general switch, because they need
        // both a Text check AND an Advance(), which a switch expression
        // can't express cleanly.
        if (Current.Type == TokenType.Identifier &&
            Current.Text.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            Advance();
            return new Literal(true);
        }

        if (Current.Type != TokenType.Identifier ||
            !Current.Text.Equals("false", StringComparison.OrdinalIgnoreCase))
            return Current.Type switch
            {
                TokenType.IntegerLit => ParseIntegerLiteral(),
                TokenType.StringLit => new Literal(Take(TokenType.StringLit, "string literal").Text),
                _ => throw Error($"Expected literal (integer, string, true, false); got {Current.Type}"),
            };
        Advance();
        return new Literal(false);

    }

    private Literal ParseIntegerLiteral()
    {
        var tok = Take(TokenType.IntegerLit, "integer literal");
        if (!long.TryParse(tok.Text, out var v))
            throw new SqlParseException($"Integer literal out of range: {tok.Text}", tok.Line, tok.Column);
        // If it fits in int, store as int; else store as long.
        var value = v is >= int.MinValue and <= int.MaxValue ? (object)(int)v : v;
        return new Literal(value);
    }

    // ---------- SELECT ----------

    private SelectStatement ParseSelect()
    {
        Expect(TokenType.Select, "SELECT");

        // Columns: * or list of identifiers
        var columns = new List<string>();
        if (Match(TokenType.Star))
        {
            // empty list = all columns
        }
        else
        {
            columns.Add(ExpectIdentifier("column name"));
            while (Match(TokenType.Comma))
                columns.Add(ExpectIdentifier("column name"));
        }

        Expect(TokenType.From, "FROM");
        var table = ExpectIdentifier("table name");

        Expr? where = null;
        if (Match(TokenType.Where))
            where = ParseWhereExpression();

        return new SelectStatement(columns, table, where);
    }

    // ---------- UPDATE ----------

    private UpdateStatement ParseUpdate()
    {
        Expect(TokenType.Update, "UPDATE");
        var table = ExpectIdentifier("table name");
        Expect(TokenType.Set, "SET");

        var assignments = new List<Assignment>();
        while (true)
        {
            var col = ExpectIdentifier("column name");
            Expect(TokenType.Eq, "=");
            var val = ParseLiteral();
            assignments.Add(new Assignment(col, val));
            if (!Match(TokenType.Comma)) break;
        }

        Expr? where = null;
        if (Match(TokenType.Where))
            where = ParseWhereExpression();

        return new UpdateStatement(table, assignments, where);
    }

// ---------- DELETE ----------

    private DeleteStatement ParseDelete()
    {
        Expect(TokenType.Delete, "DELETE");
        Expect(TokenType.From, "FROM");
        var table = ExpectIdentifier("table name");

        Expr? where = null;
        if (Match(TokenType.Where))
            where = ParseWhereExpression();

        return new DeleteStatement(table, where);
    }

    private Expr ParseWhereExpression()
    {
        // Phase 3: single comparison, no AND/OR.
        var left = ParseExprOperand();
        var op = ParseComparisonOp();
        var right = ParseExprOperand();
        return new BinaryExpr(left, op, right);
    }

    private Expr ParseExprOperand()
    {
        // true/false are identifiers lexically but literals semantically.
        // Handle them before the general Identifier case, and advance.
        if (Current.Type == TokenType.Identifier &&
            Current.Text.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            Advance();
            return new Literal(true);
        }

        if (Current.Type != TokenType.Identifier ||
            !Current.Text.Equals("false", StringComparison.OrdinalIgnoreCase))
            return Current.Type switch
            {
                TokenType.Identifier => new ColumnRef(Take(TokenType.Identifier, "column name").Text),
                TokenType.IntegerLit => ParseIntegerLiteral(),
                TokenType.StringLit => new Literal(Take(TokenType.StringLit, "string literal").Text),
                _ => throw Error($"Expected column, integer, string, or boolean; got {Current.Type}"),
            };
        Advance();
        return new Literal(false);

    }

    private ComparisonOp ParseComparisonOp() => Current.Type switch
    {
        TokenType.Eq   => AdvanceAndReturnOp(ComparisonOp.Eq),
        TokenType.NotEq => AdvanceAndReturnOp(ComparisonOp.NotEq),
        TokenType.Lt   => AdvanceAndReturnOp(ComparisonOp.Lt),
        TokenType.Gt   => AdvanceAndReturnOp(ComparisonOp.Gt),
        TokenType.LtEq => AdvanceAndReturnOp(ComparisonOp.LtEq),
        TokenType.GtEq => AdvanceAndReturnOp(ComparisonOp.GtEq),
        _ => throw Error($"Expected comparison operator (=, <, >, <=, >=, <>, !=); got {Current.Type}"),
    };

    private ComparisonOp AdvanceAndReturnOp(ComparisonOp op) { Advance(); return op; }

    // ---------- Helpers ----------

    private Token Current => _tokens[_pos];

    private bool Check(TokenType type) => Current.Type == type;

    private bool Match(TokenType type)
    {
        if (!Check(type)) return false;
        _pos++; return true;
    }

    private Token Take(TokenType type, string description)
    {
        return !Check(type) ? throw Error($"Expected {description}; got {Current.Type} ('{Current.Text}')") : _tokens[_pos++];
    }

    private Token Expect(TokenType type, string description) => Take(type, description);

    private string ExpectIdentifier(string description) => Take(TokenType.Identifier, description).Text;

    private void Advance() => _pos++;

    private SqlParseException Error(string message) =>
        new(message, Current.Line, Current.Column);
}