using NewEazyDB.Sql.Rows;

namespace NewEazyDB.Sql.Execution;

/// <summary>
/// The result of executing one SQL statement. For queries, Rows and ColumnNames
/// are populated. For DDL/DML, Message is set and Rows is empty.
/// </summary>
public sealed class ResultSet
{
    public ResultSet(
        IReadOnlyList<string>? columnNames = null,
        IReadOnlyList<Row>? rows = null,
        string? message = null)
    {
        ColumnNames = columnNames ?? [];
        Rows = rows ?? [];
        Message = message;
    }

    public IReadOnlyList<string> ColumnNames { get; }
    public IReadOnlyList<Row> Rows { get; }
    public string? Message { get; }

    public bool IsQuery => ColumnNames.Count > 0;

    public static ResultSet Query(IReadOnlyList<string> columns, IReadOnlyList<Row> rows) =>
        new(columnNames: columns, rows: rows);

    public static ResultSet NonQuery(string message) => new(message: message);
}