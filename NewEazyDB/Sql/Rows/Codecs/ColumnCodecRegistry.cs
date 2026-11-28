namespace NewEazyDB.Sql.Rows.Codecs;

using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Rows;

internal static class ColumnCodecRegistry
{
    private static readonly Dictionary<SqlType, IColumnCodec> _codecs = new()
    {
        [SqlType.Int]    = new IntCodec(),
        [SqlType.Long]   = new LongCodec(),
        [SqlType.Bool]   = new BoolCodec(),
        [SqlType.String] = new StringCodec(),
    };

    public static IColumnCodec For(SqlType type)
    {
        if (_codecs.TryGetValue(type, out var codec))
            return codec;
        throw new ArgumentOutOfRangeException(nameof(type),
            $"No codec registered for SqlType {type} ({type.ToSqlName()}).");
    }
}