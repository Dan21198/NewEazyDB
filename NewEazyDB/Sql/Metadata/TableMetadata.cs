namespace NewEazyDB.Sql.Metadata;

using NewEazyDB.Storage.Tables;

/// <summary>
/// Everything the executor needs to operate on a table: its name, schema,
/// and the heap that stores its rows.
/// </summary>
public sealed class TableMetadata
{
    public TableMetadata(string name, Schema schema, TableHeap heap)
    {
        Name = name;
        Schema = schema;
        Heap = heap;
    }

    public string Name { get; }
    public Schema Schema { get; }
    public TableHeap Heap { get; }
}