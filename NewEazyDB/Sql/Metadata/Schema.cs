namespace NewEazyDB.Sql.Metadata;

using NewEazyDB.Sql.Rows;
using NewEazyDB.Sql.Rows.Codecs;

/// <summary>
/// A table schema: an ordered list of named, typed columns.
/// Provides encode/decode between <see cref="Row"/> and the on-disk byte format.
///
/// Type-specific encoding lives in <see cref="IColumnCodec"/> implementations,
/// resolved via <see cref="ColumnCodecRegistry"/>. Adding a new SqlType requires
/// adding one IColumnCodec and one registry entry — no changes to this class.
/// </summary>
public sealed class Schema
{
    private readonly ColumnDef[] _columns;
    private readonly IColumnCodec[] _codecs;   // one per column, cached

    public Schema(IEnumerable<ColumnDef> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        _columns = columns.ToArray();

        if (_columns.Length == 0)
            throw new ArgumentException("Schema must have at least one column.", nameof(columns));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var col in _columns)
        {
            if (string.IsNullOrEmpty(col.Name))
                throw new ArgumentException("Column name must be non-empty.", nameof(columns));
            if (!seen.Add(col.Name))
                throw new ArgumentException($"Duplicate column name '{col.Name}'.", nameof(columns));
        }

        // Resolve codecs once at construction — fail fast if a type is unsupported.
        _codecs = new IColumnCodec[_columns.Length];
        for (var i = 0; i < _columns.Length; i++)
            _codecs[i] = ColumnCodecRegistry.For(_columns[i].Type);
    }

    public IReadOnlyList<ColumnDef> Columns => _columns;
    public int ColumnCount => _columns.Length;

    public int IndexOf(string columnName)
    {
        for (var i = 0; i < _columns.Length; i++)
            if (string.Equals(_columns[i].Name, columnName, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    public ColumnDef GetColumn(string columnName)
    {
        var idx = IndexOf(columnName);
        return idx < 0 ? throw new ArgumentException($"Column '{columnName}' not found.", nameof(columnName)) : _columns[idx];
    }

    public byte[] Encode(Row row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Count != ColumnCount)
            throw new ArgumentException(
                $"Row has {row.Count} values, schema requires {ColumnCount}.", nameof(row));

        var totalLength = 0;
        for (var i = 0; i < ColumnCount; i++)
            totalLength += _codecs[i].EncodedSize(row[i]);

        var buffer = new byte[totalLength];
        var offset = 0;
        for (var i = 0; i < ColumnCount; i++)
            offset = _codecs[i].Encode(buffer, offset, row[i], i);

        return buffer;
    }

    public Row Decode(ReadOnlySpan<byte> bytes)
    {
        var values = new object[ColumnCount];
        var offset = 0;
        for (var i = 0; i < ColumnCount; i++)
            offset = _codecs[i].Decode(bytes, offset, i, out values[i]);

        if (offset != bytes.Length)
            throw new ArgumentException(
                $"Row decoded to {offset} bytes but input has {bytes.Length}. Trailing garbage.");

        return new Row(values);
    }
}