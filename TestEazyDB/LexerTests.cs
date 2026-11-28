namespace TestEazyDB;

using NewEazyDB.Sql.Parsing;

public sealed class LexerTests
{
    private static List<Token> Tok(string sql) => new Lexer(sql).Tokenize();

    // ---------- Keywords ----------

    [Test]
    public void Keywords_AreCaseInsensitive()
    {
        foreach (var kw in new[] { "SELECT", "select", "SeLeCt" })
        {
            var tokens = Tok($"{kw} * FROM t");
            Assert.That(tokens[0].Type, Is.EqualTo(TokenType.Select));
        }
    }

    [Test]
    public void AllKeywords_Recognized()
    {
        var tests = new (string sql, TokenType type)[]
        {
            ("CREATE", TokenType.Create), ("TABLE", TokenType.Table),
            ("INSERT", TokenType.Insert), ("INTO", TokenType.Into),
            ("VALUES", TokenType.Values), ("SELECT", TokenType.Select),
            ("FROM", TokenType.From), ("WHERE", TokenType.Where),
            ("INT", TokenType.IntType), ("LONG", TokenType.LongType),
            ("BOOL", TokenType.BoolType), ("STRING", TokenType.StringType),
        };
        foreach (var (sql, type) in tests)
        {
            var tokens = Tok(sql);
            Assert.That(tokens[0].Type, Is.EqualTo(type), $"Failed for {sql}");
        }
    }

    // ---------- Identifiers ----------

    [Test]
    public void Identifiers_PreserveCase()
    {
        var tokens = Tok("Users users USERS");
        Assert.That(tokens[0].Text, Is.EqualTo("Users"));
        Assert.That(tokens[1].Text, Is.EqualTo("users"));
        Assert.That(tokens[2].Text, Is.EqualTo("USERS"));
    }

    [Test]
    public void Identifiers_CanContainUnderscoresAndDigits()
    {
        var tokens = Tok("user_id u1 _private");
        Assert.That(tokens[0].Type, Is.EqualTo(TokenType.Identifier));
        Assert.That(tokens[0].Text, Is.EqualTo("user_id"));
        Assert.That(tokens[1].Text, Is.EqualTo("u1"));
        Assert.That(tokens[2].Text, Is.EqualTo("_private"));
    }

    // ---------- Numbers ----------

    [Test]
    public void Integers_Parse()
    {
        var tokens = Tok("0 42 999999");
        Assert.That(tokens[0].Type, Is.EqualTo(TokenType.IntegerLit));
        Assert.That(tokens[0].Text, Is.EqualTo("0"));
        Assert.That(tokens[1].Text, Is.EqualTo("42"));
        Assert.That(tokens[2].Text, Is.EqualTo("999999"));
    }

    // ---------- Strings ----------

    [Test]
    public void Strings_Parse()
    {
        var tokens = Tok("'alice' 'it''s ok' ''");
        Assert.That(tokens[0].Text, Is.EqualTo("alice"));
        Assert.That(tokens[1].Text, Is.EqualTo("it's ok"));
        Assert.That(tokens[2].Text, Is.EqualTo(""));
    }

    [Test]
    public void Strings_Unterminated_Throws()
    {
        Assert.Throws<SqlParseException>(() => Tok("'alice"));
    }

    // ---------- Operators ----------

    [Test]
    public void Operators_AllRecognized()
    {
        var tokens = Tok("= < > <= >= <> !=");
        Assert.That(tokens[0].Type, Is.EqualTo(TokenType.Eq));
        Assert.That(tokens[1].Type, Is.EqualTo(TokenType.Lt));
        Assert.That(tokens[2].Type, Is.EqualTo(TokenType.Gt));
        Assert.That(tokens[3].Type, Is.EqualTo(TokenType.LtEq));
        Assert.That(tokens[4].Type, Is.EqualTo(TokenType.GtEq));
        Assert.That(tokens[5].Type, Is.EqualTo(TokenType.NotEq));
        Assert.That(tokens[6].Type, Is.EqualTo(TokenType.NotEq));
    }

    // ---------- Punctuation ----------

    [Test]
    public void Punctuation_AllRecognized()
    {
        var tokens = Tok(", ( ) * ;");
        Assert.That(tokens[0].Type, Is.EqualTo(TokenType.Comma));
        Assert.That(tokens[1].Type, Is.EqualTo(TokenType.ParenL));
        Assert.That(tokens[2].Type, Is.EqualTo(TokenType.ParenR));
        Assert.That(tokens[3].Type, Is.EqualTo(TokenType.Star));
        Assert.That(tokens[4].Type, Is.EqualTo(TokenType.Semicolon));
    }

    // ---------- Misc ----------

    [Test]
    public void Empty_Input_ReturnsJustEof()
    {
        var tokens = Tok("");
        Assert.That(tokens.Count, Is.EqualTo(1));
        Assert.That(tokens[0].Type, Is.EqualTo(TokenType.Eof));
    }

    [Test]
    public void Whitespace_Ignored()
    {
        var tokens = Tok("  SELECT\n\t*  FROM\r\nusers  ");
        Assert.That(tokens.Select(t => t.Type).ToArray(), Is.EqualTo(new[]
        {
            TokenType.Select, TokenType.Star, TokenType.From, TokenType.Identifier, TokenType.Eof
        }));
    }

    [Test]
    public void UnknownCharacter_Throws()
    {
        Assert.Throws<SqlParseException>(() => Tok("@"));
    }

    [Test]
    public void BadBang_Throws()
    {
        Assert.Throws<SqlParseException>(() => Tok("!"));
    }
}