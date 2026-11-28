namespace NewEazyDB.Sql.Rows;

/// <summary>
/// A typed row: values match the schema's columns by position.
/// Values are stored as CLR types: <see cref="int"/>, <see cref="long"/>,
/// <see cref="bool"/>, <see cref="string"/>.
/// </summary>
public sealed class Row
{
    public Row(object[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        Values = values;
    }

    public object[] Values { get; }

    public int Count => Values.Length;
    public object this[int index] => Values[index];

    public override string ToString() =>
        "[" + string.Join(", ", Values.Select(v => v?.ToString() ?? "NULL")) + "]";
}