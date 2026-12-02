namespace NewEazyDB.Sql.Parsing;

/// <summary>
/// All token kinds produced by the <see cref="Lexer"/>.
/// Keywords are matched case-insensitively (SELECT = select = SeLeCt).
/// Identifiers preserve their original case.
/// </summary>
public enum TokenType
{
    // Keywords
    Create,
    Update,
    Delete,
    Set,
    Table,
    Insert,
    Into,
    Values,
    Select,
    From,
    Where,

    // Type keywords (used in CREATE TABLE column definitions)
    IntType,
    LongType,
    BoolType,
    StringType,

    // Literals
    Identifier,     // users, id, name
    IntegerLit,     // 42
    StringLit,      // 'alice'

    // Punctuation
    Comma,          // ,
    ParenL,         // (
    ParenR,         // )
    Star,           // *
    Semicolon,      // ;

    // Comparison operators
    Eq,             // =
    Lt,             // <
    Gt,             // >
    NotEq,          // <> or !=
    LtEq,           // <=
    GtEq,           // >=

    // End of input
    Eof
}