namespace NewEazyDB.Sql.Execution;

using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Parsing;
using NewEazyDB.Sql.Rows;

public sealed class Executor
{
    private readonly Catalog _catalog;

    public Executor(Catalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    public ResultSet Execute(Statement stmt) => stmt switch
    {
        CreateTableStatement ct => ExecuteCreateTable(ct),
        InsertStatement ins     => ExecuteInsert(ins),
        SelectStatement sel     => ExecuteSelect(sel),
        _ => throw new SqlExecutionException($"Unsupported statement: {stmt.GetType().Name}"),
    };

    // ---------- CREATE TABLE ----------

    private ResultSet ExecuteCreateTable(CreateTableStatement stmt)
    {
        Schema schema;
        try
        {
            schema = new Schema(stmt.Columns);
        }
        catch (ArgumentException ex)
        {
            throw new SqlExecutionException(ex.Message);
        }

        try
        {
            _catalog.CreateTable(stmt.TableName, schema);
        }
        catch (InvalidOperationException ex)
        {
            throw new SqlExecutionException(ex.Message);
        }

        return ResultSet.NonQuery($"Table '{stmt.TableName}' created.");
    }

    // ---------- INSERT ----------

    private ResultSet ExecuteInsert(InsertStatement stmt)
    {
        TableMetadata table;
        try
        {
            table = _catalog.GetTable(stmt.TableName);
        }
        catch (InvalidOperationException ex)
        {
            throw new SqlExecutionException(ex.Message);
        }

        if (stmt.Values.Count != table.Schema.ColumnCount)
            throw new SqlExecutionException(
                $"Table '{table.Name}' has {table.Schema.ColumnCount} columns, but {stmt.Values.Count} values were provided.");

        var rowValues = new object[stmt.Values.Count];
        for (var i = 0; i < stmt.Values.Count; i++)
            rowValues[i] = stmt.Values[i].Value;

        byte[] encoded;
        try
        {
            encoded = table.Schema.Encode(new Row(rowValues));
        }
        catch (ArgumentException ex)
        {
            throw new SqlExecutionException(ex.Message);
        }

        try
        {
            table.Heap.Insert(encoded);
        }
        catch (InvalidOperationException ex)
        {
            throw new SqlExecutionException(ex.Message);
        }

        return ResultSet.NonQuery($"1 row inserted into '{table.Name}'.");
    }

    // ---------- SELECT ----------

    private ResultSet ExecuteSelect(SelectStatement stmt)
    {
        TableMetadata table;
        try
        {
            table = _catalog.GetTable(stmt.TableName);
        }
        catch (InvalidOperationException ex)
        {
            throw new SqlExecutionException(ex.Message);
        }

        // Validate select list.
        if (stmt.Columns.Count > 0)
        {
            foreach (var col in stmt.Columns)
            {
                if (table.Schema.IndexOf(col) < 0)
                    throw new SqlExecutionException(
                        $"Column '{col}' does not exist in table '{table.Name}'.");
            }
        }

        // Validate WHERE clause before scanning. This is the fix for the
        // "empty table means no exception" bug — schema errors must fail
        // regardless of whether any rows exist to evaluate.
        if (stmt.Where is not null)
            ValidateWhereColumns(stmt.Where, table.Schema, table.Name);

        // Determine output columns.
        string[] outputColumns;
        int[] outputIndices;
        if (stmt.Columns.Count == 0)
        {
            outputColumns = table.Schema.Columns.Select(c => c.Name).ToArray();
            outputIndices = Enumerable.Range(0, table.Schema.ColumnCount).ToArray();
        }
        else
        {
            outputColumns = stmt.Columns.ToArray();
            outputIndices = stmt.Columns.Select(c => table.Schema.IndexOf(c)).ToArray();
        }

        // Scan.
        var resultRows = new List<Row>();
        using var iter = table.Heap.Scan();
        while (iter.MoveNext())
        {
            Row decoded;
            try
            {
                decoded = table.Schema.Decode(iter.CurrentData);
            }
            catch (ArgumentException ex)
            {
                throw new SqlExecutionException($"Failed to decode row: {ex.Message}");
            }

            if (stmt.Where is not null)
            {
                bool matched;
                try
                {
                    matched = ExpressionEvaluator.Matches(stmt.Where, table.Schema, decoded);
                }
                catch (InvalidOperationException ex)
                {
                    throw new SqlExecutionException(ex.Message);
                }
                if (!matched) continue;
            }

            var projected = new object[outputIndices.Length];
            for (var i = 0; i < outputIndices.Length; i++)
                projected[i] = decoded[outputIndices[i]];

            resultRows.Add(new Row(projected));
        }

        return ResultSet.Query(outputColumns, resultRows);
    }

    private static void ValidateWhereColumns(Expr expr, Schema schema, string tableName)
    {
        switch (expr)
        {
            case BinaryExpr b:
                ValidateWhereColumns(b.Left, schema, tableName);
                ValidateWhereColumns(b.Right, schema, tableName);
                break;
            case ColumnRef c:
                if (schema.IndexOf(c.Name) < 0)
                    throw new SqlExecutionException(
                        $"Column '{c.Name}' does not exist in table '{tableName}'.");
                break;
            case Literal:
                break;
            default:
                throw new SqlExecutionException(
                    $"Unsupported expression: {expr.GetType().Name}.");
        }
    }
}

public sealed class SqlExecutionException : Exception
{
    public SqlExecutionException(string message) : base(message) { }
}