namespace NewEazyDB.Sql.Metadata;

using System.Buffers.Binary;
using System.Text;
using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Tables;

/// <summary>
/// The database catalog: page 0 of the database file. Stores the list of
/// tables (name, schema, header page ID). Loaded into memory on open;
/// page 0 is rewritten only when the table set changes.
/// </summary>
public sealed class Catalog
{
    private const uint Magic = 0x4E454442;   // "NEDB"
    private const uint Version = 1;
    private const int HeaderPrefixSize = 16;
    public const int CatalogPageId = 0;

    private readonly BufferPool _pool;
    private readonly Dictionary<string, TableMetadata> _tables;

    private Catalog(BufferPool pool, Dictionary<string, TableMetadata> tables)
    {
        _pool = pool;
        _tables = tables;
    }

    // ---------- Open / Create ----------

    public static Catalog Create(BufferPool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);

        using var page = pool.NewPage();
        if (page.PageId != CatalogPageId)
            throw new InvalidOperationException(
                $"Cannot create catalog: expected page {CatalogPageId}, got {page.PageId}. " +
                "Catalog must be created on a fresh database.");

        var data = page.Data;
        Array.Clear(data);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0), Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), Version);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), 0);

        return new Catalog(pool, new Dictionary<string, TableMetadata>(StringComparer.OrdinalIgnoreCase));
    }

    public static Catalog Open(BufferPool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);

        using var page = pool.FetchPageRead(CatalogPageId);
        var data = page.Data;

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0));
        if (magic != Magic)
            throw new InvalidOperationException(
                $"Page 0 is not a NewEazyDB catalog (magic 0x{magic:X8}).");

        var version = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
        if (version != Version)
            throw new InvalidOperationException($"Unsupported catalog version {version}.");

        var count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8));

        var tables = new Dictionary<string, TableMetadata>(StringComparer.OrdinalIgnoreCase);
        var offset = HeaderPrefixSize;

        for (uint i = 0; i < count; i++)
        {
            offset = ReadTableEntry(pool, data, offset, out var meta);
            if (!tables.TryAdd(meta.Name, meta))
                throw new InvalidOperationException(
                    $"Catalog contains duplicate table '{meta.Name}'.");
        }

        return new Catalog(pool, tables);
    }

    // ---------- Table operations ----------

    public TableMetadata CreateTable(string name, Schema schema)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(schema);

        if (_tables.ContainsKey(name))
            throw new InvalidOperationException($"Table '{name}' already exists.");

        var heap = TableHeap.Create(_pool);
        var meta = new TableMetadata(name, schema, heap);

        _tables.Add(name, meta);
        PersistCatalogPage();

        return meta;
    }

    public TableMetadata GetTable(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return !_tables.TryGetValue(name, out var meta) 
            ? throw new InvalidOperationException($"Table '{name}' does not exist.") : meta;
    }

    public bool TableExists(string name) => _tables.ContainsKey(name);

    public IEnumerable<string> ListTables() => _tables.Keys;

    // ---------- Persistence ----------

    private void PersistCatalogPage()
    {
        using var page = _pool.FetchPageWrite(CatalogPageId);
        var data = page.Data;

        // Zero the page first (clears stale entries).
        Array.Clear(data);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0), Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), Version);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), (uint)_tables.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), 0);

        var offset = _tables.Values.Aggregate(HeaderPrefixSize, (current, meta) 
            => WriteTableEntry(data, current, meta));
    }

    private static int WriteTableEntry(byte[] data, int offset, TableMetadata meta)
    {
        var nameBytes = Encoding.UTF8.GetBytes(meta.Name);
        if (nameBytes.Length > ushort.MaxValue)
            throw new InvalidOperationException($"Table name too long: '{meta.Name}'.");

        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), (ushort)nameBytes.Length);
        offset += 2;
        nameBytes.CopyTo(data, offset);
        offset += nameBytes.Length;

        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), (uint)meta.Heap.HeaderPageId);
        offset += 4;

        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), (ushort)meta.Schema.ColumnCount);
        offset += 2;

        foreach (var col in meta.Schema.Columns)
        {
            var colNameBytes = Encoding.UTF8.GetBytes(col.Name);
            if (colNameBytes.Length > ushort.MaxValue)
                throw new InvalidOperationException($"Column name too long: '{col.Name}'.");

            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), (ushort)colNameBytes.Length);
            offset += 2;
            colNameBytes.CopyTo(data, offset);
            offset += colNameBytes.Length;

            data[offset] = col.Type.ToByte();
            offset += 1;
        }

        return offset;
    }

    private static int ReadTableEntry(
        BufferPool pool, byte[] data, int offset, out TableMetadata meta)
    {
        // Name
        if (offset + 2 > data.Length) throw Corrupt("truncated at name length");
        var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
        offset += 2;
        if (offset + nameLen > data.Length) throw Corrupt("truncated at name");
        var name = Encoding.UTF8.GetString(data, offset, nameLen);
        offset += nameLen;

        // Header page ID
        if (offset + 4 > data.Length) throw Corrupt("truncated at headerPageId");
        var headerPageId = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        offset += 4;

        // Column count
        if (offset + 2 > data.Length) throw Corrupt("truncated at columnCount");
        var columnCount = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
        offset += 2;

        // Columns
        var columns = new ColumnDef[columnCount];
        for (var i = 0; i < columnCount; i++)
        {
            if (offset + 2 > data.Length) throw Corrupt("truncated at colNameLen");
            var colNameLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
            offset += 2;
            if (offset + colNameLen > data.Length) throw Corrupt("truncated at colName");
            var colName = Encoding.UTF8.GetString(data, offset, colNameLen);
            offset += colNameLen;

            if (offset + 1 > data.Length) throw Corrupt("truncated at colType");
            var typeByte = data[offset];
            offset += 1;

            columns[i] = new ColumnDef(colName, SqlTypeExtensions.FromByte(typeByte));
        }

        var schema = new Schema(columns);
        var heap = new TableHeap(pool, (int)headerPageId);
        meta = new TableMetadata(name, schema, heap);
        return offset;
    }

    private static InvalidOperationException Corrupt(string reason) =>
        new($"Catalog page is corrupt: {reason}.");
}