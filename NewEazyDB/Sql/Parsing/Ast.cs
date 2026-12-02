namespace NewEazyDB.Sql.Parsing;

using NewEazyDB.Sql.Metadata;

/// <summary>Base type for all SQL statements.</summary>
public abstract record Statement;

/// <summary>CREATE TABLE name (col TYPE, ...)</summary>
public sealed record CreateTableStatement(
    string TableName,
    IReadOnlyList<ColumnDef> Columns) : Statement;

/// <summary>INSERT INTO name VALUES (v1, v2, ...)</summary>
public sealed record InsertStatement(
    string TableName,
    IReadOnlyList<Literal> Values) : Statement;

/// <summary>UPDATE table SET col1 = val1, col2 = val2 [WHERE expr]</summary>
public sealed record UpdateStatement(
    string TableName,
    IReadOnlyList<Assignment> Assignments,
    Expr? Where) : Statement;

/// <summary>A single SET clause: col = literal.</summary>
public sealed record Assignment(string ColumnName, Literal Value);

/// <summary>DELETE FROM table [WHERE expr]</summary>
public sealed record DeleteStatement(
    string TableName,
    Expr? Where) : Statement;

/// <summary>SELECT * FROM name [WHERE col op value]</summary>
public sealed record SelectStatement(
    IReadOnlyList<string> Columns,      // empty = *
    string TableName,
    Expr? Where) : Statement;

/// <summary>WHERE expression tree.</summary>
public abstract record Expr;

/// <summary>A literal value in an expression or INSERT: 42, 'alice', true.</summary>
public sealed record Literal(object Value) : Expr;

/// <summary>A column reference: id, name.</summary>
public sealed record ColumnRef(string Name) : Expr;

/// <summary>Binary comparison: left op right.</summary>
public sealed record BinaryExpr(Expr Left, ComparisonOp Op, Expr Right) : Expr;

public enum ComparisonOp { Eq, NotEq, Lt, Gt, LtEq, GtEq }