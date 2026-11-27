namespace NewEazyDB.Sql;

/// <summary>
/// A single column in a table schema.
/// </summary>
public sealed record ColumnDef(string Name, SqlType Type);