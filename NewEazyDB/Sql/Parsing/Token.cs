namespace NewEazyDB.Sql.Parsing;

public readonly record struct Token(
    TokenType Type,
    string Text,
    int Line,
    int Column);

public sealed class SqlParseException : Exception
{
    public SqlParseException(string message, int line, int column)
        : base($"Line {line}, column {column}: {message}")
    {
        Line = line;
        Column = column;
    }

    public int Line { get; }
    public int Column { get; }
}