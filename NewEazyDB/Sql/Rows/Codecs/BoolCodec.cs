namespace NewEazyDB.Sql.Rows.Codecs;

using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Rows;

internal sealed class BoolCodec : IColumnCodec
{
    public SqlType Type => SqlType.Bool;

    public int EncodedSize(object value) => 1;

    public int Encode(byte[] buffer, int offset, object value, int columnIdx)
    {
        if (value is not bool v)
            throw new ArgumentException(
                $"Column {columnIdx}: expected bool, got {value?.GetType().Name ?? "null"}.");
        buffer[offset] = v ? (byte)1 : (byte)0;
        return offset + 1;
    }

    public int Decode(ReadOnlySpan<byte> bytes, int offset, int columnIdx, out object value)
    {
        if (offset < 0 || offset + 1 > bytes.Length)
            throw new ArgumentException(
                $"Column {columnIdx}: need 1 byte at offset {offset}, have {bytes.Length - offset}.");
        var b = bytes[offset];
        if (b > 1)
            throw new ArgumentException($"Column {columnIdx}: invalid bool byte {b}.");
        value = b == 1;
        return offset + 1;
    }
}