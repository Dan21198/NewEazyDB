namespace NewEazyDB.Sql.Metadata;

/// <summary>
/// The set of SQL data types supported by NewEazyDB.
/// Encoding is little-endian throughout (matches the rest of the codebase).
/// </summary>
public enum SqlType : byte
{
    Int    = 1,   // 4-byte signed integer
    Long   = 2,   // 8-byte signed integer
    Bool   = 3,   // 1-byte 0/1
    String = 4,   // 2-byte length prefix + UTF-8 bytes
}

public static class SqlTypeExtensions
{
    public static string ToSqlName(this SqlType type) => type switch
    {
        SqlType.Int    => "INT",
        SqlType.Long   => "LONG",
        SqlType.Bool   => "BOOL",
        SqlType.String => "STRING",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public static SqlType FromSqlName(string name) => name.ToUpperInvariant() switch
    {
        "INT"    => SqlType.Int,
        "LONG"   => SqlType.Long,
        "BOOL"   => SqlType.Bool,
        "STRING" => SqlType.String,
        _ => throw new ArgumentException($"Unknown SQL type '{name}'.", nameof(name)),
    };
    
    public static byte ToByte(this SqlType type) => (byte)type;

    public static SqlType FromByte(byte b) => b switch
    {
        1 => SqlType.Int,
        2 => SqlType.Long,
        3 => SqlType.Bool,
        4 => SqlType.String,
        _ => throw new ArgumentException($"Unknown SqlType byte {b}.", nameof(b)),
    };
}