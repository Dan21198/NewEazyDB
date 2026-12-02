namespace NewEazyDB.Sql.Parsing;

/// <summary>
/// Converts SQL text into a stream of tokens. Single-pass, character by
/// character. Throws SqlParseException on unrecognized characters.
/// </summary>
public sealed class Lexer
{
    private static readonly Dictionary<string, TokenType> Keywords =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["CREATE"] = TokenType.Create,
            ["TABLE"]  = TokenType.Table,
            ["INSERT"] = TokenType.Insert,
            ["INTO"]   = TokenType.Into,
            ["VALUES"] = TokenType.Values,
            ["SELECT"] = TokenType.Select,
            ["FROM"]   = TokenType.From,
            ["WHERE"]  = TokenType.Where,
            ["UPDATE"] = TokenType.Update,
            ["DELETE"] = TokenType.Delete,
            ["SET"]    = TokenType.Set,
            ["INT"]    = TokenType.IntType,
            ["LONG"]   = TokenType.LongType,
            ["BOOL"]   = TokenType.BoolType,
            ["STRING"] = TokenType.StringType,
        };

    private readonly string _input;
    private int _pos;
    private int _line = 1;
    private int _col = 1;

    public Lexer(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        _input = input;
    }

    public List<Token> Tokenize()
    {
        var tokens = new List<Token>();
        while (true)
        {
            var tok = NextToken();
            tokens.Add(tok);
            if (tok.Type == TokenType.Eof) return tokens;
        }
    }

    private Token NextToken()
    {
        SkipWhitespace();

        if (_pos >= _input.Length)
            return new Token(TokenType.Eof, "", _line, _col);

        var c = _input[_pos];
        int startLine = _line, startCol = _col;

        // Identifier or keyword.
        if (char.IsLetter(c) || c == '_')
            return ReadIdentifier(startLine, startCol);

        // Number.
        if (char.IsDigit(c))
            return ReadNumber(startLine, startCol);

        // String literal.
        if (c == '\'')
            return ReadString(startLine, startCol);

        // Punctuation and operators.
        switch (c)
        {
            case ',':
                Advance();
                return new Token(TokenType.Comma, ",", startLine, startCol);
            case '(':
                Advance();
                return new Token(TokenType.ParenL, "(", startLine, startCol);
            case ')':
                Advance();
                return new Token(TokenType.ParenR, ")", startLine, startCol);
            case '*':
                Advance();
                return new Token(TokenType.Star, "*", startLine, startCol);
            case ';':
                Advance();
                return new Token(TokenType.Semicolon, ";", startLine, startCol);
            case '=':
                Advance();
                return new Token(TokenType.Eq, "=", startLine, startCol);
            case '<':
                Advance();
                if (_pos < _input.Length && _input[_pos] == '=')
                {
                    Advance();
                    return new Token(TokenType.LtEq, "<=", startLine, startCol);
                }

                if (_pos >= _input.Length || _input[_pos] != '>')
                    return new Token(TokenType.Lt, "<", startLine, startCol);
                Advance();
                return new Token(TokenType.NotEq, "<>", startLine, startCol);
            case '>':
                Advance();
                if (_pos >= _input.Length || _input[_pos] != '=')
                    return new Token(TokenType.Gt, ">", startLine, startCol);
                Advance();
                return new Token(TokenType.GtEq, ">=", startLine, startCol);
            case '!':
                Advance();
                if (_pos >= _input.Length || _input[_pos] != '=')
                    throw new SqlParseException("Unexpected '!'", startLine, startCol);
                Advance();
                return new Token(TokenType.NotEq, "!=", startLine, startCol);
        }

        throw new SqlParseException($"Unexpected character '{c}'", startLine, startCol);
    }

    private Token ReadIdentifier(int line, int col)
    {
        var start = _pos;
        while (_pos < _input.Length && (char.IsLetterOrDigit(_input[_pos]) || _input[_pos] == '_'))
            Advance();

        var text = _input[start.._pos];

        return Keywords.TryGetValue(text, out var kw) ? new Token(kw, text, line, col)
            : new Token(TokenType.Identifier, text, line, col);
    }

    private Token ReadNumber(int line, int col)
    {
        var start = _pos;
        while (_pos < _input.Length && char.IsDigit(_input[_pos]))
            Advance();
        var text = _input[start.._pos];
        return new Token(TokenType.IntegerLit, text, line, col);
    }

    private Token ReadString(int line, int col)
    {
        Advance();   // opening quote
        var sb = new System.Text.StringBuilder();

        while (true)
        {
            if (_pos >= _input.Length)
                throw new SqlParseException("Unterminated string literal", line, col);

            var c = _input[_pos];
            if (c == '\'')
            {
                Advance();
                // Doubled quote = escaped quote ('' -> ')
                if (_pos >= _input.Length || _input[_pos] != '\'')
                    return new Token(TokenType.StringLit, sb.ToString(), line, col);
                sb.Append('\'');
                Advance();
                continue;
            }

            sb.Append(c);
            Advance();
        }
    }

    private void SkipWhitespace()
    {
        while (_pos < _input.Length && char.IsWhiteSpace(_input[_pos]))
            Advance();
    }

    private void Advance()
    {
        if (_pos >= _input.Length) return;
        if (_input[_pos] == '\n') { _line++; _col = 1; }
        else _col++;
        _pos++;
    }
}
