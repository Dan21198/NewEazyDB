using System.Buffers.Binary;

namespace NewEazyDB.Sql.Rows.Codecs;

using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Rows;

internal sealed class IntCodec : IColumnCodec
{
    public SqlType Type => SqlType.Int;

    public int EncodedSize(object value) => 4;

    public int Encode(byte[] buffer, int offset, object value, int columnIdx)
    {
        if (value is not int v)
            throw new ArgumentException(
                $"Column {columnIdx}: expected int, got {value?.GetType().Name ?? "null"}.");
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset), v);
        return offset + 4;
    }

    public int Decode(ReadOnlySpan<byte> bytes, int offset, int columnIdx, out object value)
    {
        EnsureAvailable(bytes, offset, 4, columnIdx);
        value = BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
        return offset + 4;
    }

    private static void EnsureAvailable(ReadOnlySpan<byte> bytes, int offset, int needed, int columnIdx)
    {
        if (offset < 0 || offset + needed > bytes.Length)
            throw new ArgumentException(
                $"Column {columnIdx}: need {needed} bytes at offset {offset}, have {bytes.Length - offset}.");
    }
}